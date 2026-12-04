using Flick.Core.Keyboard;
using Flick.Core.Models;

namespace Flick.Core.CatLock;

public readonly record struct CatLockEventResult(
    bool SuppressKey,
    bool LockTriggered,
    string? TriggerReason,
    bool IsCinemaMode,
    bool UnlockTriggered,
    string? UnlockReason,
    int UnlockProgress,
    string? BlockedKeyName,
    bool IsSpecialKey,
    bool ResetAutoUnlockTimer);

/// <summary>
/// Pure state machine for Cat Lock detection (simultaneous held keys + rapid typing cluster),
/// unlock evaluation (word sequence or shortcut combination), and live telemetry.
/// </summary>
public sealed class CatLockDetector
{
    private readonly HashSet<int> _activeKeys = [];
    private readonly List<(long TimeMs, int VkCode)> _keyHistory = [];
    private readonly Dictionary<int, long> _lastUpTimes = [];
    private bool _isLocked;
    private int _unlockProgress;

    public bool IsLocked => _isLocked;
    public int HeldKeysCount => _activeKeys.Count;
    public int UnlockProgress => _unlockProgress;

    public int GetClusterSpeedCount(long nowMs, int clusterTimeMs)
    {
        int window = Math.Max(50, clusterTimeMs);
        _keyHistory.RemoveAll(item => nowMs - item.TimeMs >= window);
        return _keyHistory.Count;
    }

    public void SetLocked(bool locked)
    {
        _isLocked = locked;
        _activeKeys.Clear();
        _keyHistory.Clear();
        _unlockProgress = 0;
    }

    public void Reset()
    {
        _isLocked = false;
        _activeKeys.Clear();
        _keyHistory.Clear();
        _lastUpTimes.Clear();
        _unlockProgress = 0;
    }

    public CatLockEventResult ProcessKeyEvent(int vkCode, bool isKeyDown, long nowMs, CatLockSettings settings)
    {
        if (isKeyDown)
        {
            if (_activeKeys.Contains(vkCode))
            {
                // Ignore OS key-repeat events while key is already held.
                return new CatLockEventResult(
                    SuppressKey: _isLocked,
                    LockTriggered: false,
                    TriggerReason: null,
                    IsCinemaMode: false,
                    UnlockTriggered: false,
                    UnlockReason: null,
                    UnlockProgress: _unlockProgress,
                    BlockedKeyName: null,
                    IsSpecialKey: false,
                    ResetAutoUnlockTimer: _isLocked);
            }

            if (_lastUpTimes.TryGetValue(vkCode, out long lastUp) && nowMs - lastUp < 50)
            {
                _activeKeys.Add(vkCode);
                return new CatLockEventResult(
                    SuppressKey: _isLocked,
                    LockTriggered: false,
                    TriggerReason: null,
                    IsCinemaMode: false,
                    UnlockTriggered: false,
                    UnlockReason: null,
                    UnlockProgress: _unlockProgress,
                    BlockedKeyName: null,
                    IsSpecialKey: false,
                    ResetAutoUnlockTimer: _isLocked);
            }

            _activeKeys.Add(vkCode);
        }
        else
        {
            _activeKeys.Remove(vkCode);
            _lastUpTimes[vkCode] = nowMs;
        }

        if (_isLocked)
        {
            if (!isKeyDown)
            {
                return new CatLockEventResult(
                    SuppressKey: true,
                    LockTriggered: false,
                    TriggerReason: null,
                    IsCinemaMode: false,
                    UnlockTriggered: false,
                    UnlockReason: null,
                    UnlockProgress: _unlockProgress,
                    BlockedKeyName: null,
                    IsSpecialKey: false,
                    ResetAutoUnlockTimer: false);
            }

            if (settings.UnlockMethod == CatLockUnlockMethod.Shortcut)
            {
                if (IsShortcutMatch(settings.UnlockShortcut))
                {
                    SetLocked(false);
                    return new CatLockEventResult(
                        SuppressKey: true,
                        LockTriggered: false,
                        TriggerReason: null,
                        IsCinemaMode: false,
                        UnlockTriggered: true,
                        UnlockReason: "Shortcut Key Pressed",
                        UnlockProgress: 0,
                        BlockedKeyName: null,
                        IsSpecialKey: false,
                        ResetAutoUnlockTimer: false);
                }
            }
            else
            {
                string seq = string.IsNullOrWhiteSpace(settings.UnlockSequence) ? "cat" : settings.UnlockSequence.Trim();
                char? ch = TryGetSequenceChar(vkCode);
                if (ch.HasValue)
                {
                    char pressed = char.ToLowerInvariant(ch.Value);
                    char target = char.ToLowerInvariant(seq[_unlockProgress]);
                    if (pressed == target)
                    {
                        _unlockProgress++;
                        if (_unlockProgress >= seq.Length)
                        {
                            SetLocked(false);
                            return new CatLockEventResult(
                                SuppressKey: true,
                                LockTriggered: false,
                                TriggerReason: null,
                                IsCinemaMode: false,
                                UnlockTriggered: true,
                                UnlockReason: "Sequence Successfully Typed",
                                UnlockProgress: seq.Length,
                                BlockedKeyName: null,
                                IsSpecialKey: false,
                                ResetAutoUnlockTimer: false);
                        }
                    }
                    else
                    {
                        _unlockProgress = pressed == char.ToLowerInvariant(seq[0]) ? 1 : 0;
                    }
                }
            }

            string keyName = ChordKeyHelper.GetKeyName(vkCode);
            bool isSpecial = IsSpecialKey(vkCode, keyName);

            return new CatLockEventResult(
                SuppressKey: true,
                LockTriggered: false,
                TriggerReason: null,
                IsCinemaMode: false,
                UnlockTriggered: false,
                UnlockReason: null,
                UnlockProgress: _unlockProgress,
                BlockedKeyName: keyName,
                IsSpecialKey: isSpecial,
                ResetAutoUnlockTimer: true);
        }

        // Unlocked: only evaluate triggers on keydown when enabled.
        if (!isKeyDown || !settings.Enabled)
        {
            return default;
        }

        // 1. Cinema Mode manual shortcut: Ctrl + Alt + C
        var mods = GetActiveModifiers();
        if (mods == (ChordModifiers.Ctrl | ChordModifiers.Alt) && vkCode == 'C')
        {
            SetLocked(true);
            return new CatLockEventResult(
                SuppressKey: true,
                LockTriggered: true,
                TriggerReason: "Shortcut activation (Cinema Mode).",
                IsCinemaMode: true,
                UnlockTriggered: false,
                UnlockReason: null,
                UnlockProgress: 0,
                BlockedKeyName: null,
                IsSpecialKey: false,
                ResetAutoUnlockTimer: false);
        }

        // 2. Simultaneous held keys limit
        int heldLimit = Math.Clamp(settings.HeldKeysLimit, 2, 10);
        if (_activeKeys.Count >= heldLimit)
        {
            int count = _activeKeys.Count;
            SetLocked(true);
            return new CatLockEventResult(
                SuppressKey: true,
                LockTriggered: true,
                TriggerReason: $"{count} keys held simultaneously system-wide.",
                IsCinemaMode: settings.Theme == CatLockTheme.Cinema,
                UnlockTriggered: false,
                UnlockReason: null,
                UnlockProgress: 0,
                BlockedKeyName: null,
                IsSpecialKey: false,
                ResetAutoUnlockTimer: false);
        }

        // 3. Rapid typing cluster detection
        if (settings.ClusterEnabled)
        {
            int clusterWindow = Math.Max(50, settings.ClusterTimeMs);
            int clusterLimit = Math.Clamp(settings.ClusterCount, 2, 20);

            _keyHistory.Add((nowMs, vkCode));
            _keyHistory.RemoveAll(item => nowMs - item.TimeMs >= clusterWindow);

            if (_keyHistory.Count >= clusterLimit)
            {
                int firstKey = _keyHistory[0].VkCode;
                bool hasMultipleUnique = false;
                for (int i = 1; i < _keyHistory.Count; i++)
                {
                    if (_keyHistory[i].VkCode != firstKey)
                    {
                        hasMultipleUnique = true;
                        break;
                    }
                }

                if (hasMultipleUnique)
                {
                    int burstCount = _keyHistory.Count;
                    SetLocked(true);
                    return new CatLockEventResult(
                        SuppressKey: true,
                        LockTriggered: true,
                        TriggerReason: $"{burstCount} keys pressed in rapid succession ({clusterWindow}ms).",
                        IsCinemaMode: settings.Theme == CatLockTheme.Cinema,
                        UnlockTriggered: false,
                        UnlockReason: null,
                        UnlockProgress: 0,
                        BlockedKeyName: null,
                        IsSpecialKey: false,
                        ResetAutoUnlockTimer: false);
                }
            }
        }

        return default;
    }

    public ChordModifiers GetActiveModifiers()
    {
        var mods = ChordModifiers.None;
        foreach (int vk in _activeKeys)
        {
            mods |= ChordKeyHelper.ToModifierFlag(vk);
        }
        return mods;
    }

    public bool IsShortcutMatch(string configuredShortcut)
    {
        if (string.IsNullOrWhiteSpace(configuredShortcut))
        {
            return false;
        }

        var mods = GetActiveModifiers();
        int primaryVk = 0;
        foreach (int vk in _activeKeys)
        {
            if (!ChordKeyHelper.IsModifierKey(vk))
            {
                primaryVk = vk;
                break;
            }
        }

        string current = FormatShortcut(mods, primaryVk);
        return string.Equals(
            NormalizeShortcut(current),
            NormalizeShortcut(configuredShortcut),
            StringComparison.OrdinalIgnoreCase);
    }

    public static string FormatShortcut(ChordModifiers mods, int primaryVk)
    {
        var parts = new List<string>(5);
        if (mods.HasFlag(ChordModifiers.Ctrl)) parts.Add("Ctrl");
        if (mods.HasFlag(ChordModifiers.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ChordModifiers.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ChordModifiers.Win)) parts.Add("Win");

        if (primaryVk != 0 && !ChordKeyHelper.IsModifierKey(primaryVk))
        {
            parts.Add(ChordKeyHelper.GetKeyName(primaryVk));
        }

        return string.Join(" + ", parts);
    }

    private static string NormalizeShortcut(string shortcut)
    {
        var tokens = shortcut.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < tokens.Length; i++)
        {
            if (tokens[i].Equals("Meta", StringComparison.OrdinalIgnoreCase))
            {
                tokens[i] = "Win";
            }
            else if (tokens[i].Equals("Escape", StringComparison.OrdinalIgnoreCase))
            {
                tokens[i] = "Esc";
            }
        }
        return string.Join(" + ", tokens);
    }

    private static char? TryGetSequenceChar(int vkCode)
    {
        if (vkCode is >= 'A' and <= 'Z')
        {
            return (char)vkCode;
        }
        if (vkCode is >= '0' and <= '9')
        {
            return (char)vkCode;
        }
        if (vkCode == ChordKeyHelper.VkSpace)
        {
            return ' ';
        }
        return null;
    }

    private static bool IsSpecialKey(int vkCode, string keyName)
    {
        if (ChordKeyHelper.IsModifierKey(vkCode))
        {
            return false;
        }
        if (vkCode is ChordKeyHelper.VkEscape or ChordKeyHelper.VkReturn or ChordKeyHelper.VkSpace
            or ChordKeyHelper.VkBack or ChordKeyHelper.VkTab)
        {
            return false;
        }
        return keyName.Length > 1;
    }

    public static CatLockSeverity ComputeSeverity(int keysBlocked) => keysBlocked switch
    {
        > 30 => CatLockSeverity.TigerMasher,
        > 10 => CatLockSeverity.HeavyCat,
        _ => CatLockSeverity.MildPaw
    };
}

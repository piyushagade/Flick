using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using Flick.App.Views;
using Flick.Core.CatLock;
using Flick.Core.Keyboard;
using Flick.Core.Models;
using Microsoft.UI.Dispatching;

namespace Flick.App.Services;

public sealed record CatLockLogEntry(DateTimeOffset Timestamp, string Message, string Kind);

/// <summary>
/// Coordinates Cat Lock detection, system-wide key suppression, playful audio synthesis,
/// display sleep prevention, attack analytics persistence, and the lock overlay window.
/// </summary>
public sealed class CatLockService : IDisposable
{
    private const uint EsContinuous = 0x80000000;
    private const uint EsDisplayRequired = 0x00000002;

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint esFlags);

    private readonly CatLockDetector _detector = new();
    private readonly CatLockAudioService _audio = new();
    private readonly object _gate = new();
    private readonly Func<FlickProfile> _getProfile;
    private readonly Action _saveProfile;

    private DispatcherQueue? _uiDispatcher;
    private CatLockOverlayWindow? _overlayWindow;
    private long _attackStartMs;
    private int _attackKeysBlocked;
    private bool _isCleanerMode;
    private volatile bool _isCinemaMode;
    private bool _disposed;

    public bool IsLocked { get { lock (_gate) return _detector.IsLocked; } }
    public bool IsCinemaMode => _isCinemaMode;

    public void ResetUnlockedDetection()
    {
        lock (_gate)
        {
            if (!_detector.IsLocked)
            {
                _detector.Reset();
            }
        }
    }
    public bool IsCleanerMode => _isCleanerMode;
    public int HeldKeysCount { get { lock (_gate) return _detector.HeldKeysCount; } }

    public ObservableCollection<CatLockLogEntry> ActivityLogs { get; } = [];

    public event Action<bool, string>? LockStateChanged;
    public event Action? TelemetryChanged;
    public event Action? AnalyticsChanged;

    public CatLockService(Func<FlickProfile> getProfile, Action saveProfile)
    {
        _getProfile = getProfile;
        _saveProfile = saveProfile;
    }

    public void Start(DispatcherQueue uiDispatcher)
    {
        _uiDispatcher = uiDispatcher;
        AddLog("Cat Lock monitoring initialized.", "system");
    }

    public int GetClusterSpeedCount()
    {
        var settings = _getProfile().Settings.CatLock;
        lock (_gate)
        {
            return _detector.GetClusterSpeedCount(Environment.TickCount64, settings.ClusterTimeMs);
        }
    }

    public void PlayPreviewMeow(int volume) => _audio.PlayMeow(volume);
    public void PlayPreviewChime(int volume) => _audio.PlayChime(volume);
    public void PlayPreviewTap(int volume) => _audio.PlayTap(volume);

    public void PreviewPurr(int volume)
    {
        if (IsLocked) return;
        _audio.StartPurr(volume);
        _ = Task.Delay(1000).ContinueWith(_ =>
        {
            if (!IsLocked) _audio.StopPurr();
        });
    }

    public void UpdatePurrVolume(int volume) => _audio.UpdatePurrVolume(volume);

    /// <summary>
    /// Called on the WH_KEYBOARD_LL thread for every physical key event.
    /// Returns true to swallow the keystroke system-wide.
    /// </summary>
    public bool HandleKeyEvent(int vkCode, bool isKeyDown)
    {
        if (_disposed) return false;

        var profile = _getProfile();
        var settings = profile.Settings.CatLock;
        if (!profile.Settings.IsEnabled && !IsLocked)
        {
            return false;
        }
        if (!settings.Enabled && !IsLocked)
        {
            return false;
        }

        CatLockEventResult result;
        lock (_gate)
        {
            result = _detector.ProcessKeyEvent(vkCode, isKeyDown, Environment.TickCount64, settings);
        }

        if (result.LockTriggered)
        {
            bool cinema = result.IsCinemaMode || settings.Theme == CatLockTheme.Cinema;
            _isCinemaMode = cinema;
            _uiDispatcher?.TryEnqueue(() => ActivateLockUI(result.TriggerReason ?? "Cat detected!", cinema, isCleaner: false));
            return result.SuppressKey;
        }

        if (result.UnlockTriggered)
        {
            _uiDispatcher?.TryEnqueue(() => DeactivateLockUI(result.UnlockReason ?? "Unlocked"));
            return result.SuppressKey;
        }

        if (result.BlockedKeyName is { } keyName)
        {
            int count = Interlocked.Increment(ref _attackKeysBlocked);
            if (settings.SoundEnabled && !_isCinemaMode)
            {
                if (result.IsSpecialKey)
                {
                    _audio.PlayHiss(settings.TapVolume);
                }
                else
                {
                    _audio.PlayTap(settings.TapVolume);
                }
            }

            _uiDispatcher?.TryEnqueue(() =>
            {
                _overlayWindow?.OnBlockedKey(keyName, count, result.UnlockProgress);
            });
        }
        else if (result.ResetAutoUnlockTimer)
        {
            _uiDispatcher?.TryEnqueue(() => _overlayWindow?.ResetAutoUnlockTimer());
        }

        _uiDispatcher?.TryEnqueue(() => TelemetryChanged?.Invoke());
        return result.SuppressKey;
    }

    public void TriggerManualLock(string reason, bool isCinema = false, bool isCleaner = false)
    {
        var settings = _getProfile().Settings.CatLock;
        bool effectiveCinema = isCinema || (!isCleaner && settings.Theme == CatLockTheme.Cinema);

        lock (_gate)
        {
            if (_detector.IsLocked) return;
            _detector.SetLocked(true);
        }

        _isCinemaMode = effectiveCinema;
        _uiDispatcher?.TryEnqueue(() => ActivateLockUI(reason, effectiveCinema, isCleaner));
    }

    public void Unlock(string reason)
    {
        lock (_gate)
        {
            if (!_detector.IsLocked) return;
            _detector.SetLocked(false);
        }

        _uiDispatcher?.TryEnqueue(() => DeactivateLockUI(reason));
    }

    private void ActivateLockUI(string reason, bool isCinema, bool isCleaner)
    {
        var settings = _getProfile().Settings.CatLock;
        _isCinemaMode = isCinema;
        _isCleanerMode = isCleaner;
        _attackStartMs = Environment.TickCount64;
        Interlocked.Exchange(ref _attackKeysBlocked, 0);

        try { SetThreadExecutionState(EsContinuous | EsDisplayRequired); } catch { }

        if (settings.SoundEnabled && !isCinema)
        {
            _audio.PlayMeow(settings.MeowVolume);
            _audio.StartPurr(settings.PurrVolume);
        }

        AddLog($"CAT MODE TRIGGERED: {reason}", "alert");

        _overlayWindow ??= new CatLockOverlayWindow(Unlock);
        _overlayWindow.ShowLock(settings, isCinema, isCleaner);

        LockStateChanged?.Invoke(true, reason);
        TelemetryChanged?.Invoke();
    }

    private void DeactivateLockUI(string reason)
    {
        var profile = _getProfile();
        var settings = profile.Settings.CatLock;

        _audio.StopPurr();
        if (settings.SoundEnabled && !_isCinemaMode)
        {
            _audio.PlayChime(settings.ChimeVolume);
        }

        ReleaseStuckModifiers();
        try { SetThreadExecutionState(EsContinuous); } catch { }

        _overlayWindow?.HideLock();

        int keysBlocked = Interlocked.Exchange(ref _attackKeysBlocked, 0);
        int durationSec = Math.Max(1, (int)Math.Round((Environment.TickCount64 - _attackStartMs) / 1000.0));
        string recordReason = _isCleanerMode ? "Keyboard Cleaning Session" : reason;

        var record = new CatAttackRecord
        {
            TimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Reason = recordReason,
            DurationSeconds = durationSec,
            KeysBlocked = keysBlocked,
            Severity = CatLockDetector.ComputeSeverity(keysBlocked)
        };

        profile.CatAttackHistory.Insert(0, record);
        if (profile.CatAttackHistory.Count > 20)
        {
            profile.CatAttackHistory.RemoveRange(20, profile.CatAttackHistory.Count - 20);
        }
        _saveProfile();

        _isCleanerMode = false;
        _isCinemaMode = false;

        AddLog($"CAT MODE RELEASED: {reason}", "success");
        LockStateChanged?.Invoke(false, reason);
        AnalyticsChanged?.Invoke();
        TelemetryChanged?.Invoke();
    }

    public void ClearAttackHistory()
    {
        var profile = _getProfile();
        profile.CatAttackHistory.Clear();
        _saveProfile();
        AnalyticsChanged?.Invoke();
    }

    public void ClearLogs()
    {
        ActivityLogs.Clear();
        AddLog("Logs cleared.", "info");
    }

    public void AddLog(string message, string kind = "info")
    {
        void Append()
        {
            ActivityLogs.Add(new CatLockLogEntry(DateTimeOffset.Now, message, kind));
            while (ActivityLogs.Count > 100)
            {
                ActivityLogs.RemoveAt(0);
            }
        }

        if (_uiDispatcher is not null && !_uiDispatcher.HasThreadAccess)
        {
            _uiDispatcher.TryEnqueue(Append);
        }
        else
        {
            Append();
        }
    }

    private static unsafe void ReleaseStuckModifiers()
    {
        ushort[] modifiers =
        [
            ChordKeyHelper.VkLControl,
            ChordKeyHelper.VkRControl,
            ChordKeyHelper.VkLShift,
            ChordKeyHelper.VkRShift,
            ChordKeyHelper.VkLMenu,
            ChordKeyHelper.VkRMenu,
            ChordKeyHelper.VkLWin,
            ChordKeyHelper.VkRWin
        ];

        var inputs = new NativeMethods.INPUT[modifiers.Length];
        for (int i = 0; i < modifiers.Length; i++)
        {
            inputs[i] = new NativeMethods.INPUT
            {
                type = NativeMethods.INPUT_KEYBOARD,
                u = new NativeMethods.INPUTUNION
                {
                    ki = new NativeMethods.KEYBDINPUT
                    {
                        wVk = modifiers[i],
                        dwFlags = NativeMethods.KEYEVENTF_KEYUP,
                        dwExtraInfo = KeyboardChordHook.FlickInjectedTag
                    }
                }
            };
        }

        NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>());
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _audio.Dispose();
        _uiDispatcher?.TryEnqueue(() =>
        {
            try { _overlayWindow?.Close(); } catch { }
            _overlayWindow = null;
        });
    }
}

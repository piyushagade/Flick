namespace Flick.Core.Models;

public enum SneakBorderStyle
{
    Fade = 0,
    Solid = 1,
    Glow = 2,
    Ripple = 3,
    None = 4
}

public enum SneakPillPosition
{
    Bottom = 0,
    Top = 1,
    InsideBottom = 2,
    Hidden = 3
}

public enum SneakPillStyle
{
    DarkGlass = 0,
    LightGlass = 1,
    Accent = 2,
    Minimal = 3
}

public enum TaskSwitcherLayout
{
    List = 0,
    Grid = 1
}

/// <summary>
/// Persisted user preferences for the custom Task Switcher overlay.
/// </summary>
public sealed class TaskSwitcherSettings
{
    public TaskSwitcherLayout Layout { get; set; } = TaskSwitcherLayout.Grid;
    public bool ShowPreviews { get; set; } = true;
    public bool GroupByApp { get; set; } = true;
    public bool EnableAnimations { get; set; } = true;
    public bool ShowClosedRecent { get; set; } = true;
    public bool ReplaceAltTab { get; set; } = false;
    public bool ReplaceWinTab { get; set; } = false;
    public List<string> PinnedProcesses { get; set; } = [];
    public Dictionary<string, string> AppAliases { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// User-configurable application and recognition settings.
/// </summary>
public sealed class AppSettings
{
    public bool IsEnabled { get; set; } = true;
    public bool EnableKeyboardChords { get; set; } = true;
    public bool EnableTextExpansion { get; set; } = true;
    public bool EnableSystemEvents { get; set; } = true;
    public int ChordSimultaneousWindowMs { get; set; } = 50;
    public int ChordSequenceTimeoutMs { get; set; } = 1000;
    public bool EnableKnockDetection { get; set; } = false;
    public double KnockSensitivity { get; set; } = 0.65;
    public int KnockPatternTimeoutMs { get; set; } = 480;
    public string? KnockMicrophoneName { get; set; }
    public List<KnockSurfaceProfile> KnockSurfaces { get; set; } = [];
    public bool EnableTouchpadGestures { get; set; } = true;
    public double TouchpadMinSwipeDistance { get; set; } = 0.08;
    public TriggerButton TriggerButton { get; set; } = TriggerButton.Right;
    public double MinimumStrokeLength { get; set; } = 28.0;
    public double RecognitionThreshold { get; set; } = 0.65;
    public bool ShowTrailOverlay { get; set; } = false;
    public string TrailColorHex { get; set; } = "#0078D4";
    public double TrailThickness { get; set; } = 4.5;
    public bool ShowRippleEffect { get; set; } = true;
    public double RippleRadius { get; set; } = 90.0;
    public double RippleThickness { get; set; } = 46.0;
    public double RippleSpeed { get; set; } = 0.8;
    public bool MinimizeToTray { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;
    public bool RunAsAdministrator { get; set; } = false;
    public int? WindowX { get; set; }
    public int? WindowY { get; set; }
    public int? WindowWidth { get; set; }
    public int? WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }
    public bool AutoPauseOnFullscreen { get; set; } = true;
    public GlobalWindowTargetMode WindowTarget { get; set; } = GlobalWindowTargetMode.ActiveWindow;
    public bool ShowActionHudPill { get; set; } = true;
    public bool EnableHotCorners { get; set; } = false;
    public Dictionary<string, string> HotCornerActions { get; set; } = [];
    public Dictionary<string, string> ScopeTrailColors { get; set; } = [];
    public string ThemePreference { get; set; } = "System";
    public string Language { get; set; } = "en";
    public bool HasCompletedLanguageSetup { get; set; } = false;
    public bool HasCompletedTriggerSetup { get; set; } = false;
    public List<string> IgnoredProcesses { get; set; } = ["mstsc", "vncviewer"];
    public List<string> ClosedHistoryBlacklist { get; set; } = ["bins", "bins.exe"];

    // Sneak portal customization
    public SneakBorderStyle SneakBorderStyle { get; set; } = SneakBorderStyle.Ripple;
    public bool SneakAnimateBorder { get; set; } = true;
    public string SneakBorderColorHex { get; set; } = "#8B5CF6";
    public double SneakBorderThickness { get; set; } = 3.0;
    public int SneakDefaultDiameter { get; set; } = 380;
    public double SneakOpacity { get; set; } = 1.0;
    public double SneakFadeWidth { get; set; } = 0.18;
    public SneakPillPosition SneakPillPosition { get; set; } = SneakPillPosition.Bottom;
    public SneakPillStyle SneakPillStyle { get; set; } = SneakPillStyle.DarkGlass;
    public bool SneakHideFromCapture { get; set; } = false;

    // Cat Lock (Secure) protection
    public CatLockSettings CatLock { get; set; } = new();

    // Custom Task Switcher preferences
    public TaskSwitcherSettings TaskSwitcher { get; set; } = new();
}

/// <summary>
/// Root persisted profile containing gestures, rules, and settings.
/// </summary>
public sealed class FlickProfile
{
    public int Version { get; set; } = 1;
    public List<AppScope> Scopes { get; set; } = [];
    public List<GestureDefinition> Gestures { get; set; } = [];
    public List<GestureRule> Rules { get; set; } = [];
    public List<TextExpansionRule> TextExpansions { get; set; } = [];
    public List<CatAttackRecord> CatAttackHistory { get; set; } = [];
    public AppSettings Settings { get; set; } = new();
}

namespace Flick.Core.Models;

public enum CatLockUnlockMethod
{
    Sequence = 0,
    Shortcut = 1
}

public enum CatLockTheme
{
    Synthwave = 0,
    Matrix = 1,
    Laser = 2,
    Cyberpunk = 3,
    Space = 4,
    Lofi = 5,
    Cinema = 6
}

public enum CatLockSeverity
{
    MildPaw = 0,
    HeavyCat = 1,
    TigerMasher = 2
}

/// <summary>
/// Configuration for Cat Lock (Secure-style keyboard lockout when a cat steps on the keyboard).
/// </summary>
public sealed class CatLockSettings
{
    public bool Enabled { get; set; } = true;
    public int HeldKeysLimit { get; set; } = 4;
    public bool ClusterEnabled { get; set; } = true;
    public int ClusterCount { get; set; } = 5;
    public int ClusterTimeMs { get; set; } = 200;
    public CatLockUnlockMethod UnlockMethod { get; set; } = CatLockUnlockMethod.Sequence;
    public string UnlockSequence { get; set; } = "cat";
    public string UnlockShortcut { get; set; } = "Ctrl + Shift + U";
    public bool TimeoutEnabled { get; set; } = true;
    public int AutoTimeoutSeconds { get; set; } = 10;
    public CatLockTheme Theme { get; set; } = CatLockTheme.Synthwave;
    public int CinemaPillHideDelaySeconds { get; set; } = 3;
    public bool SystemLock { get; set; } = true;
    public bool SoundEnabled { get; set; } = true;
    public int MeowVolume { get; set; } = 80;
    public int ChimeVolume { get; set; } = 80;
    public int TapVolume { get; set; } = 80;
    public int PurrVolume { get; set; } = 50;
}

/// <summary>
/// Recorded summary of a Cat Lock session for attack analytics.
/// </summary>
public sealed class CatAttackRecord
{
    public long TimestampMs { get; set; }
    public string Reason { get; set; } = string.Empty;
    public int DurationSeconds { get; set; }
    public int KeysBlocked { get; set; }
    public CatLockSeverity Severity { get; set; }
}

using Flick.Core.CatLock;
using Flick.Core.Keyboard;
using Flick.Core.Models;
using Xunit;

namespace Flick.Core.Tests;

public class CatLockDetectorTests
{
    [Fact]
    public void SimultaneousKeys_TriggersLockAndSuppressesKey()
    {
        var detector = new CatLockDetector();
        var settings = new CatLockSettings { HeldKeysLimit = 4, ClusterEnabled = false };

        Assert.False(detector.ProcessKeyEvent('A', true, 100, settings).LockTriggered);
        Assert.False(detector.ProcessKeyEvent('S', true, 120, settings).LockTriggered);
        Assert.False(detector.ProcessKeyEvent('D', true, 140, settings).LockTriggered);

        var res = detector.ProcessKeyEvent('F', true, 160, settings);
        Assert.True(res.LockTriggered);
        Assert.True(res.SuppressKey);
        Assert.True(detector.IsLocked);
    }

    [Fact]
    public void AutoRepeat_SameKeyHeld_DoesNotCountMultipleTimes()
    {
        var detector = new CatLockDetector();
        var settings = new CatLockSettings { HeldKeysLimit = 3, ClusterEnabled = true, ClusterCount = 3, ClusterTimeMs = 500 };

        for (int i = 0; i < 6; i++)
        {
            var res = detector.ProcessKeyEvent('A', true, 100 + i * 30, settings);
            Assert.False(res.LockTriggered);
        }
        Assert.Equal(1, detector.HeldKeysCount);
        Assert.False(detector.IsLocked);
    }

    [Fact]
    public void RapidCluster_DifferentKeysWithinWindow_TriggersLock()
    {
        var detector = new CatLockDetector();
        var settings = new CatLockSettings { HeldKeysLimit = 8, ClusterEnabled = true, ClusterCount = 4, ClusterTimeMs = 200 };

        int[] keys = ['Q', 'W', 'E', 'R'];
        for (int i = 0; i < 3; i++)
        {
            detector.ProcessKeyEvent(keys[i], true, 1000 + i * 20, settings);
            detector.ProcessKeyEvent(keys[i], false, 1010 + i * 20, settings);
        }

        // Wait 60ms so <50ms bounce guard doesn't skip, still within 200ms window
        var res = detector.ProcessKeyEvent(keys[3], true, 1100, settings);
        Assert.True(res.LockTriggered);
        Assert.True(res.SuppressKey);
        Assert.True(detector.IsLocked);
    }

    [Fact]
    public void SequenceUnlock_TracksProgressAndUnlocks()
    {
        var detector = new CatLockDetector();
        var settings = new CatLockSettings
        {
            UnlockMethod = CatLockUnlockMethod.Sequence,
            UnlockSequence = "cat"
        };
        detector.SetLocked(true);

        var r1 = detector.ProcessKeyEvent('X', true, 100, settings);
        Assert.True(r1.SuppressKey);
        Assert.Equal(0, r1.UnlockProgress);
        Assert.False(r1.UnlockTriggered);

        var r2 = detector.ProcessKeyEvent('C', true, 200, settings);
        Assert.Equal(1, r2.UnlockProgress);

        // Wrong key that starts sequence resets to 1
        var r3 = detector.ProcessKeyEvent('C', true, 300, settings);
        Assert.Equal(1, r3.UnlockProgress);

        var r4 = detector.ProcessKeyEvent('A', true, 400, settings);
        Assert.Equal(2, r4.UnlockProgress);

        var r5 = detector.ProcessKeyEvent('T', true, 500, settings);
        Assert.True(r5.UnlockTriggered);
        Assert.False(detector.IsLocked);
    }

    [Fact]
    public void ShortcutUnlock_MatchesConfiguredCombination()
    {
        var detector = new CatLockDetector();
        var settings = new CatLockSettings
        {
            UnlockMethod = CatLockUnlockMethod.Shortcut,
            UnlockShortcut = "Ctrl + Shift + U"
        };
        detector.SetLocked(true);

        detector.ProcessKeyEvent(ChordKeyHelper.VkLControl, true, 100, settings);
        detector.ProcessKeyEvent(ChordKeyHelper.VkLShift, true, 120, settings);
        var res = detector.ProcessKeyEvent('U', true, 140, settings);

        Assert.True(res.UnlockTriggered);
        Assert.False(detector.IsLocked);
    }

    [Fact]
    public void CinemaShortcut_CtrlAltC_TriggersCinemaLock()
    {
        var detector = new CatLockDetector();
        var settings = new CatLockSettings { Enabled = true };

        detector.ProcessKeyEvent(ChordKeyHelper.VkLControl, true, 100, settings);
        detector.ProcessKeyEvent(ChordKeyHelper.VkLMenu, true, 120, settings);
        var res = detector.ProcessKeyEvent('C', true, 140, settings);

        Assert.True(res.LockTriggered);
        Assert.True(res.IsCinemaMode);
        Assert.True(res.SuppressKey);
    }

    [Fact]
    public void ComputeSeverity_MatchesThresholds()
    {
        Assert.Equal(CatLockSeverity.MildPaw, CatLockDetector.ComputeSeverity(0));
        Assert.Equal(CatLockSeverity.MildPaw, CatLockDetector.ComputeSeverity(10));
        Assert.Equal(CatLockSeverity.HeavyCat, CatLockDetector.ComputeSeverity(11));
        Assert.Equal(CatLockSeverity.HeavyCat, CatLockDetector.ComputeSeverity(30));
        Assert.Equal(CatLockSeverity.TigerMasher, CatLockDetector.ComputeSeverity(31));
    }
}

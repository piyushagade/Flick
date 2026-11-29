using Flick.Core.Models;
using Flick.Core.Recognition;
using Flick.Core.Rules;
using Flick.Core.Storage;
using Flick.Core.Touchpad;
using Xunit;

namespace Flick.Core.Tests;

public sealed class GestureEngineTests
{
    private readonly GestureRecognizer _recognizer = new();
    private readonly List<GestureDefinition> _defaults = DefaultProfileFactory.CreateDefaultGestures();

    [Theory]
    [InlineData("builtin-left", 500, 200, 200, 200)]
    [InlineData("builtin-right", 100, 200, 450, 200)]
    [InlineData("builtin-up", 300, 500, 300, 150)]
    [InlineData("builtin-down", 300, 100, 300, 450)]
    public void Recognizer_DistinguishesDirectionalSwipes(
        string expectedId, double x1, double y1, double x2, double y2)
    {
        var stroke = new List<GesturePoint>
        {
            new(x1, y1),
            new((x1 + x2) / 2, (y1 + y2) / 2),
            new(x2, y2)
        };

        var result = _recognizer.Recognize(stroke, _defaults, threshold: 0.65);

        Assert.NotNull(result.Gesture);
        Assert.Equal(expectedId, result.Gesture!.Id);
        Assert.True(result.Score >= 0.85);
    }

    [Fact]
    public void Recognizer_MatchesScaledAndTranslatedLShape()
    {
        var stroke = new List<GesturePoint>
        {
            new(420, 310),
            new(422, 410),
            new(420, 520),
            new(530, 518),
            new(640, 520)
        };

        var result = _recognizer.Recognize(stroke, _defaults, threshold: 0.65);

        Assert.NotNull(result.Gesture);
        Assert.Equal("builtin-down-right", result.Gesture!.Id);
    }

    [Fact]
    public void Recognizer_RejectsUnrelatedScribbleBelowThreshold()
    {
        var scribble = new List<GesturePoint>
        {
            new(0, 0), new(50, 10), new(10, 40), new(80, 30), new(20, 90), new(90, 80)
        };

        var result = _recognizer.Recognize(scribble, _defaults, threshold: 0.80);

        Assert.Null(result.Gesture);
    }

    [Fact]
    public void RuleMatcher_PrefersAppSpecificRuleOverGlobal()
    {
        var matcher = new RuleMatcher();
        var rules = new List<GestureRule>
        {
            new() { Id = "global", GestureId = "builtin-left", ApplicationFilter = "*", ActionPayload = "Global" },
            new() { Id = "edge", GestureId = "builtin-left", ApplicationFilter = "msedge, chrome", ActionPayload = "Browser" }
        };

        var matchedEdge = matcher.FindBestMatch("builtin-left", "msedge.exe", rules);
        var matchedNotepad = matcher.FindBestMatch("builtin-left", "notepad", rules);

        Assert.Equal("edge", matchedEdge?.Id);
        Assert.Equal("global", matchedNotepad?.Id);
    }

    [Fact]
    public void RuleMatcher_SkipsDisabledRules()
    {
        var matcher = new RuleMatcher();
        var rules = new List<GestureRule>
        {
            new() { Id = "disabled", GestureId = "builtin-up", ApplicationFilter = "*", IsEnabled = false }
        };

        var matched = matcher.FindBestMatch("builtin-up", "explorer", rules);
        Assert.Null(matched);
    }

    [Fact]
    public void RuleMatcher_DetectsIgnoredProcesses()
    {
        Assert.True(RuleMatcher.IsProcessIgnored("MSTSC.exe", ["mstsc", "vncviewer"]));
        Assert.False(RuleMatcher.IsProcessIgnored("msedge", ["mstsc", "vncviewer"]));
    }

    [Fact]
    public void StrokeSmoother_PreservesEndpointsAndSmoothsJitter()
    {
        var jittery = new List<GesturePoint>
        {
            new(0, 0), new(20, 12), new(40, -10), new(60, 10), new(80, -8), new(100, 0)
        };

        var smoothed = StrokeSmoother.Smooth(jittery, denoisePasses: 3, chaikinIterations: 2);

        Assert.True(smoothed.Length > jittery.Count);
        Assert.Equal(jittery[0], smoothed[0]);
        Assert.Equal(jittery[^1], smoothed[^1]);

        double maxAbsY = smoothed.Max(p => Math.Abs(p.Y));
        Assert.True(maxAbsY < 8.0);
    }

    [Fact]
    public void Recognizer_RecognizeRanked_ReturnsAllPassingTemplatesSorted()
    {
        var customDown = new GestureDefinition
        {
            Id = "custom-down",
            Name = "Minimize Shape",
            Points = [new(0, 0), new(2, 50), new(0, 100)]
        };
        var library = new List<GestureDefinition>(_defaults) { customDown };
        var stroke = new List<GesturePoint> { new(300, 100), new(300, 250), new(300, 400) };

        var ranked = _recognizer.RecognizeRanked(stroke, library, threshold: 0.70);

        Assert.Contains(ranked, r => r.Gesture!.Id == "builtin-down");
        Assert.Contains(ranked, r => r.Gesture!.Id == "custom-down");
        Assert.True(ranked[0].Score >= ranked[1].Score);
    }

    [Fact]
    public void RuleMatcher_MatchesWindowTitleAndModifiers()
    {
        var matcher = new RuleMatcher();
        var rules = new List<GestureRule>
        {
            new() { Id = "base", GestureId = "builtin-left", ApplicationFilter = "msedge", ActionPayload = "Back" },
            new()
            {
                Id = "yt-ctrl",
                GestureId = "builtin-left",
                ApplicationFilter = "msedge",
                WindowTitleFilter = "YouTube",
                RequiredModifiers = ModifierKeyFilter.Ctrl,
                ActionPayload = "PrevVideo"
            },
            new()
            {
                Id = "regex-docs",
                GestureId = "builtin-left",
                ApplicationFilter = "msedge",
                WindowTitleFilter = "regex:.*Docs.*",
                ActionPayload = "DocsBack"
            }
        };

        // Without Ctrl or matching title -> base
        Assert.Equal("base", matcher.FindBestMatch("builtin-left", "msedge", rules, GestureInputSource.Mouse, 0, "GitHub", ModifierKeyFilter.None)?.Id);

        // With YouTube title + Ctrl -> yt-ctrl
        Assert.Equal("yt-ctrl", matcher.FindBestMatch("builtin-left", "msedge", rules, GestureInputSource.Mouse, 0, "Music - YouTube", ModifierKeyFilter.Ctrl)?.Id);

        // With Docs regex title -> regex-docs
        Assert.Equal("regex-docs", matcher.FindBestMatch("builtin-left", "msedge", rules, GestureInputSource.Mouse, 0, "API Docs - Edge", ModifierKeyFilter.None)?.Id);
    }

    [Fact]
    public void Recognizer_MatchesPerFingerDivergingStrokes()
    {
        var splitOut = new GestureDefinition
        {
            Id = "split-out",
            Name = "2F Split Out",
            Points = [new(0.5, 0.5), new(0.51, 0.5)],
            FingerStrokes =
            [
                [new(0.4, 0.5), new(0.1, 0.5)],
                [new(0.6, 0.5), new(0.9, 0.5)]
            ]
        };

        IReadOnlyList<IReadOnlyList<GesturePoint>> candidateFingers =
        [
            new List<GesturePoint> { new(0.42, 0.5), new(0.12, 0.5) },
            new List<GesturePoint> { new(0.58, 0.5), new(0.88, 0.5) }
        ];

        var ranked = _recognizer.RecognizeRanked(
            [new(0.5, 0.5), new(0.51, 0.5)],
            [splitOut],
            threshold: 0.70,
            fingerPaths: candidateFingers);

        Assert.Single(ranked);
        Assert.Equal("split-out", ranked[0].Gesture!.Id);
    }

    [Fact]
    public void RepetitionGate_RequiresNConsecutiveMatchesWithinWindow()
    {
        var gate = new RepetitionGate { RepetitionWindow = TimeSpan.FromSeconds(2) };
        var rule = new GestureRule { Id = "triple", RequiredRepetitions = 3 };
        var t0 = DateTimeOffset.UtcNow;

        var r1 = gate.RegisterMatch(rule, t0);
        Assert.False(r1.ShouldExecute);
        Assert.Equal(1, r1.CurrentCount);

        var r2 = gate.RegisterMatch(rule, t0.AddMilliseconds(500));
        Assert.False(r2.ShouldExecute);
        Assert.Equal(2, r2.CurrentCount);

        var r3 = gate.RegisterMatch(rule, t0.AddMilliseconds(1000));
        Assert.True(r3.ShouldExecute);
        Assert.Equal(3, r3.CurrentCount);

        // Next cycle resets back to 1/3
        var r4 = gate.RegisterMatch(rule, t0.AddMilliseconds(1300));
        Assert.False(r4.ShouldExecute);
        Assert.Equal(1, r4.CurrentCount);
    }

    [Fact]
    public void GestureSequenceTracker_MatchesFourFingerSwipeThenMouseWave()
    {
        var tracker = new GestureSequenceTracker { StepTimeout = TimeSpan.FromSeconds(2) };
        var rule = new GestureRule
        {
            Id = "seq-1",
            GestureId = "builtin-down",
            InputSource = GestureInputSource.Touchpad,
            FingerCount = 4,
            FollowUpGestures =
            [
                new GestureSequenceStep
                {
                    GestureId = "custom-wave",
                    InputSource = GestureInputSource.Mouse,
                    FingerCount = 0
                }
            ]
        };

        var t0 = DateTimeOffset.UtcNow;
        var started = tracker.BeginSequence(rule, t0);
        Assert.Null(started.CompletedRule);
        Assert.Equal(1, started.CurrentStep);
        Assert.Equal(2, started.TotalSteps);

        // Wrong follow-up does not complete sequence
        var wrong = tracker.TryAdvance(["builtin-left"], GestureInputSource.Mouse, 0, t0.AddMilliseconds(400));
        Assert.Null(wrong);

        // Matching mouse wave completes sequence
        var completed = tracker.TryAdvance(["custom-wave"], GestureInputSource.Mouse, 0, t0.AddMilliseconds(800));
        Assert.NotNull(completed);
        Assert.Equal("seq-1", completed!.Value.CompletedRule?.Id);
        Assert.False(tracker.HasActiveSequence);
    }

    [Fact]
    public void ProfileStore_RoundTripsProfileToDisk()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"flick-test-{Guid.NewGuid():N}.json");
        try
        {
            var store = new ProfileStore(tempPath);
            var profile = DefaultProfileFactory.CreateDefault();
            profile.Settings.MinimumStrokeLength = 42;
            store.Save(profile);

            var reloaded = store.Load();
            Assert.Equal(42, reloaded.Settings.MinimumStrokeLength);
            Assert.Equal(profile.Gestures.Count, reloaded.Gestures.Count);
            Assert.Equal(profile.Rules.Count, reloaded.Rules.Count);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [Fact]
    public void Recognizer_MatchesTwoFingerVRegardlessOfFingerOrder()
    {
        List<GesturePoint> leftV = [new(0.15, 0.30), new(0.28, 0.75), new(0.42, 0.32)];
        List<GesturePoint> rightV = [new(0.24, 0.22), new(0.38, 0.68), new(0.53, 0.25)];
        List<GesturePoint> centroidV = [new(0.195, 0.26), new(0.33, 0.715), new(0.475, 0.285)];

        var template = new GestureDefinition
        {
            Id = "two-finger-v",
            Name = "Follow-Up 2F #2",
            IsBuiltIn = false,
            Points = [.. GestureRecognizer.Resample(centroidV, 32)],
            FingerStrokes =
            [
                [.. GestureRecognizer.Resample(leftV, 32)],
                [.. GestureRecognizer.Resample(rightV, 32)]
            ]
        };

        // Reversed finger order (right finger landed before left finger)
        IReadOnlyList<IReadOnlyList<GesturePoint>> swappedCandidate = [rightV, leftV];

        var ranked = _recognizer.RecognizeRanked(
            centroidV,
            [template],
            threshold: 0.65,
            fingerPaths: swappedCandidate);

        Assert.Single(ranked);
        Assert.Equal("two-finger-v", ranked[0].Gesture!.Id);
        Assert.True(ranked[0].Score >= 0.90, $"Expected high score, got {ranked[0].Score:F3}");
    }

    [Fact]
    public void ProfileStore_MigratesLegacyPadScaledTwoFingerVGesture()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"flick-test-{Guid.NewGuid():N}.json");
        try
        {
            List<GesturePoint> rawLeftV = [new(0.15, 0.30), new(0.28, 0.75), new(0.42, 0.32)];
            List<GesturePoint> rawRightV = [new(0.24, 0.22), new(0.38, 0.68), new(0.53, 0.25)];
            List<GesturePoint> rawCentroidV = [new(0.195, 0.26), new(0.33, 0.715), new(0.475, 0.285)];

            // Simulate the legacy 380x145 pad-scaled FingerStrokes (340 x 105 usable area, 20px margin)
            static List<GesturePoint> PadScale(List<GesturePoint> pts) =>
                pts.Select(p => new GesturePoint(20 + p.X * 340.0, 20 + p.Y * 105.0)).ToList();

            var legacyGesture = new GestureDefinition
            {
                Id = "legacy-2f-v",
                Name = "Follow-Up 2F #2",
                IsBuiltIn = false,
                Points = [.. GestureRecognizer.Resample(rawCentroidV, 32)],
                FingerStrokes =
                [
                    [.. GestureRecognizer.Resample(PadScale(rawLeftV), 32)],
                    [.. GestureRecognizer.Resample(PadScale(rawRightV), 32)]
                ]
            };

            var store = new ProfileStore(tempPath);
            var profile = DefaultProfileFactory.CreateDefault();
            profile.Gestures.Add(legacyGesture);
            store.Save(profile);

            var reloaded = store.Load();
            var migrated = reloaded.Gestures.Single(g => g.Id == "legacy-2f-v");

            Assert.NotNull(migrated.FingerStrokes);
            Assert.All(migrated.FingerStrokes!, stroke =>
                Assert.All(stroke, p =>
                {
                    Assert.InRange(p.X, 0.0, 1.0);
                    Assert.InRange(p.Y, 0.0, 1.0);
                }));

            var ranked = _recognizer.RecognizeRanked(
                rawCentroidV,
                [migrated],
                threshold: 0.65,
                fingerPaths: [rawLeftV, rawRightV]);

            Assert.Single(ranked);
            Assert.Equal("legacy-2f-v", ranked[0].Gesture!.Id);
            Assert.True(ranked[0].Score >= 0.90, $"Expected migrated 2F V score >= 0.90, got {ranked[0].Score:F3}");
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    [Fact]
    public void Recognizer_DistinguishesWavyDownSwipeFromStraightDownSwipe()
    {
        List<GesturePoint> wavyDown =
        [
            new(0.376, 0.353),
            new(0.294, 0.445),
            new(0.410, 0.481),
            new(0.323, 0.567),
            new(0.280, 0.661)
        ];

        List<GesturePoint> straightDown =
        [
            new(0.35, 0.35),
            new(0.35, 0.50),
            new(0.35, 0.66)
        ];

        List<GesturePoint> slightlyWobblyStraightDown =
        [
            new(0.35, 0.35),
            new(0.36, 0.45),
            new(0.34, 0.55),
            new(0.35, 0.66)
        ];

        var wavyTemplate = new GestureDefinition
        {
            Id = "wavy-down",
            Name = "Wavy Down",
            IsBuiltIn = false,
            Points = [.. GestureRecognizer.Resample(wavyDown, 32)]
        };

        var straightTemplate = new GestureDefinition
        {
            Id = "straight-down",
            Name = "Straight Down",
            IsBuiltIn = false,
            Points = [.. GestureRecognizer.Resample(straightDown, 32)]
        };

        // Straight down should match straight template, NOT wavy template
        var straightMatches = _recognizer.RecognizeRanked(straightDown, [wavyTemplate, straightTemplate], threshold: 0.65);
        Assert.Single(straightMatches);
        Assert.Equal("straight-down", straightMatches[0].Gesture!.Id);

        // Wavy down should match wavy template, NOT straight template
        var wavyMatches = _recognizer.RecognizeRanked(wavyDown, [wavyTemplate, straightTemplate], threshold: 0.65);
        Assert.Single(wavyMatches);
        Assert.Equal("wavy-down", wavyMatches[0].Gesture!.Id);

        // Slightly wobbly straight swipe should still match straight template
        var wobblyMatches = _recognizer.RecognizeRanked(slightlyWobblyStraightDown, [wavyTemplate, straightTemplate], threshold: 0.65);
        Assert.Single(wobblyMatches);
        Assert.Equal("straight-down", wobblyMatches[0].Gesture!.Id);
    }

    [Fact]
    public void GestureSequenceTracker_ReportsExpectsTouchpadStepDuringFollowUpWindow()
    {
        var tracker = new GestureSequenceTracker { StepTimeout = TimeSpan.FromSeconds(2) };
        var rule = new GestureRule
        {
            Id = "seq-tp",
            GestureId = "primary-4f",
            InputSource = GestureInputSource.Touchpad,
            FingerCount = 4,
            FollowUpGestures =
            [
                new GestureSequenceStep
                {
                    GestureId = "followup-2f-v",
                    InputSource = GestureInputSource.Touchpad,
                    FingerCount = 2
                }
            ]
        };

        var t0 = DateTimeOffset.UtcNow;
        Assert.False(tracker.ExpectsTouchpadStep);

        tracker.BeginSequence(rule, t0);
        Assert.True(tracker.ExpectsTouchpadStep);

        var completed = tracker.TryAdvance(["followup-2f-v"], GestureInputSource.Touchpad, 2, t0.AddMilliseconds(500));
        Assert.NotNull(completed?.CompletedRule);
        Assert.False(tracker.ExpectsTouchpadStep);
    }

    [Fact]
    public void GestureSequenceTracker_DisambiguatesMultipleBranchingFollowUpRules()
    {
        var tracker = new GestureSequenceTracker { StepTimeout = TimeSpan.FromSeconds(2) };
        var closeWindow = new GestureRule
        {
            Id = "close-window",
            Name = "Close Window",
            GestureId = "primary-4f-down",
            InputSource = GestureInputSource.Touchpad,
            FingerCount = 4,
            FollowUpGestures =
            [
                new GestureSequenceStep
                {
                    GestureId = "followup-2f-wavy",
                    InputSource = GestureInputSource.Touchpad,
                    FingerCount = 2
                }
            ]
        };
        var lockWindows = new GestureRule
        {
            Id = "lock-windows",
            Name = "Lock Windows",
            GestureId = "primary-4f-down",
            InputSource = GestureInputSource.Touchpad,
            FingerCount = 4,
            FollowUpGestures =
            [
                new GestureSequenceStep
                {
                    GestureId = "followup-2f-v",
                    InputSource = GestureInputSource.Touchpad,
                    FingerCount = 2
                }
            ]
        };

        var matcher = new RuleMatcher();
        var topMatches = matcher.FindMatches("primary-4f-down", "chrome", [closeWindow, lockWindows], GestureInputSource.Touchpad, 4);
        Assert.Equal(2, topMatches.Count);

        var t0 = DateTimeOffset.UtcNow;

        // Branch 1: 4F down -> 2F V triggers Lock Windows
        tracker.BeginSequence([closeWindow, lockWindows], t0);
        Assert.Equal(2, tracker.ActiveRuleCount);
        Assert.True(tracker.ExpectsTouchpadStep);

        var lockResult = tracker.TryAdvance(["followup-2f-v"], GestureInputSource.Touchpad, 2, t0.AddMilliseconds(400));
        Assert.NotNull(lockResult);
        Assert.Equal("lock-windows", lockResult!.Value.CompletedRule?.Id);
        Assert.False(tracker.HasActiveSequence);

        // Branch 2: 4F down -> 2F wavy triggers Close Window
        tracker.BeginSequence([closeWindow, lockWindows], t0.AddSeconds(5));
        var closeResult = tracker.TryAdvance(["followup-2f-wavy"], GestureInputSource.Touchpad, 2, t0.AddSeconds(5).AddMilliseconds(400));
        Assert.NotNull(closeResult);
        Assert.Equal("close-window", closeResult!.Value.CompletedRule?.Id);
        Assert.False(tracker.HasActiveSequence);
    }

    private static List<GesturePoint> MakeEllipse(double cx, double cy, double rx, double ry, double startAngleRad, bool clockwise, int count = 36)
    {
        var pts = new List<GesturePoint>(count + 1);
        double dir = clockwise ? 1.0 : -1.0;
        for (int i = 0; i <= count; i++)
        {
            double a = startAngleRad + dir * (2.0 * Math.PI * i / count);
            pts.Add(new GesturePoint(cx + rx * Math.Cos(a), cy + ry * Math.Sin(a)));
        }
        return pts;
    }

    [Fact]
    public void Recognizer_IgnoreStartPoint_MatchesClosedLoopFromAnyStartAndDirection()
    {
        var tmpl = new GestureDefinition
        {
            Id = "oval-3f",
            Name = "3F Oval",
            Points = MakeEllipse(0.5, 0.5, 0.14, 0.07, startAngleRad: -Math.PI / 2, clockwise: false),
            FingerStrokes =
            [
                MakeEllipse(0.30, 0.52, 0.12, 0.06, -Math.PI / 2, false),
                MakeEllipse(0.50, 0.44, 0.12, 0.06, -Math.PI / 2, false),
                MakeEllipse(0.70, 0.50, 0.12, 0.06, -Math.PI / 2, false)
            ]
        };

        // Drawn starting at 3 o'clock (angle = 0) and clockwise
        var candCentroid = MakeEllipse(0.5, 0.5, 0.14, 0.07, startAngleRad: 0, clockwise: true);
        IReadOnlyList<IReadOnlyList<GesturePoint>> candFingers =
        [
            MakeEllipse(0.32, 0.50, 0.11, 0.055, 0, true),
            MakeEllipse(0.50, 0.45, 0.11, 0.055, 0, true),
            MakeEllipse(0.68, 0.51, 0.11, 0.055, 0, true)
        ];

        var strict = _recognizer.RecognizeRanked(candCentroid, [tmpl], threshold: 0.65, fingerPaths: candFingers);
        Assert.Empty(strict);

        var relaxed = _recognizer.RecognizeRanked(
            candCentroid,
            [tmpl],
            threshold: 0.65,
            fingerPaths: candFingers,
            optionsResolver: _ => new GestureMatchOptions(IgnoreStartPoint: true));

        Assert.Single(relaxed);
        Assert.True(relaxed[0].Score >= 0.85, $"Expected high closed-loop score, got {relaxed[0].Score:F3}");

        // Straight swipe should still be rejected even with IgnoreStartPoint
        List<GesturePoint> straight = [new(0.2, 0.5), new(0.8, 0.5)];
        var straightMatch = _recognizer.RecognizeRanked(
            straight,
            [tmpl],
            threshold: 0.65,
            optionsResolver: _ => new GestureMatchOptions(IgnoreStartPoint: true));
        Assert.Empty(straightMatch);
    }

    [Fact]
    public void Recognizer_IgnoreAspectRatio_MatchesCircleAgainstWideOval()
    {
        var wideOval = new GestureDefinition
        {
            Id = "wide-oval",
            Name = "Wide Oval",
            Points = MakeEllipse(0.5, 0.5, 0.25, 0.07, 0, true)
        };
        var roundCircle = MakeEllipse(0.5, 0.5, 0.15, 0.15, 0, true);

        var strict = _recognizer.RecognizeRanked(roundCircle, [wideOval], threshold: 0.65);
        var stretched = _recognizer.RecognizeRanked(
            roundCircle,
            [wideOval],
            threshold: 0.65,
            optionsResolver: _ => new GestureMatchOptions(IgnoreAspectRatio: true));

        Assert.Single(stretched);
        double strictScore = strict.Count > 0 ? strict[0].Score : 0;
        Assert.True(stretched[0].Score > strictScore && stretched[0].Score >= 0.80, $"Expected stretched score > {strictScore:F3} and >= 0.80, got {stretched[0].Score:F3}");
    }

    [Fact]
    public void Recognizer_MatchFingerFormation_DistinguishesSpacingAndVerticalOffsets()
    {
        var tmpl = new GestureDefinition
        {
            Id = "formation-3f",
            Name = "3F Staggered",
            Points = [new(0.5, 0.3), new(0.5, 0.7)],
            FingerStrokes =
            [
                [new(0.30, 0.20), new(0.30, 0.60)],
                [new(0.50, 0.40), new(0.50, 0.80)],
                [new(0.70, 0.20), new(0.70, 0.60)]
            ]
        };

        // Same individual vertical swipes, but flat horizontal alignment instead of V-staggered
        IReadOnlyList<IReadOnlyList<GesturePoint>> flatFingers =
        [
            [new(0.30, 0.30), new(0.30, 0.70)],
            [new(0.50, 0.30), new(0.50, 0.70)],
            [new(0.70, 0.30), new(0.70, 0.70)]
        ];

        var withoutFormation = _recognizer.RecognizeRanked(
            [new(0.5, 0.3), new(0.5, 0.7)],
            [tmpl],
            threshold: 0.65,
            fingerPaths: flatFingers,
            optionsResolver: _ => new GestureMatchOptions(MatchFingerFormation: false));

        var withFormation = _recognizer.RecognizeRanked(
            [new(0.5, 0.3), new(0.5, 0.7)],
            [tmpl],
            threshold: 0.65,
            fingerPaths: flatFingers,
            optionsResolver: _ => new GestureMatchOptions(MatchFingerFormation: true));

        Assert.Single(withoutFormation);
        Assert.True(withFormation.Count == 0 || withFormation[0].Score < withoutFormation[0].Score);
    }

    [Fact]
    public void TouchpadTracker_And_RuleMatcher_DistinguishSmallMediumLargeFingerSpacing()
    {
        var tracker = new TouchpadGestureTracker();

        // Small spacing (spread ~ 0.06)
        tracker.ProcessFrame([new(1, 0.44, 0.30), new(2, 0.56, 0.30)]);
        tracker.ProcessFrame([new(1, 0.44, 0.55), new(2, 0.56, 0.55)]);
        var smallResult = tracker.ProcessFrame([]);
        Assert.NotNull(smallResult);
        Assert.Equal(FingerSpacingMode.Small, TouchpadGestureTracker.ClassifyFingerSpacing(smallResult!.Value.MedianFingerSpread));

        // Large spacing (spread ~ 0.32)
        tracker.ProcessFrame([new(1, 0.18, 0.30), new(2, 0.82, 0.30)]);
        tracker.ProcessFrame([new(1, 0.18, 0.55), new(2, 0.82, 0.55)]);
        var largeResult = tracker.ProcessFrame([]);
        Assert.NotNull(largeResult);
        Assert.Equal(FingerSpacingMode.Large, TouchpadGestureTracker.ClassifyFingerSpacing(largeResult!.Value.MedianFingerSpread));

        var smallRule = new GestureRule
        {
            Id = "small-rule",
            GestureId = "builtin-down",
            InputSource = GestureInputSource.Touchpad,
            FingerCount = 2,
            FingerSpacing = FingerSpacingMode.Small
        };
        var largeRule = new GestureRule
        {
            Id = "large-rule",
            GestureId = "builtin-down",
            InputSource = GestureInputSource.Touchpad,
            FingerCount = 2,
            FingerSpacing = FingerSpacingMode.Large
        };

        var matcher = new RuleMatcher();
        Assert.Equal("small-rule", matcher.FindBestMatch("builtin-down", "chrome", [smallRule, largeRule], GestureInputSource.Touchpad, 2, fingerSpread: smallResult.Value.MedianFingerSpread)?.Id);
        Assert.Equal("large-rule", matcher.FindBestMatch("builtin-down", "chrome", [smallRule, largeRule], GestureInputSource.Touchpad, 2, fingerSpread: largeResult.Value.MedianFingerSpread)?.Id);
    }

    [Fact]
    public void GestureSequenceTracker_SupportsPerStepRequiredRepetitions()
    {
        var tracker = new GestureSequenceTracker { StepTimeout = TimeSpan.FromSeconds(2) };
        var rule = new GestureRule
        {
            Id = "seq-rep",
            GestureId = "primary-4f",
            InputSource = GestureInputSource.Touchpad,
            FingerCount = 4,
            FollowUpGestures =
            [
                new GestureSequenceStep
                {
                    GestureId = "builtin-tap",
                    InputSource = GestureInputSource.Touchpad,
                    FingerCount = 2,
                    RequiredRepetitions = 2
                }
            ]
        };

        var t0 = DateTimeOffset.UtcNow;
        tracker.BeginSequence(rule, t0);

        // First 2F tap -> still pending (1/2)
        var first = tracker.TryAdvance(["builtin-tap"], GestureInputSource.Touchpad, 2, t0.AddMilliseconds(300));
        Assert.NotNull(first);
        Assert.Null(first!.Value.CompletedRule);
        Assert.NotNull(first.Value.PendingRule);
        Assert.True(tracker.HasActiveSequence);

        // Second 2F tap -> completes sequence
        var second = tracker.TryAdvance(["builtin-tap"], GestureInputSource.Touchpad, 2, t0.AddMilliseconds(600));
        Assert.NotNull(second);
        Assert.Equal("seq-rep", second!.Value.CompletedRule?.Id);
        Assert.False(tracker.HasActiveSequence);
    }

    [Fact]
    public void TouchpadTracker_And_Recognizer_SupportHoldAndDrawGestures()
    {
        var tracker = new TouchpadGestureTracker();

        // Finger 1 stays stationary at (0.30, 0.50); Finger 2 swipes right from (0.45, 0.50) -> (0.85, 0.50)
        // Even though spread increases, this must be Swipe (not PinchOut).
        tracker.ProcessFrame([new(1, 0.30, 0.50), new(2, 0.45, 0.50)]);
        tracker.ProcessFrame([new(1, 0.30, 0.50), new(2, 0.65, 0.50)]);
        tracker.ProcessFrame([new(1, 0.30, 0.50), new(2, 0.85, 0.50)]);
        var result = tracker.ProcessFrame([]);

        Assert.NotNull(result);
        Assert.Equal(TouchpadGestureKind.Swipe, result!.Value.Kind);
        Assert.Equal(2, result.Value.FingerCount);

        var anchorSwipeTemplate = new GestureDefinition
        {
            Id = "anchor-swipe-right",
            Name = "Anchor + Swipe Right",
            Points = [new(0.375, 0.50), new(0.575, 0.50)],
            FingerStrokes =
            [
                [new(0.30, 0.50), new(0.30, 0.50)],
                [new(0.45, 0.50), new(0.85, 0.50)]
            ]
        };

        var twoFingerSwipeTemplate = new GestureDefinition
        {
            Id = "two-finger-swipe-right",
            Name = "2F Swipe Right",
            Points = [new(0.35, 0.50), new(0.75, 0.50)],
            FingerStrokes =
            [
                [new(0.30, 0.50), new(0.70, 0.50)],
                [new(0.40, 0.50), new(0.80, 0.50)]
            ]
        };

        // Anchor + Swipe Right should match anchorSwipeTemplate and NOT twoFingerSwipeTemplate
        var ranked = _recognizer.RecognizeRanked(
            result.Value.CentroidPath,
            [anchorSwipeTemplate, twoFingerSwipeTemplate],
            threshold: 0.65,
            fingerPaths: result.Value.FingerPaths);

        Assert.Single(ranked);
        Assert.Equal("anchor-swipe-right", ranked[0].Gesture!.Id);
    }
}

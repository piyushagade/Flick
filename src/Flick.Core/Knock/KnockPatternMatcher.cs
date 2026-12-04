using Flick.Core.Models;
using Flick.Core.Rules;

namespace Flick.Core.Knock;

public sealed record KnockSequenceMatch(
    GestureRule Rule,
    int KnockCount,
    string SurfaceName,
    double Confidence);

/// <summary>
/// Accumulates knock events into rhythmic sequences and matches them against
/// enabled <see cref="TriggerType.KnockPattern"/> rules.
/// </summary>
public sealed class KnockPatternMatcher
{
    private readonly List<KnockOnsetEvent> _pending = [];
    private long _lastKnockMs;

    public bool HasPending => _pending.Count > 0;

    public void AddKnock(KnockOnsetEvent knock)
    {
        _pending.Add(knock);
        _lastKnockMs = knock.TimestampMs;
    }

    public void Reset()
    {
        _pending.Clear();
        _lastKnockMs = 0;
    }

    public KnockSequenceMatch? TryFinalizeIfExpired(
        long nowMs,
        int timeoutMs,
        IEnumerable<GestureRule> rules,
        IReadOnlyList<KnockSurfaceProfile> surfaces,
        string? foregroundProcessName,
        string? windowTitle,
        bool touchpadContactCorroborated = false)
    {
        if (_pending.Count == 0 || (nowMs - _lastKnockMs) < timeoutMs)
        {
            return null;
        }

        return FinalizeNow(rules, surfaces, foregroundProcessName, windowTitle, touchpadContactCorroborated);
    }

    public KnockSequenceMatch? FinalizeNow(
        IEnumerable<GestureRule> rules,
        IReadOnlyList<KnockSurfaceProfile> surfaces,
        string? foregroundProcessName,
        string? windowTitle,
        bool touchpadContactCorroborated = false)
    {
        if (_pending.Count == 0)
        {
            return null;
        }

        var snapshot = _pending.ToArray();
        _pending.Clear();

        int count = snapshot.Length;
        var ratios = ComputeRhythmRatios(snapshot);

        // Classify each knock individually for mixed-surface combos and outlier-resistant voting
        var perKnock = ClassifyPerKnock(snapshot, surfaces, touchpadContactCorroborated);

        // Sequence-level surface via confidence-weighted voting, falling back to averaged features
        var (detectedSurfaceId, detectedSurfaceName, sequenceConfidence) = ResolveSequenceSurface(
            snapshot, perKnock, surfaces, touchpadContactCorroborated);

        GestureRule? bestRule = null;
        int bestPriority = -1;
        string bestSurfaceName = detectedSurfaceName;
        double bestConfidence = sequenceConfidence;

        foreach (var rule in rules)
        {
            if (!rule.IsEnabled ||
                rule.TriggerType != TriggerType.KnockPattern ||
                rule.KnockPattern is null ||
                rule.KnockPattern.KnockCount != count)
            {
                continue;
            }

            var pattern = rule.KnockPattern;
            bool isMixedSurface = pattern.SurfaceProfileSequence.Count > 0;
            int surfacePriority = 0;
            string matchSurfaceName = detectedSurfaceName;
            double matchConfidence = sequenceConfidence;

            if (isMixedSurface)
            {
                if (!MatchesSurfaceSequence(perKnock, pattern.SurfaceProfileSequence))
                {
                    continue;
                }

                surfacePriority = 3;
                matchSurfaceName = pattern.SurfaceNameSequence.Count == count
                    ? string.Join(" → ", pattern.SurfaceNameSequence)
                    : string.Join(" → ", perKnock.Select(k => k.SurfaceName));
                matchConfidence = perKnock.Average(k => k.Confidence);
            }
            else if (!string.IsNullOrEmpty(pattern.SurfaceProfileId))
            {
                if (!string.Equals(pattern.SurfaceProfileId, detectedSurfaceId, StringComparison.Ordinal))
                {
                    continue;
                }
                surfacePriority = 2;
            }

            if (pattern.RhythmRatios.Count > 0 &&
                !MatchesRhythm(ratios, pattern.RhythmRatios))
            {
                continue;
            }

            if (!RuleMatcher.MatchesScopeAndPriority(rule, foregroundProcessName, windowTitle, out int scopePriority))
            {
                continue;
            }

            int priority = scopePriority
                         + surfacePriority
                         + (pattern.RhythmRatios.Count > 0 ? 1 : 0);

            if (priority > bestPriority)
            {
                bestPriority = priority;
                bestRule = rule;
                bestSurfaceName = matchSurfaceName;
                bestConfidence = matchConfidence;
            }
        }

        return bestRule is not null
            ? new KnockSequenceMatch(bestRule, count, bestSurfaceName, bestConfidence)
            : null;
    }

    public static List<double> ComputeRhythmRatios(IReadOnlyList<KnockOnsetEvent> knocks)
    {
        if (knocks.Count < 3)
        {
            return [];
        }

        var intervals = new double[knocks.Count - 1];
        double minInterval = double.MaxValue;
        for (int i = 1; i < knocks.Count; i++)
        {
            double dt = Math.Max(40.0, knocks[i].TimestampMs - knocks[i - 1].TimestampMs);
            intervals[i - 1] = dt;
            if (dt < minInterval) minInterval = dt;
        }

        return intervals.Select(dt => Math.Round(dt / minInterval, 2)).ToList();
    }

    public static bool MatchesRhythm(IReadOnlyList<double> observed, IReadOnlyList<double> expected, double tolerance = 0.38)
    {
        if (observed.Count != expected.Count) return false;
        for (int i = 0; i < observed.Count; i++)
        {
            double diff = Math.Abs(observed[i] - expected[i]);
            if (diff > Math.Max(0.35, expected[i] * tolerance))
            {
                return false;
            }
        }
        return true;
    }

    public static string FormatPattern(KnockPatternDefinition? pattern)
    {
        if (pattern is null) return "Unassigned Knock";
        string countLabel = pattern.KnockCount switch
        {
            1 => "Single Knock",
            2 => "Double Knock",
            3 => "Triple Knock",
            _ => $"{pattern.KnockCount}× Knock"
        };

        string surface;
        if (pattern.SurfaceProfileSequence.Count > 0 && pattern.SurfaceNameSequence.Count == pattern.SurfaceProfileSequence.Count)
        {
            surface = string.Join(" → ", pattern.SurfaceNameSequence);
        }
        else
        {
            surface = string.IsNullOrWhiteSpace(pattern.SurfaceName) ? "Any Surface" : pattern.SurfaceName;
        }

        return $"{countLabel} • {surface}";
    }

    private readonly record struct KnockSurfaceHit(string? SurfaceId, string SurfaceName, double Confidence);

    private static KnockSurfaceHit[] ClassifyPerKnock(
        KnockOnsetEvent[] knocks,
        IReadOnlyList<KnockSurfaceProfile> surfaces,
        bool touchpadContactCorroborated)
    {
        var results = new KnockSurfaceHit[knocks.Length];
        for (int i = 0; i < knocks.Length; i++)
        {
            var res = KnockSurfaceClassifier.Classify(knocks[i].Features, surfaces);
            string? id = res.Surface?.Id;
            string name = res.Surface?.Name ?? "Any Surface";
            double conf = res.Surface is not null ? res.Confidence : 1.0;

            if (touchpadContactCorroborated && res.Surface is not null &&
                res.Surface.Name.Contains("Touchpad", StringComparison.OrdinalIgnoreCase))
            {
                conf = Math.Min(1.0, conf + 0.15);
            }

            results[i] = new KnockSurfaceHit(id, name, conf);
        }
        return results;
    }

    private static (string? SurfaceId, string SurfaceName, double Confidence) ResolveSequenceSurface(
        KnockOnsetEvent[] knocks,
        KnockSurfaceHit[] perKnock,
        IReadOnlyList<KnockSurfaceProfile> surfaces,
        bool touchpadContactCorroborated)
    {
        // Confidence-weighted vote across individual knocks so 1 outlier doesn't skew the whole sequence
        var votes = new Dictionary<string, (string Name, int Count, double WeightSum)>(StringComparer.Ordinal);
        foreach (var hit in perKnock)
        {
            if (string.IsNullOrEmpty(hit.SurfaceId)) continue;
            if (votes.TryGetValue(hit.SurfaceId, out var cur))
            {
                votes[hit.SurfaceId] = (cur.Name, cur.Count + 1, cur.WeightSum + hit.Confidence);
            }
            else
            {
                votes[hit.SurfaceId] = (hit.SurfaceName, 1, hit.Confidence);
            }
        }

        if (votes.Count > 0)
        {
            var ranked = votes
                .OrderByDescending(kv => kv.Value.Count)
                .ThenByDescending(kv => kv.Value.WeightSum)
                .ToList();

            var top = ranked[0];
            bool isTie = ranked.Count > 1 &&
                         ranked[1].Value.Count == top.Value.Count &&
                         Math.Abs(ranked[1].Value.WeightSum - top.Value.WeightSum) < 1e-6;

            if (!isTie)
            {
                return (top.Key, top.Value.Name, Math.Clamp(top.Value.WeightSum / top.Value.Count, 0.0, 1.0));
            }
        }

        // Fall back to averaged feature vector when no confident individual hits or on an exact tie
        float[] avgFeatures = AverageFeatures(knocks);
        var surfaceRes = KnockSurfaceClassifier.Classify(avgFeatures, surfaces);
        string? detectedSurfaceId = surfaceRes.Surface?.Id;
        string detectedSurfaceName = surfaceRes.Surface?.Name ?? "Any Surface";
        double confidence = surfaceRes.Surface is not null ? surfaceRes.Confidence : 1.0;

        if (touchpadContactCorroborated && surfaceRes.Surface is not null &&
            surfaceRes.Surface.Name.Contains("Touchpad", StringComparison.OrdinalIgnoreCase))
        {
            confidence = Math.Min(1.0, confidence + 0.15);
        }

        return (detectedSurfaceId, detectedSurfaceName, confidence);
    }

    private static bool MatchesSurfaceSequence(KnockSurfaceHit[] perKnock, IReadOnlyList<string?> expectedSequence)
    {
        if (expectedSequence.Count != perKnock.Length)
        {
            return false;
        }

        for (int i = 0; i < perKnock.Length; i++)
        {
            string? expectedId = expectedSequence[i];
            if (string.IsNullOrEmpty(expectedId))
            {
                continue; // Wildcard ("Any Surface") for this beat
            }

            if (!string.Equals(expectedId, perKnock[i].SurfaceId, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static float[] AverageFeatures(KnockOnsetEvent[] knocks)
    {
        int dims = knocks[0].Features.Length;
        var avg = new float[dims];
        foreach (var k in knocks)
        {
            for (int d = 0; d < dims && d < k.Features.Length; d++)
            {
                avg[d] += k.Features[d];
            }
        }
        for (int d = 0; d < dims; d++) avg[d] /= knocks.Length;
        return avg;
    }
}

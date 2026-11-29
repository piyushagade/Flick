using Flick.Core.Models;
using Flick.Core.Touchpad;

namespace Flick.Core.Rules;

public readonly record struct SequenceAdvanceResult(
    GestureRule? CompletedRule,
    GestureRule? PendingRule,
    int CurrentStep,
    int TotalSteps);

/// <summary>
/// Tracks multi-gesture sequence triggers (including multiple branching rules sharing the same primary gesture).
/// </summary>
public sealed class GestureSequenceTracker
{
    private readonly List<GestureRule> _activeRules = [];
    private int _nextFollowUpIndex;
    private int _currentStepRepetitions;
    private DateTimeOffset _lastStepTime = DateTimeOffset.MinValue;

    public TimeSpan StepTimeout { get; set; } = TimeSpan.FromMilliseconds(2500);

    public bool HasActiveSequence => _activeRules.Count > 0;

    public int ActiveRuleCount => _activeRules.Count;

    public GestureSequenceStep? NextExpectedStep =>
        _activeRules.Count > 0 &&
        _activeRules[0].FollowUpGestures is { } steps &&
        _nextFollowUpIndex < steps.Count
            ? steps[_nextFollowUpIndex]
            : null;

    public bool ExpectsTouchpadStep =>
        _activeRules.Any(r =>
            r.FollowUpGestures is { } steps &&
            _nextFollowUpIndex < steps.Count &&
            steps[_nextFollowUpIndex].InputSource is GestureInputSource.Touchpad or GestureInputSource.Any);

    /// <summary>
    /// Attempts to advance any active sequence branch with the newly recognized gesture candidates.
    /// Returns <see cref="SequenceAdvanceResult"/> if at least one active branch matched (advancing or completing).
    /// </summary>
    public SequenceAdvanceResult? TryAdvance(
        IEnumerable<string> candidateGestureIds,
        GestureInputSource inputSource,
        int fingerCount,
        DateTimeOffset? timestamp = null,
        double fingerSpread = 0)
    {
        if (_activeRules.Count == 0)
        {
            return null;
        }

        var now = timestamp ?? DateTimeOffset.UtcNow;
        if ((now - _lastStepTime) > StepTimeout)
        {
            Reset();
            return null;
        }

        var candidateList = candidateGestureIds as IReadOnlyList<string> ?? [.. candidateGestureIds];
        var matched = new List<GestureRule>(_activeRules.Count);
        foreach (var rule in _activeRules)
        {
            if (rule.FollowUpGestures is { } steps &&
                _nextFollowUpIndex < steps.Count &&
                MatchesStep(steps[_nextFollowUpIndex], candidateList, inputSource, fingerCount, fingerSpread))
            {
                matched.Add(rule);
            }
        }

        if (matched.Count == 0)
        {
            return null;
        }

        _currentStepRepetitions++;
        _lastStepTime = now;

        var advancing = new List<GestureRule>(matched.Count);
        var repeating = new List<GestureRule>(matched.Count);
        foreach (var rule in matched)
        {
            int requiredReps = Math.Max(1, rule.FollowUpGestures![_nextFollowUpIndex].RequiredRepetitions);
            if (_currentStepRepetitions >= requiredReps)
            {
                advancing.Add(rule);
            }
            else
            {
                repeating.Add(rule);
            }
        }

        if (advancing.Count > 0)
        {
            _nextFollowUpIndex++;
            _currentStepRepetitions = 0;

            foreach (var rule in advancing)
            {
                int ruleTotalSteps = 1 + rule.FollowUpGestures!.Count;
                if (_nextFollowUpIndex >= rule.FollowUpGestures.Count)
                {
                    Reset();
                    return new SequenceAdvanceResult(rule, null, ruleTotalSteps, ruleTotalSteps);
                }
            }

            _activeRules.Clear();
            _activeRules.AddRange(advancing);
            int pendingTotal = 1 + _activeRules[0].FollowUpGestures!.Count;
            return new SequenceAdvanceResult(null, _activeRules[0], 1 + _nextFollowUpIndex, pendingTotal);
        }

        _activeRules.Clear();
        _activeRules.AddRange(repeating);
        int repeatTotal = 1 + _activeRules[0].FollowUpGestures!.Count;
        return new SequenceAdvanceResult(null, _activeRules[0], 1 + _nextFollowUpIndex, repeatTotal);
    }

    public SequenceAdvanceResult BeginSequence(GestureRule rule, DateTimeOffset? timestamp = null)
    {
        return BeginSequence([rule], timestamp);
    }

    public SequenceAdvanceResult BeginSequence(IReadOnlyList<GestureRule> rules, DateTimeOffset? timestamp = null)
    {
        _activeRules.Clear();
        foreach (var rule in rules)
        {
            if (rule.FollowUpGestures is { Count: > 0 })
            {
                _activeRules.Add(rule);
            }
        }

        _nextFollowUpIndex = 0;
        _currentStepRepetitions = 0;
        _lastStepTime = timestamp ?? DateTimeOffset.UtcNow;

        var primary = _activeRules.Count > 0 ? _activeRules[0] : rules[0];
        int total = 1 + (primary.FollowUpGestures?.Count ?? 0);
        return new SequenceAdvanceResult(null, primary, 1, total);
    }

    public void Reset()
    {
        _activeRules.Clear();
        _nextFollowUpIndex = 0;
        _currentStepRepetitions = 0;
        _lastStepTime = DateTimeOffset.MinValue;
    }

    private static bool MatchesStep(
        GestureSequenceStep expected,
        IEnumerable<string> candidateGestureIds,
        GestureInputSource inputSource,
        int fingerCount,
        double fingerSpread)
    {
        if (expected.InputSource != GestureInputSource.Any && expected.InputSource != inputSource)
        {
            return false;
        }

        if (expected.InputSource == GestureInputSource.Touchpad &&
            expected.FingerCount > 0 &&
            expected.FingerCount != fingerCount)
        {
            return false;
        }

        if (inputSource == GestureInputSource.Touchpad &&
            expected.FingerSpacing != FingerSpacingMode.Any &&
            !TouchpadGestureTracker.MatchesFingerSpacing(fingerSpread, expected.FingerSpacing))
        {
            return false;
        }

        foreach (string id in candidateGestureIds)
        {
            if (string.Equals(id, expected.GestureId, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}

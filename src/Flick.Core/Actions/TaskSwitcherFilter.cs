namespace Flick.Core.Actions;

/// <summary>
/// Lightweight, UI-agnostic descriptor used for filtering and ranking open windows in the Task Switcher.
/// </summary>
public sealed record TaskSwitcherCandidate(
    nint Hwnd,
    string Title,
    string ProcessName,
    int MonitorIndex,
    bool IsCurrentMonitor,
    bool IsMinimized,
    bool IsAlwaysOnTop);

/// <summary>
/// Pure filtering, pinning, grouping, and ranking helpers for the Task Switcher.
/// </summary>
public static class TaskSwitcherFilter
{
    /// <summary>
    /// Filters and ranks <paramref name="windows"/> by <paramref name="query"/>,
    /// <paramref name="currentMonitorOnly"/>, optional <paramref name="pinnedProcesses"/>,
    /// and optional <paramref name="groupByApp"/>.
    /// </summary>
    public static IReadOnlyList<T> FilterAndRank<T>(
        IReadOnlyList<T> windows,
        string? query,
        bool currentMonitorOnly,
        Func<T, TaskSwitcherCandidate> selector,
        IReadOnlyCollection<string>? pinnedProcesses = null,
        bool groupByApp = false,
        IReadOnlyDictionary<string, string>? appAliases = null)
    {
        IEnumerable<T> pool = currentMonitorOnly
            ? windows.Where(w => selector(w).IsCurrentMonitor)
            : windows;

        var pinnedSet = pinnedProcesses is { Count: > 0 }
            ? new HashSet<string>(pinnedProcesses, StringComparer.OrdinalIgnoreCase)
            : null;

        string trimmed = query?.Trim() ?? string.Empty;
        string[] tokens = string.IsNullOrEmpty(trimmed)
            ? []
            : trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var scored = new List<(T Item, TaskSwitcherCandidate Candidate, bool IsPinned, int Score, int OriginalIndex)>();
        int idx = 0;
        foreach (var item in pool)
        {
            var candidate = selector(item);
            string[] aliases = ResolveAliases(candidate.ProcessName, appAliases);
            int score = tokens.Length == 0
                ? 1
                : ScoreCandidate(candidate, tokens, trimmed, aliases);

            if (score > 0)
            {
                bool isPinned = pinnedSet is not null && pinnedSet.Contains(candidate.ProcessName);
                scored.Add((item, candidate, isPinned, score, idx));
            }
            idx++;
        }

        // First sort: pinned first, then score (if searching), then original Z-order.
        scored.Sort(static (a, b) =>
        {
            int pinCmp = b.IsPinned.CompareTo(a.IsPinned);
            if (pinCmp != 0) return pinCmp;
            int scoreCmp = b.Score.CompareTo(a.Score);
            return scoreCmp != 0 ? scoreCmp : a.OriginalIndex.CompareTo(b.OriginalIndex);
        });

        if (groupByApp && scored.Count > 1)
        {
            return GroupPreservingOrder(scored);
        }

        var result = new List<T>(scored.Count);
        foreach (var entry in scored)
        {
            result.Add(entry.Item);
        }
        return result;
    }

    private static IReadOnlyList<T> GroupPreservingOrder<T>(
        List<(T Item, TaskSwitcherCandidate Candidate, bool IsPinned, int Score, int OriginalIndex)> scored)
    {
        var groupOrder = new List<string>();
        var groups = new Dictionary<string, List<T>>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in scored)
        {
            string key = entry.Candidate.ProcessName;
            if (!groups.TryGetValue(key, out var list))
            {
                list = [];
                groups[key] = list;
                groupOrder.Add(key);
            }
            list.Add(entry.Item);
        }

        var result = new List<T>(scored.Count);
        foreach (string key in groupOrder)
        {
            result.AddRange(groups[key]);
        }
        return result;
    }

    private static string[] ResolveAliases(string processName, IReadOnlyDictionary<string, string>? appAliases)
    {
        if (appAliases is null || string.IsNullOrEmpty(processName))
        {
            return [];
        }

        if (!appAliases.TryGetValue(processName, out string? raw) || string.IsNullOrWhiteSpace(raw))
        {
            // Support case-insensitive lookup even if caller passed a case-sensitive dictionary.
            raw = appAliases
                .FirstOrDefault(kv => string.Equals(kv.Key, processName, StringComparison.OrdinalIgnoreCase))
                .Value;
        }

        return string.IsNullOrWhiteSpace(raw)
            ? []
            : raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static int ScoreCandidate(TaskSwitcherCandidate candidate, string[] tokens, string fullQuery, string[] aliases)
    {
        string title = candidate.Title ?? string.Empty;
        string proc = candidate.ProcessName ?? string.Empty;

        foreach (string token in tokens)
        {
            bool inTitle = title.Contains(token, StringComparison.OrdinalIgnoreCase);
            bool inProc = proc.Contains(token, StringComparison.OrdinalIgnoreCase);
            bool inAlias = aliases.Any(a => a.Contains(token, StringComparison.OrdinalIgnoreCase));
            if (!inTitle && !inProc && !inAlias)
            {
                return 0;
            }
        }

        int score = 10;
        if (proc.Equals(fullQuery, StringComparison.OrdinalIgnoreCase))
        {
            score += 100;
        }
        else if (proc.StartsWith(fullQuery, StringComparison.OrdinalIgnoreCase))
        {
            score += 60;
        }

        foreach (string alias in aliases)
        {
            if (alias.Equals(fullQuery, StringComparison.OrdinalIgnoreCase))
            {
                score += 90;
                break;
            }
            if (alias.StartsWith(fullQuery, StringComparison.OrdinalIgnoreCase))
            {
                score += 55;
                break;
            }
        }

        if (title.StartsWith(fullQuery, StringComparison.OrdinalIgnoreCase))
        {
            score += 50;
        }
        else if (title.Contains(fullQuery, StringComparison.OrdinalIgnoreCase))
        {
            score += 25;
        }

        if (candidate.IsCurrentMonitor)
        {
            score += 5;
        }

        if (!candidate.IsMinimized)
        {
            score += 2;
        }

        return score;
    }
}

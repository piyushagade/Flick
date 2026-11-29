using System.Text.Json;
using System.Text.Json.Serialization;

namespace Flick.Core.History;

public enum ClosedEntryKind
{
    App = 0,
    Folder = 1
}

public sealed record ClosedHistoryEntry(
    string Id,
    ClosedEntryKind Kind,
    string TargetPath,
    string DisplayName,
    string WindowTitle,
    string? Arguments,
    DateTimeOffset ClosedAtUtc);

/// <summary>
/// Thread-safe, bounded LIFO history of recently closed applications and Explorer folders,
/// with optional JSON persistence across restarts.
/// </summary>
public sealed class ClosedHistoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _gate = new();
    private readonly List<ClosedHistoryEntry> _entries = [];
    private readonly string? _storagePath;

    public int MaxItems { get; }

    public event Action? HistoryChanged;

    public ClosedHistoryStore(int maxItems = 30, string? storagePath = null)
    {
        MaxItems = Math.Max(1, maxItems);
        _storagePath = storagePath;
        if (!string.IsNullOrWhiteSpace(_storagePath))
        {
            LoadFromDisk();
        }
    }

    public static string DefaultStoragePath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Flick",
            "closed_history.json");

    public void PushApp(string exePath, string? displayName = null, string? windowTitle = null, string? arguments = null)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return;

        string normalized = exePath.Trim();
        string name = string.IsNullOrWhiteSpace(displayName)
            ? Path.GetFileNameWithoutExtension(normalized)
            : displayName.Trim();
        if (string.IsNullOrEmpty(name)) name = normalized;

        string title = windowTitle?.Trim() ?? string.Empty;
        string? args = string.IsNullOrWhiteSpace(arguments) ? null : arguments.Trim();

        PushEntry(new ClosedHistoryEntry(
            Id: $"app_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}_{Guid.NewGuid():N}",
            Kind: ClosedEntryKind.App,
            TargetPath: normalized,
            DisplayName: name,
            WindowTitle: title,
            Arguments: args,
            ClosedAtUtc: DateTimeOffset.UtcNow));
    }

    public void PushFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return;

        string normalized = NormalizeFolderPath(folderPath);
        string name = Path.GetFileName(normalized.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrEmpty(name)) name = normalized;

        PushEntry(new ClosedHistoryEntry(
            Id: $"folder_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}_{Guid.NewGuid():N}",
            Kind: ClosedEntryKind.Folder,
            TargetPath: normalized,
            DisplayName: name,
            WindowTitle: normalized,
            Arguments: null,
            ClosedAtUtc: DateTimeOffset.UtcNow));
    }

    public ClosedHistoryEntry? PopLatest(ClosedEntryKind? filter = null)
    {
        ClosedHistoryEntry? popped = null;
        lock (_gate)
        {
            int idx = filter is null
                ? (_entries.Count > 0 ? 0 : -1)
                : _entries.FindIndex(e => e.Kind == filter.Value);

            if (idx >= 0)
            {
                popped = _entries[idx];
                _entries.RemoveAt(idx);
                SaveToDiskLocked();
            }
        }

        if (popped is not null)
        {
            HistoryChanged?.Invoke();
        }
        return popped;
    }

    public IReadOnlyList<ClosedHistoryEntry> PopBatch(int count, ClosedEntryKind? filter = null)
    {
        if (count <= 0) return [];

        var result = new List<ClosedHistoryEntry>();
        lock (_gate)
        {
            for (int i = 0; i < count; i++)
            {
                int idx = filter is null
                    ? (_entries.Count > 0 ? 0 : -1)
                    : _entries.FindIndex(e => e.Kind == filter.Value);

                if (idx < 0) break;
                result.Add(_entries[idx]);
                _entries.RemoveAt(idx);
            }

            if (result.Count > 0)
            {
                SaveToDiskLocked();
            }
        }

        if (result.Count > 0)
        {
            HistoryChanged?.Invoke();
        }
        return result;
    }

    public ClosedHistoryEntry? RemoveById(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;

        ClosedHistoryEntry? removed = null;
        lock (_gate)
        {
            int idx = _entries.FindIndex(e => string.Equals(e.Id, id, StringComparison.Ordinal));
            if (idx >= 0)
            {
                removed = _entries[idx];
                _entries.RemoveAt(idx);
                SaveToDiskLocked();
            }
        }

        if (removed is not null)
        {
            HistoryChanged?.Invoke();
        }
        return removed;
    }

    public IReadOnlyList<ClosedHistoryEntry> GetRecent(ClosedEntryKind? filter = null)
    {
        lock (_gate)
        {
            if (filter is null)
            {
                return [.. _entries];
            }

            return _entries.Where(e => e.Kind == filter.Value).ToList();
        }
    }

    public void Clear()
    {
        bool changed;
        lock (_gate)
        {
            changed = _entries.Count > 0;
            _entries.Clear();
            if (changed)
            {
                SaveToDiskLocked();
            }
        }

        if (changed)
        {
            HistoryChanged?.Invoke();
        }
    }

    public int RemoveWhere(Func<ClosedHistoryEntry, bool> predicate)
    {
        int removed;
        lock (_gate)
        {
            removed = _entries.RemoveAll(e => predicate(e));
            if (removed > 0)
            {
                SaveToDiskLocked();
            }
        }

        if (removed > 0)
        {
            HistoryChanged?.Invoke();
        }
        return removed;
    }

    /// <summary>
    /// Returns true if an app or folder matches any entry in the user's closed-history blacklist.
    /// Matches against executable name (with or without .exe), display name, window title, or folder path.
    /// </summary>
    public static bool IsBlacklisted(
        string targetPath,
        string? displayName,
        string? windowTitle,
        IReadOnlyList<string>? blacklist)
    {
        if (blacklist is null || blacklist.Count == 0) return false;

        string fileName = Path.GetFileName(targetPath);
        string fileStem = Path.GetFileNameWithoutExtension(targetPath);

        foreach (string raw in blacklist)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            string pattern = raw.Trim();

            if (string.Equals(fileName, pattern, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(fileStem, pattern, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(targetPath, pattern, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(displayName) &&
                 string.Equals(displayName.Trim(), pattern, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(windowTitle) &&
                 windowTitle.Contains(pattern, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Decodes a Windows Shell <c>LocationURL</c> (e.g. <c>file:///C:/Program%20Files</c> or UNC <c>file://server/share</c>)
    /// into a local or UNC filesystem path. Returns null for non-file URLs.
    /// </summary>
    public static string? DecodeExplorerFileUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;

        string trimmed = url.Trim();
        if (!trimmed.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && uri.IsFile)
        {
            string local = uri.LocalPath;
            return string.IsNullOrWhiteSpace(local) ? null : NormalizeFolderPath(local);
        }

        return null;
    }

    /// <summary>
    /// Extracts just the arguments portion from a full Windows process command line,
    /// stripping the leading executable path (quoted or unquoted).
    /// </summary>
    public static string? ExtractArgumentsFromCommandLine(string? fullCommandLine, string exePath)
    {
        if (string.IsNullOrWhiteSpace(fullCommandLine)) return null;

        string cmd = fullCommandLine.Trim();
        if (cmd.StartsWith('"'))
        {
            int closeQuote = cmd.IndexOf('"', 1);
            if (closeQuote > 0)
            {
                string rest = cmd[(closeQuote + 1)..].Trim();
                return string.IsNullOrEmpty(rest) ? null : rest;
            }
        }

        if (!string.IsNullOrWhiteSpace(exePath) &&
            cmd.StartsWith(exePath, StringComparison.OrdinalIgnoreCase))
        {
            string rest = cmd[exePath.Length..].Trim();
            return string.IsNullOrEmpty(rest) ? null : rest;
        }

        // Fallback: split on first whitespace if unquoted
        int firstSpace = cmd.IndexOf(' ');
        if (firstSpace > 0)
        {
            string rest = cmd[(firstSpace + 1)..].Trim();
            return string.IsNullOrEmpty(rest) ? null : rest;
        }

        return null;
    }

    private void PushEntry(ClosedHistoryEntry entry)
    {
        lock (_gate)
        {
            if (_entries.Count > 0 && IsSameTarget(_entries[0], entry))
            {
                // Update metadata (e.g. newer timestamp/title) and keep at top
                _entries[0] = entry;
                SaveToDiskLocked();
                goto Notify;
            }

            _entries.RemoveAll(existing => IsSameTarget(existing, entry));
            _entries.Insert(0, entry);

            if (_entries.Count > MaxItems)
            {
                _entries.RemoveRange(MaxItems, _entries.Count - MaxItems);
            }

            SaveToDiskLocked();
        }

    Notify:
        HistoryChanged?.Invoke();
    }

    private static bool IsSameTarget(ClosedHistoryEntry a, ClosedHistoryEntry b)
    {
        if (a.Kind != b.Kind) return false;
        return string.Equals(a.TargetPath, b.TargetPath, StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeFolderPath(string path)
    {
        string normalized = path.Trim().Replace('/', '\\');
        // Keep drive root like "C:\" intact, trim trailing slash for subdirectories
        if (normalized.Length > 3 && normalized.EndsWith('\\'))
        {
            normalized = normalized.TrimEnd('\\');
        }
        return normalized;
    }

    private void LoadFromDisk()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(_storagePath) || !File.Exists(_storagePath)) return;
            string json = File.ReadAllText(_storagePath);
            var items = JsonSerializer.Deserialize<List<ClosedHistoryEntry>>(json, JsonOptions);
            if (items is null) return;

            lock (_gate)
            {
                _entries.Clear();
                foreach (var item in items.Take(MaxItems))
                {
                    if (!string.IsNullOrWhiteSpace(item.TargetPath))
                    {
                        _entries.Add(item);
                    }
                }
            }
        }
        catch
        {
            // Ignore corrupt history file; start fresh.
        }
    }

    private void SaveToDiskLocked()
    {
        if (string.IsNullOrWhiteSpace(_storagePath)) return;

        try
        {
            string? dir = Path.GetDirectoryName(_storagePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string json = JsonSerializer.Serialize(_entries, JsonOptions);
            File.WriteAllText(_storagePath, json);
        }
        catch
        {
            // Non-fatal persistence failure.
        }
    }
}

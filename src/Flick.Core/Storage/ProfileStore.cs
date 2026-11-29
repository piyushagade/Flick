using System.Text.Json;
using System.Text.Json.Serialization;
using Flick.Core.Models;

namespace Flick.Core.Storage;

/// <summary>
/// Persists and loads <see cref="FlickProfile"/> as JSON in LocalAppData.
/// </summary>
public sealed class ProfileStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string ProfilePath { get; }

    public ProfileStore(string? profilePath = null)
    {
        if (!string.IsNullOrWhiteSpace(profilePath))
        {
            ProfilePath = profilePath;
        }
        else
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            ProfilePath = Path.Combine(appData, "Flick", "profile.json");
        }
    }

    public FlickProfile Load()
    {
        try
        {
            if (File.Exists(ProfilePath))
            {
                string json = File.ReadAllText(ProfilePath);
                var loaded = JsonSerializer.Deserialize<FlickProfile>(json, JsonOptions);
                if (loaded is not null)
                {
                    loaded.Scopes ??= [];
                    loaded.Gestures ??= [];
                    loaded.Rules ??= [];
                    loaded.TextExpansions ??= [];
                    loaded.Settings ??= new AppSettings();
                    loaded.Settings.HotCornerActions ??= [];
                    loaded.Settings.ScopeTrailColors ??= [];
                    loaded.Settings.ClosedHistoryBlacklist ??= ["bins", "bins.exe"];

                    // Ensure newly added built-in gestures (e.g. builtin-tap, pinch) exist and have up-to-date multi-stroke previews in older profiles.
                    var existingById = new Dictionary<string, GestureDefinition>(StringComparer.Ordinal);
                    foreach (var g in loaded.Gestures)
                    {
                        existingById.TryAdd(g.Id, g);
                    }

                    foreach (var builtIn in DefaultProfileFactory.CreateDefaultGestures())
                    {
                        if (!existingById.TryGetValue(builtIn.Id, out var existing))
                        {
                            loaded.Gestures.Add(builtIn);
                        }
                        else if (existing.IsBuiltIn &&
                                 builtIn.FingerStrokes is { Count: > 1 } &&
                                 (existing.FingerStrokes is null || existing.FingerStrokes.Count <= 1))
                        {
                            existing.FingerStrokes = builtIn.FingerStrokes;
                        }
                    }

                    MigrateLegacyPadScaledTouchpadGestures(loaded.Gestures);

                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to default profile if corrupted.
        }

        var defaults = DefaultProfileFactory.CreateDefault();
        Save(defaults);
        return defaults;
    }

    public void Save(FlickProfile profile)
    {
        string? dir = Path.GetDirectoryName(ProfilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string tempPath = ProfilePath + ".tmp";
        string json = JsonSerializer.Serialize(profile, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, ProfilePath, overwrite: true);
    }

    /// <summary>
    /// Converts legacy custom multi-finger touchpad gestures that were saved in stretched
    /// editor-pad pixel coordinates (20 + x * 340, 20 + y * 105) back into normalized [0..1]
    /// coordinates so aspect-preserving recognition matches runtime touchpad strokes.
    /// </summary>
    private static void MigrateLegacyPadScaledTouchpadGestures(List<GestureDefinition> gestures)
    {
        const double padMargin = 20.0;
        const double padUsableWidth = 340.0;  // 380 - 40
        const double padUsableHeight = 105.0; // 145 - 40

        foreach (var g in gestures)
        {
            if (g.IsBuiltIn || g.FingerStrokes is not { Count: > 1 })
            {
                continue;
            }

            bool hasPadScaledFingerStrokes = g.FingerStrokes.Any(stroke =>
                stroke.Any(p => p.X > 1.5 || p.Y > 1.5));

            if (!hasPadScaledFingerStrokes)
            {
                continue;
            }

            g.FingerStrokes = g.FingerStrokes
                .Select(stroke => stroke
                    .Select(p => new GesturePoint(
                        Math.Clamp((p.X - padMargin) / padUsableWidth, 0.0, 1.0),
                        Math.Clamp((p.Y - padMargin) / padUsableHeight, 0.0, 1.0)))
                    .ToList())
                .ToList();

            if (g.Points.Any(p => p.X > 1.5 || p.Y > 1.5))
            {
                g.Points = g.Points
                    .Select(p => new GesturePoint(
                        Math.Clamp((p.X - padMargin) / padUsableWidth, 0.0, 1.0),
                        Math.Clamp((p.Y - padMargin) / padUsableHeight, 0.0, 1.0)))
                    .ToList();
            }
        }
    }
}

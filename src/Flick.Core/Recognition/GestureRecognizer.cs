using Flick.Core.Models;

namespace Flick.Core.Recognition;

public readonly record struct RecognitionResult(GestureDefinition? Gesture, double Score);

public readonly record struct GestureMatchOptions(
    bool IgnoreStartPoint = false,
    bool IgnoreAspectRatio = false,
    bool MatchFingerFormation = false);

/// <summary>
/// Orientation-preserving unistroke gesture recognizer using equidistant resampling,
/// aspect-preserving bounding-box normalization, and point-cloud Euclidean matching.
/// </summary>
public sealed class GestureRecognizer
{
    public const int SampleCount = 64;

    /// <summary>
    /// Recognizes a raw input stroke against the provided gesture library.
    /// </summary>
    public RecognitionResult Recognize(
        IReadOnlyList<GesturePoint> rawPoints,
        IEnumerable<GestureDefinition> templates,
        double threshold = 0.65)
    {
        var ranked = RecognizeRanked(rawPoints, templates, threshold);
        return ranked.Count > 0 ? ranked[0] : new RecognitionResult(null, 0);
    }

    /// <summary>
    /// Returns all templates scoring at or above <paramref name="threshold"/>, ordered by highest score first.
    /// Supports per-finger shape matching when both <paramref name="fingerPaths"/> and template <c>FingerStrokes</c>
    /// have matching finger counts.
    /// </summary>
    public List<RecognitionResult> RecognizeRanked(
        IReadOnlyList<GesturePoint> rawPoints,
        IEnumerable<GestureDefinition> templates,
        double threshold = 0.65,
        IReadOnlyList<IReadOnlyList<GesturePoint>>? fingerPaths = null,
        Func<string, GestureMatchOptions>? optionsResolver = null)
    {
        var matches = new List<RecognitionResult>();
        if (rawPoints.Count < 2)
        {
            return matches;
        }

        var candidateAspect = Normalize(rawPoints, ignoreAspectRatio: false);
        if (candidateAspect.Length == 0)
        {
            return matches;
        }

        GesturePoint[]? candidateStretch = null;

        foreach (var template in templates)
        {
            var opts = optionsResolver?.Invoke(template.Id) ?? default;
            double score = 0;

            bool usedMultiFinger = false;
            if (fingerPaths is { Count: > 1 } &&
                template.FingerStrokes is { Count: > 1 } &&
                fingerPaths.Count == template.FingerStrokes.Count)
            {
                usedMultiFinger = true;
                score = ScoreMultiFinger(fingerPaths, template.FingerStrokes, opts);
            }

            if (!usedMultiFinger && score <= 0 && template.Points.Count >= 2)
            {
                var cand = opts.IgnoreAspectRatio
                    ? (candidateStretch ??= Normalize(rawPoints, ignoreAspectRatio: true))
                    : candidateAspect;
                var normalizedTemplate = Normalize(template.Points, opts.IgnoreAspectRatio);
                if (cand.Length > 0 && normalizedTemplate.Length > 0)
                {
                    score = ScoreStrokePair(cand, normalizedTemplate, opts.IgnoreStartPoint);
                }
            }

            if (score >= threshold)
            {
                matches.Add(new RecognitionResult(template, score));
            }
        }

        matches.Sort((a, b) => b.Score.CompareTo(a.Score));
        return matches;
    }

    private static double ScoreMultiFinger(
        IReadOnlyList<IReadOnlyList<GesturePoint>> candidateFingers,
        IReadOnlyList<List<GesturePoint>> templateFingers,
        GestureMatchOptions opts)
    {
        var sortedCandidates = SortFingersByStart(candidateFingers);
        var sortedTemplates = SortFingersByStart(templateFingers);

        if (opts.MatchFingerFormation)
        {
            var candGroup = NormalizeGroup(sortedCandidates, opts.IgnoreAspectRatio);
            var tmplGroup = NormalizeGroup(sortedTemplates, opts.IgnoreAspectRatio);
            if (candGroup.Count != sortedCandidates.Count || tmplGroup.Count != sortedTemplates.Count)
            {
                return 0;
            }

            double groupScore = 0;
            for (int i = 0; i < candGroup.Count; i++)
            {
                groupScore += ScoreStrokePair(candGroup[i], tmplGroup[i], opts.IgnoreStartPoint);
            }
            return groupScore / candGroup.Count;
        }

        double totalScore = 0;
        int valid = 0;
        for (int i = 0; i < sortedCandidates.Count; i++)
        {
            bool cStat = IsStationaryFinger(sortedCandidates[i]);
            bool tStat = IsStationaryFinger(sortedTemplates[i]);
            if (cStat && tStat)
            {
                totalScore += 1.0;
                valid++;
                continue;
            }
            if (cStat != tStat)
            {
                return 0;
            }

            var cNorm = Normalize(sortedCandidates[i], opts.IgnoreAspectRatio);
            var tNorm = Normalize(sortedTemplates[i], opts.IgnoreAspectRatio);
            if (cNorm.Length == 0 || tNorm.Length == 0) continue;

            totalScore += ScoreStrokePair(cNorm, tNorm, opts.IgnoreStartPoint);
            valid++;
        }

        return valid == sortedCandidates.Count ? totalScore / valid : 0;
    }

    public static bool IsStationaryFinger(IReadOnlyList<GesturePoint> points) =>
        points.Count < 2 || ComputePathLength(points) < 0.025;

    private static List<IReadOnlyList<GesturePoint>> SortFingersByStart<T>(IReadOnlyList<T> fingers)
        where T : IReadOnlyList<GesturePoint>
    {
        var list = new List<IReadOnlyList<GesturePoint>>(fingers.Count);
        for (int i = 0; i < fingers.Count; i++)
        {
            list.Add(fingers[i]);
        }

        list.Sort((a, b) =>
        {
            if (a.Count == 0 && b.Count == 0) return 0;
            if (a.Count == 0) return 1;
            if (b.Count == 0) return -1;
            int cmp = a[0].X.CompareTo(b[0].X);
            return cmp != 0 ? cmp : a[0].Y.CompareTo(b[0].Y);
        });

        return list;
    }

    /// <summary>
    /// Computes the total Euclidean path length of a stroke.
    /// </summary>
    public static double ComputePathLength(IReadOnlyList<GesturePoint> points)
    {
        double length = 0;
        for (int i = 1; i < points.Count; i++)
        {
            length += Distance(points[i - 1], points[i]);
        }
        return length;
    }

    /// <summary>
    /// Resamples and normalizes a stroke to <see cref="SampleCount"/> points centered at origin.
    /// </summary>
    public static GesturePoint[] Normalize(IReadOnlyList<GesturePoint> points, bool ignoreAspectRatio = false)
    {
        var resampled = Resample(points, SampleCount);
        if (resampled.Length == 0)
        {
            return [];
        }

        double minX = double.MaxValue, maxX = double.MinValue;
        double minY = double.MaxValue, maxY = double.MinValue;
        double sumX = 0, sumY = 0;

        foreach (var p in resampled)
        {
            if (p.X < minX) minX = p.X;
            if (p.X > maxX) maxX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.Y > maxY) maxY = p.Y;
            sumX += p.X;
            sumY += p.Y;
        }

        double width = maxX - minX;
        double height = maxY - minY;
        double maxDim = Math.Max(width, height);
        if (maxDim < 1e-5)
        {
            return [];
        }

        double scaleX = ignoreAspectRatio ? Math.Max(width, maxDim * 0.15) : maxDim;
        double scaleY = ignoreAspectRatio ? Math.Max(height, maxDim * 0.15) : maxDim;

        double cx = sumX / resampled.Length;
        double cy = sumY / resampled.Length;

        var normalized = new GesturePoint[resampled.Length];
        for (int i = 0; i < resampled.Length; i++)
        {
            normalized[i] = new GesturePoint(
                (resampled[i].X - cx) / scaleX,
                (resampled[i].Y - cy) / scaleY);
        }

        return normalized;
    }

    private static List<GesturePoint[]> NormalizeGroup(
        IReadOnlyList<IReadOnlyList<GesturePoint>> strokes,
        bool ignoreAspectRatio)
    {
        var resampledList = new List<GesturePoint[]>(strokes.Count);
        double minX = double.MaxValue, maxX = double.MinValue;
        double minY = double.MaxValue, maxY = double.MinValue;
        double sumX = 0, sumY = 0;
        int totalPts = 0;

        foreach (var stroke in strokes)
        {
            var resampled = Resample(stroke, SampleCount);
            if (resampled.Length == 0) return [];
            resampledList.Add(resampled);

            foreach (var p in resampled)
            {
                if (p.X < minX) minX = p.X;
                if (p.X > maxX) maxX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.Y > maxY) maxY = p.Y;
                sumX += p.X;
                sumY += p.Y;
                totalPts++;
            }
        }

        double width = maxX - minX;
        double height = maxY - minY;
        double maxDim = Math.Max(width, height);
        if (totalPts == 0 || maxDim < 1e-5)
        {
            return [];
        }

        double scaleX = ignoreAspectRatio ? Math.Max(width, maxDim * 0.15) : maxDim;
        double scaleY = ignoreAspectRatio ? Math.Max(height, maxDim * 0.15) : maxDim;
        double cx = sumX / totalPts;
        double cy = sumY / totalPts;

        var normalized = new List<GesturePoint[]>(resampledList.Count);
        foreach (var resampled in resampledList)
        {
            var arr = new GesturePoint[resampled.Length];
            for (int i = 0; i < resampled.Length; i++)
            {
                arr[i] = new GesturePoint(
                    (resampled[i].X - cx) / scaleX,
                    (resampled[i].Y - cy) / scaleY);
            }
            normalized.Add(arr);
        }

        return normalized;
    }

    /// <summary>
    /// Resamples a polyline into <paramref name="n"/> equidistant points.
    /// </summary>
    public static GesturePoint[] Resample(IReadOnlyList<GesturePoint> points, int n)
    {
        if (points.Count < 2 || n < 2)
        {
            return [];
        }

        double totalLength = ComputePathLength(points);
        if (totalLength < 1e-5)
        {
            return [];
        }

        double step = totalLength / (n - 1);
        double accumulated = 0;

        var src = new List<GesturePoint>(points);
        var dst = new List<GesturePoint>(n) { src[0] };

        int i = 1;
        while (i < src.Count)
        {
            double d = Distance(src[i - 1], src[i]);
            if (accumulated + d >= step)
            {
                double t = (step - accumulated) / d;
                var q = new GesturePoint(
                    src[i - 1].X + t * (src[i].X - src[i - 1].X),
                    src[i - 1].Y + t * (src[i].Y - src[i - 1].Y));
                dst.Add(q);
                src.Insert(i, q);
                accumulated = 0;
                i++;
            }
            else
            {
                accumulated += d;
                i++;
            }
        }

        while (dst.Count < n)
        {
            dst.Add(src[^1]);
        }

        if (dst.Count > n)
        {
            dst.RemoveRange(n, dst.Count - n);
        }

        return [.. dst];
    }

    private static double ScoreStrokePair(GesturePoint[] a, GesturePoint[] b, bool ignoreStartPoint = false)
    {
        double posDistance = ignoreStartPoint
            ? BestCyclicAveragePointDistance(a, b)
            : AveragePointDistance(a, b);
        double posScore = 1.0 / (1.0 + posDistance * 2.2);

        double straightDiff = Math.Abs(ComputeStraightness(a) - ComputeStraightness(b));
        double turnDiff = Math.Abs(ComputeTotalTurningAngle(a) - ComputeTotalTurningAngle(b));

        double shapePenalty = 0.0;
        if (straightDiff > 0.08)
        {
            shapePenalty += (straightDiff - 0.08) * 1.4;
        }
        if (turnDiff > 0.85)
        {
            shapePenalty += (turnDiff - 0.85) * 0.22;
        }

        return posScore / (1.0 + shapePenalty);
    }

    private static double BestCyclicAveragePointDistance(GesturePoint[] a, GesturePoint[] b)
    {
        int len = Math.Min(a.Length, b.Length);
        if (len == 0) return double.MaxValue;

        double best = double.MaxValue;
        for (int offset = 0; offset < len; offset += 2)
        {
            double fwd = 0;
            double rev = 0;
            for (int i = 0; i < len; i++)
            {
                int idxFwd = (i + offset) % len;
                int idxRev = (len - 1 - i + offset) % len;
                fwd += Distance(a[i], b[idxFwd]);
                rev += Distance(a[i], b[idxRev]);
            }

            double avg = Math.Min(fwd, rev) / len;
            if (avg < best)
            {
                best = avg;
            }
        }
        return best;
    }

    private static double ComputeStraightness(GesturePoint[] pts)
    {
        if (pts.Length < 2) return 1.0;
        double pathLen = ComputePathLength(pts);
        if (pathLen < 1e-5) return 1.0;
        double chordLen = Distance(pts[0], pts[^1]);
        return Math.Clamp(chordLen / pathLen, 0.0, 1.0);
    }

    private static double ComputeTotalTurningAngle(GesturePoint[] pts)
    {
        const int stride = 4;
        if (pts.Length < stride * 2 + 1) return 0.0;

        double totalTurn = 0.0;
        double prevDx = 0, prevDy = 0;
        bool hasPrev = false;

        for (int i = stride; i < pts.Length; i += stride)
        {
            double dx = pts[i].X - pts[i - stride].X;
            double dy = pts[i].Y - pts[i - stride].Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-4) continue;

            dx /= len;
            dy /= len;

            if (hasPrev)
            {
                double dot = Math.Clamp(prevDx * dx + prevDy * dy, -1.0, 1.0);
                totalTurn += Math.Acos(dot);
            }

            prevDx = dx;
            prevDy = dy;
            hasPrev = true;
        }

        return totalTurn;
    }

    private static double AveragePointDistance(GesturePoint[] a, GesturePoint[] b)
    {
        int len = Math.Min(a.Length, b.Length);
        double sum = 0;
        for (int i = 0; i < len; i++)
        {
            sum += Distance(a[i], b[i]);
        }
        return sum / len;
    }

    private static double Distance(GesturePoint a, GesturePoint b)
    {
        double dx = a.X - b.X;
        double dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}

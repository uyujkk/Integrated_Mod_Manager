using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IntegratedModManager.Core.Eff;

/// <summary>What EFF wrote of the last half minute of the game in its log.</summary>
/// <param name="At">The time of day.</param>
/// <param name="P95Ms">95 of 100 frames took no longer than this.</param>
/// <param name="EffMs">EFF's own part of a frame.</param>
/// <param name="Parts">The parts of Mods in the scene.</param>
public sealed record EffFrameSample(TimeSpan At, double Fps, double P95Ms, double P99Ms, double MaxMs, double EffMs, bool ModsHidden, int Parts)
{
    /// <summary>EFF's part of the frame time, from 0 to 1.</summary>
    public double EffShare => Fps > 0 ? Math.Clamp(EffMs * Fps / 1000, 0, 1) : 0;

    /// <summary>Whether the game still writes: a sample comes every 30 seconds.</summary>
    public bool IsFresh(TimeSpan timeOfDay)
    {
        double age = (timeOfDay - At).TotalSeconds;
        return (age < -1 ? age + 86400 : age) < 75;
    }
}

/// <summary>What a Mod takes, as EFF estimates it.</summary>
public sealed record EffModCost(string Name, long VideoMemoryBytes, long Vertices, bool InScene);

/// <summary>A report the user exported in EFF's own panel. The words are EFF's, in Chinese and English.</summary>
public sealed record EffPerformanceReport(DateTime WrittenUtc, string HeadlineZh, string HeadlineEn, string DetailZh, string DetailEn,
    double? VideoMemoryMb, double? VideoMemoryBudgetMb, double MemoryMb, IReadOnlyList<EffModCost> Mods)
{
    public static EffPerformanceReport? Parse(string json, DateTime writtenUtc)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("metrics", out JsonElement metrics)) return null;
            document.RootElement.TryGetProperty("verdict", out JsonElement verdict);
            bool video = metrics.TryGetProperty("vramAvailable", out JsonElement available) && available.ValueKind == JsonValueKind.True;
            IEnumerable<JsonElement> mods = document.RootElement.TryGetProperty("mods", out JsonElement list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray() : [];
            return new(writtenUtc, Text(verdict, "headlineZh"), Text(verdict, "headlineEn"), Text(verdict, "detailZh"), Text(verdict, "detailEn"),
                video ? Number(metrics, "vramUsedMb") : null, video ? Number(metrics, "vramBudgetMb") : null, Number(metrics, "ramWorkingSetMb"),
                [.. mods.Select(mod => new EffModCost(Text(mod, "label") is { Length: > 0 } label ? label : Text(mod, "id"), (long)Number(mod, "estimatedVramBytes"),
                    (long)Number(mod, "totalMeshVertices"), mod.ValueKind == JsonValueKind.Object && mod.TryGetProperty("activeInScene", out JsonElement active) && active.ValueKind == JsonValueKind.True))
                    .Where(mod => mod.Name.Length > 0).OrderByDescending(mod => mod.VideoMemoryBytes)]);
        }
        catch (JsonException) { return null; }
    }

    private static string Text(JsonElement parent, string name)
        => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;

    private static double Number(JsonElement parent, string name)
        => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : 0;
}

/// <summary>
/// The figures of EFF's performance monitor that can be read from outside the game: what it writes in eff_log.txt every 30
/// seconds, and the newest report the user exported beside it. EFF offers no other way to them.
/// </summary>
public sealed partial record EffPerformance(IReadOnlyList<EffFrameSample> Samples, EffPerformanceReport? Report)
{
    private const int Tail = 512 * 1024, Most = 60;

    /// <param name="anchor">plugin\eff.ini; the log and the reports are beside it.</param>
    public static EffPerformance Read(string anchor)
    {
        string log = EffReload.LogBeside(anchor);
        return new(ParseLog(EffReload.ReadFrom(log, Math.Max(0, EffReload.LogLength(anchor) - Tail))), Newest(Path.GetDirectoryName(log)));
    }

    public static IReadOnlyList<EffFrameSample> ParseLog(string text)
    {
        var samples = new List<EffFrameSample>();
        foreach (Match line in SamplePattern().Matches(text))
        {
            var values = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (Match value in ValuePattern().Matches(line.Groups["values"].Value))
                if (double.TryParse(value.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) values.TryAdd(value.Groups[1].Value, number);
            double Get(string name) => values.GetValueOrDefault(name);
            if (Get("avgFps") <= 0 || !TimeSpan.TryParse(line.Groups["at"].Value, CultureInfo.InvariantCulture, out TimeSpan at)) continue;
            samples.Add(new(at, Get("avgFps"), Get("p95Ms"), Get("p99Ms"), Get("maxMs"), Get("effMs"), Get("modsHidden") > 0, (int)Get("bound")));
        }
        return samples.Count > Most ? samples[^Most..] : samples;
    }

    private static EffPerformanceReport? Newest(string? folder)
    {
        try
        {
            return folder is not null && Directory.Exists(folder)
                && new DirectoryInfo(folder).EnumerateFiles("eff_perf_report_*.json").MaxBy(file => file.LastWriteTimeUtc) is { Length: < 8 * 1024 * 1024 } file
                ? EffPerformanceReport.Parse(File.ReadAllText(file.FullName), file.LastWriteTimeUtc) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    [GeneratedRegex(@"^\[(?<at>\d\d:\d\d:\d\d(?:\.\d+)?)\].*?\[EFF-FRAME-PERF\]\s(?<values>.*)$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex SamplePattern();

    [GeneratedRegex(@"(\w+)=(-?\d+(?:\.\d+)?)", RegexOptions.CultureInvariant)]
    private static partial Regex ValuePattern();
}

using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using AutoJudge.Core.Models;

namespace AutoJudge.Core.IO;

/// <summary>
/// Đọc file Settings.cfg của Themis (XML nén zlib, có thể không nén):
/// &lt;ExamInformation InputFile UseStdIn OutputFile UseStdOut EvaluatorName Mark TimeLimit MemoryLimit&gt;
///   &lt;TestCase Name Mark TimeLimit MemoryLimit/&gt;   (-1 = dùng giá trị mặc định của bài)
/// </summary>
public static class ThemisSettingsReader
{
    public static void Apply(string settingsPath, Problem problem)
    {
        var root = Load(settingsPath).Root ?? throw new InvalidDataException("Settings.cfg rỗng");

        bool useStdIn = Bool(root, "UseStdIn");
        bool useStdOut = Bool(root, "UseStdOut");
        problem.IoMode = useStdIn && useStdOut ? IoMode.Stdio : IoMode.File;
        if (Str(root, "InputFile") is { Length: > 0 } inp) problem.InputFileName = inp;
        if (Str(root, "OutputFile") is { Length: > 0 } outp) problem.OutputFileName = outp;

        // TimeLimit tính bằng giây, MemoryLimit tính bằng MB.
        if (Num(root, "TimeLimit") is double tl && tl > 0) problem.TimeLimitMs = (int)Math.Round(tl * 1000);
        if (Num(root, "MemoryLimit") is double ml && ml > 0) problem.MemoryLimitMb = (int)ml;

        MapEvaluator(Str(root, "EvaluatorName") ?? "", problem);

        // Mark của bài = điểm mặc định mỗi test; TestCase Mark = -1 nghĩa là dùng mặc định.
        double defaultMark = Num(root, "Mark") ?? 1;
        var byName = root.Elements("TestCase")
            .Where(e => Str(e, "Name") is { Length: > 0 })
            .GroupBy(e => Str(e, "Name")!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        if (byName.Count == 0) return;
        problem.ScoringMode = ScoringMode.PerTest;
        foreach (var test in problem.Tests)
        {
            test.Score = defaultMark;
            if (!byName.TryGetValue(test.Name, out var e)) continue;
            if (Num(e, "Mark") is double m && m >= 0) test.Score = m;
            if (Num(e, "TimeLimit") is double t && t > 0) test.TimeLimitMs = (int)Math.Round(t * 1000);
            if (Num(e, "MemoryLimit") is double mem && mem > 0) test.MemoryLimitMb = (int)mem;
        }
        problem.TotalScore = problem.Tests.Sum(t => t.Score);
    }

    /// <summary>Ánh xạ tên evaluator của Themis sang checker tương ứng.</summary>
    private static void MapEvaluator(string evaluator, Problem problem)
    {
        var name = evaluator.ToLowerInvariant();
        problem.IgnoreCase = name.Contains("ignorecase");
        if (name.Contains("real") || name.Contains("float") || name.Contains("double"))
            problem.Checker = CheckerKind.Float;
        else if (name.Contains("word") || name.Contains("token"))
            problem.Checker = CheckerKind.Tokens;
        else if (name.Contains("exact") || name.Contains("binary"))
            problem.Checker = CheckerKind.Exact;
        else
            problem.Checker = CheckerKind.IgnoreTrailingWhitespace;
    }

    private static XDocument Load(string path)
    {
        var bytes = File.ReadAllBytes(path);
        // Header zlib: 0x78 0x01 / 0x9C / 0xDA.
        if (bytes.Length > 2 && bytes[0] == 0x78)
        {
            using var z = new ZLibStream(new MemoryStream(bytes), CompressionMode.Decompress);
            return XDocument.Load(z);
        }
        return XDocument.Parse(TextFile.Decode(bytes));
    }

    private static string? Str(XElement e, string name) => e.Attribute(name)?.Value?.Trim();

    private static bool Bool(XElement e, string name) =>
        string.Equals(Str(e, name), "true", StringComparison.OrdinalIgnoreCase);

    private static double? Num(XElement e, string name) =>
        double.TryParse(Str(e, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
}

namespace AutoJudge.Core.IO;

/// <summary>Một cặp file input/đáp án tìm được.</summary>
public sealed record TestFilePair(string Name, string InputPath, string OutputPath);

/// <summary>Kết quả ghép cặp: các cặp hợp lệ và các file không ghép được.</summary>
public sealed record PairingResult(IReadOnlyList<TestFilePair> Pairs, IReadOnlyList<string> Unmatched);

/// <summary>
/// Ghép cặp file test upload dạng phẳng: 1.in/1.out, 2.inp/2.ans, sum1.in/sum1.ok,
/// input01.txt/output01.txt... Không phân biệt hoa thường.
/// </summary>
public static class TestPairing
{
    public static readonly string[] InputExtensions = [".inp", ".in"];
    public static readonly string[] OutputExtensions = [".out", ".ans", ".ok"];

    /// <summary>Ghép cặp danh sách file theo phần tên (stem).</summary>
    public static PairingResult Pair(IEnumerable<string> files)
    {
        var inputs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var outputs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var unmatched = new List<string>();

        foreach (var file in files)
        {
            var kind = Classify(file, out var key);
            var target = kind switch { FileKind.Input => inputs, FileKind.Output => outputs, _ => null };
            if (target is null || !target.TryAdd(key, file))
                unmatched.Add(file);
        }

        var pairs = new List<TestFilePair>();
        foreach (var (key, input) in inputs)
        {
            if (outputs.Remove(key, out var output))
                pairs.Add(new TestFilePair(key, input, output));
            else
                unmatched.Add(input);
        }
        unmatched.AddRange(outputs.Values);

        pairs.Sort((a, b) => NaturalStringComparer.Instance.Compare(a.Name, b.Name));
        return new PairingResult(pairs, unmatched);
    }

    private enum FileKind { Other, Input, Output }

    /// <summary>Phân loại file là input/output và tính khóa ghép cặp.</summary>
    private static FileKind Classify(string path, out string key)
    {
        var name = Path.GetFileName(path);
        var ext = Path.GetExtension(name).ToLowerInvariant();
        var stem = Path.GetFileNameWithoutExtension(name);
        key = stem;

        if (InputExtensions.Contains(ext)) return FileKind.Input;
        if (OutputExtensions.Contains(ext)) return FileKind.Output;

        // Dạng input01.txt / output01.txt (hoặc in01.txt / out01.txt).
        if (ext == ".txt")
        {
            foreach (var (prefix, kind) in new[] { ("input", FileKind.Input), ("output", FileKind.Output), ("in", FileKind.Input), ("out", FileKind.Output), ("ans", FileKind.Output) })
            {
                if (stem.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    key = stem[prefix.Length..].TrimStart('_', '-', '.', ' ');
                    if (key.Length == 0) key = "1";
                    return kind;
                }
            }
        }
        return FileKind.Other;
    }

    /// <summary>
    /// Tìm cặp input/output trong một thư mục test kiểu Themis (vd Test01/SUM.INP, SUM.OUT).
    /// Ưu tiên file có tên trùng mã bài.
    /// </summary>
    public static (string Input, string Output)? FindInTestDirectory(string testDir, string problemCode)
    {
        var files = Directory.GetFiles(testDir);
        var input = PickFile(files, InputExtensions, problemCode);
        var output = PickFile(files, OutputExtensions, problemCode);
        if (input is null || output is null)
        {
            // Thử dạng input.txt / output.txt.
            var pr = Pair(files);
            if (pr.Pairs.Count == 1) return (pr.Pairs[0].InputPath, pr.Pairs[0].OutputPath);
            return null;
        }
        return (input, output);
    }

    private static string? PickFile(string[] files, string[] extensions, string code)
    {
        var candidates = files.Where(f => extensions.Contains(Path.GetExtension(f).ToLowerInvariant())).ToList();
        if (candidates.Count == 0) return null;
        // Ưu tiên tên trùng mã bài, sau đó theo thứ tự phần mở rộng ưu tiên.
        return candidates
            .OrderBy(f => string.Equals(Path.GetFileNameWithoutExtension(f), code, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(f => Array.IndexOf(extensions, Path.GetExtension(f).ToLowerInvariant()))
            .First();
    }
}

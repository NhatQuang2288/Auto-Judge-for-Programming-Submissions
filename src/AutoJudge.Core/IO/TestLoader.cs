using System.IO.Compression;
using AutoJudge.Core.Models;

namespace AutoJudge.Core.IO;

/// <summary>Đọc bộ test theo cấu trúc Themis và nhập test dạng phẳng / zip.</summary>
public static class TestLoader
{
    /// <summary>
    /// Đọc thư mục Tasks/: mỗi thư mục con là một bài (tên thư mục = mã bài).
    /// Nếu thư mục bài có Settings.cfg của Themis thì đọc luôn cấu hình.
    /// </summary>
    public static List<Problem> LoadTasksRoot(string tasksRoot)
    {
        var problems = new List<Problem>();
        foreach (var dir in Directory.GetDirectories(tasksRoot).Order(NaturalStringComparer.Instance))
        {
            var problem = LoadProblemDirectory(dir);
            if (problem.Tests.Count > 0) problems.Add(problem);
        }
        // Người dùng chọn thẳng thư mục một bài.
        if (problems.Count == 0)
        {
            var single = LoadProblemDirectory(tasksRoot);
            if (single.Tests.Count > 0) problems.Add(single);
        }
        return problems;
    }

    /// <summary>Tạo bài từ một thư mục (mã bài = tên thư mục).</summary>
    public static Problem LoadProblemDirectory(string problemDir, string? code = null)
    {
        code ??= Path.GetFileName(Path.TrimEndingDirectorySeparator(problemDir));
        var problem = new Problem { Code = code, Name = code, TestsDirectory = problemDir };
        problem.Tests = ScanTests(problemDir, code);

        var cfg = Path.Combine(problemDir, "Settings.cfg");
        if (File.Exists(cfg))
        {
            try { ThemisSettingsReader.Apply(cfg, problem); }
            catch (Exception ex) { Logging.AppLog.Warn($"Không đọc được {cfg}: {ex.Message}"); }
        }
        return problem;
    }

    /// <summary>
    /// Quét test trong thư mục bài: ưu tiên các thư mục con (Test01/SUM.INP, SUM.OUT);
    /// nếu không có thì ghép cặp các file nằm phẳng (1.in, 1.out...).
    /// </summary>
    public static List<TestCase> ScanTests(string problemDir, string problemCode)
    {
        var tests = new List<TestCase>();
        if (!Directory.Exists(problemDir)) return tests;

        foreach (var sub in Directory.GetDirectories(problemDir).Order(NaturalStringComparer.Instance))
        {
            var pair = TestPairing.FindInTestDirectory(sub, problemCode);
            if (pair is { } p)
                tests.Add(new TestCase { Name = Path.GetFileName(sub), InputPath = p.Input, OutputPath = p.Output });
        }
        if (tests.Count > 0) return tests;

        var flat = TestPairing.Pair(Directory.GetFiles(problemDir));
        tests.AddRange(flat.Pairs.Select(pr => new TestCase { Name = pr.Name, InputPath = pr.InputPath, OutputPath = pr.OutputPath }));
        return tests;
    }

    /// <summary>
    /// Nhập các file upload phẳng (1.in, 1.out...): ghép cặp rồi tạo thư mục
    /// <paramref name="problemDir"/>/TestNN/CODE.INP, CODE.OUT.
    /// </summary>
    public static PairingResult ImportFlatFiles(IEnumerable<string> files, string problemDir, string problemCode)
    {
        var result = TestPairing.Pair(files);
        WritePairs(result.Pairs, problemDir, problemCode);
        return result;
    }

    /// <summary>
    /// Nhập bộ test từ file zip. Zip có thể chứa thư mục test kiểu Themis hoặc các file phẳng.
    /// </summary>
    public static PairingResult ImportZip(string zipPath, string problemDir, string problemCode)
    {
        var extractDir = Path.Combine(Path.GetTempPath(), "AutoJudge", "zip-" + Guid.NewGuid().ToString("N"));
        try
        {
            // ExtractToDirectory đã chặn zip-slip (đường dẫn thoát ra ngoài thư mục đích).
            ZipFile.ExtractToDirectory(zipPath, extractDir);

            // 1) Thư mục nào chứa đúng một cặp input/output thì coi là một test.
            var pairs = new List<TestFilePair>();
            foreach (var dir in Directory.GetDirectories(extractDir, "*", SearchOption.AllDirectories).Order(NaturalStringComparer.Instance))
            {
                if (Directory.GetDirectories(dir).Length > 0) continue;
                if (TestPairing.FindInTestDirectory(dir, problemCode) is { } p)
                    pairs.Add(new TestFilePair(Path.GetFileName(dir), p.Input, p.Output));
            }

            PairingResult result;
            if (pairs.Count > 1)
            {
                result = new PairingResult(pairs, []);
            }
            else
            {
                // 2) Ngược lại ghép cặp phẳng toàn bộ file.
                result = TestPairing.Pair(Directory.GetFiles(extractDir, "*", SearchOption.AllDirectories));
            }
            WritePairs(result.Pairs, problemDir, problemCode);
            return result with { Unmatched = result.Unmatched.Select(f => Path.GetRelativePath(extractDir, f)).ToList() };
        }
        finally
        {
            try { Directory.Delete(extractDir, recursive: true); } catch { /* bỏ qua */ }
        }
    }

    private static void WritePairs(IReadOnlyList<TestFilePair> pairs, string problemDir, string problemCode)
    {
        Directory.CreateDirectory(problemDir);
        int start = Directory.GetDirectories(problemDir).Length;
        var width = Math.Max(2, (start + pairs.Count).ToString().Length);
        for (int i = 0; i < pairs.Count; i++)
        {
            string testDir;
            int n = start + i + 1;
            do { testDir = Path.Combine(problemDir, "Test" + n.ToString().PadLeft(width, '0')); n++; }
            while (Directory.Exists(testDir));

            Directory.CreateDirectory(testDir);
            File.Copy(pairs[i].InputPath, Path.Combine(testDir, problemCode + ".INP"), overwrite: true);
            File.Copy(pairs[i].OutputPath, Path.Combine(testDir, problemCode + ".OUT"), overwrite: true);
        }
    }
}

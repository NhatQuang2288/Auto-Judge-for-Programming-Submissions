using AutoJudge.Core.Execution;

namespace AutoJudge.Tests;

internal static class TestPaths
{
    /// <summary>Thư mục gốc repo (chứa NQJudge.slnx).</summary>
    public static string RepoRoot { get; } = FindRoot();

    public static string Samples => Path.Combine(RepoRoot, "Samples");
    public static string SumTasks => Path.Combine(Samples, "Tasks", "SUM");
    public static string Solutions => Path.Combine(Samples, "Solutions");

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "NQJudge.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Không tìm thấy NQJudge.slnx");
    }
}

/// <summary>Thư mục tạm tự xóa sau test.</summary>
internal sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AutoJudgeTests", Guid.NewGuid().ToString("N"));

    public TempDir() => Directory.CreateDirectory(Path);

    public string File(string name, string content)
    {
        var p = System.IO.Path.Combine(Path, name);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!);
        System.IO.File.WriteAllText(p, content);
        return p;
    }

    public void Dispose()
    {
        try { Directory.Delete(Path, true); } catch { /* bỏ qua */ }
    }
}

internal static class TestTools
{
    /// <summary>Tên lệnh Python theo hệ điều hành.</summary>
    public static string Python => OperatingSystem.IsWindows() ? "python" : "python3";

    public static string Map(string tool) => tool == "python" ? Python : tool;
}

/// <summary>Fact tự bỏ qua nếu máy không có công cụ (g++, python3, fpc...) trong PATH.</summary>
public sealed class RequiresToolFactAttribute : FactAttribute
{
    public RequiresToolFactAttribute(params string[] tools)
    {
        var missing = tools.Select(TestTools.Map).Where(t => ExecutableResolver.Resolve(t) is null).ToList();
        if (missing.Count > 0) Skip = $"Thiếu công cụ: {string.Join(", ", missing)}";
    }
}

/// <summary>Biên dịch các bài mẫu C++ một lần cho cả lớp test.</summary>
public sealed class CompiledSamplesFixture : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly Dictionary<string, string?> _cache = new();
    private readonly Lock _gate = new();

    /// <summary>Trả về đường dẫn file chạy, hoặc null nếu biên dịch lỗi.</summary>
    public string? Compile(string sampleName)
    {
        lock (_gate)
        {
            if (_cache.TryGetValue(sampleName, out var cached)) return cached;
            var src = Path.Combine(TestPaths.Solutions, sampleName + ".cpp");
            var exe = Path.Combine(_dir.Path, sampleName + (OperatingSystem.IsWindows() ? ".exe" : ""));
            var args = new List<string> { "-std=c++17", "-O2", "-o", exe, src };
            if (OperatingSystem.IsWindows()) args.InsertRange(0, ["-static", "-Wl,--stack,268435456"]);
            var r = ProcessRunner.Instance.RunAsync(new RunRequest
            {
                FileName = "g++",
                Arguments = args,
                WorkingDirectory = _dir.Path,
                WallTimeLimitMs = 60_000,
            }).GetAwaiter().GetResult();
            var result = r.Succeeded && File.Exists(exe) ? exe : null;
            _cache[sampleName] = result;
            return result;
        }
    }

    public void Dispose() => _dir.Dispose();
}

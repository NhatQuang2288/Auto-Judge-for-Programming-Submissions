#pragma warning disable CA1416 // Các test macOS được bảo vệ bởi MacFact.
using AutoJudge.Core.Execution;
using AutoJudge.Core.Grading;
using AutoJudge.Core.IO;
using AutoJudge.Core.Models;

namespace AutoJudge.Tests;

/// <summary>Fact chỉ chạy trên macOS (và có công cụ cần thiết).</summary>
public sealed class MacFactAttribute : FactAttribute
{
    public MacFactAttribute(params string[] tools)
    {
        if (!OperatingSystem.IsMacOS()) { Skip = "Chỉ chạy trên macOS"; return; }
        var missing = tools.Select(TestTools.Map).Where(t => ExecutableResolver.Resolve(t) is null).ToList();
        if (missing.Count > 0) Skip = $"Thiếu công cụ: {string.Join(", ", missing)}";
    }
}

/// <summary>Kiểm tra helper nqrun và sandbox trên macOS.</summary>
public class MacRunnerTests
{
    private static async Task<(RunResult Result, string Output)> CompileAndRun(TempDir t, string code, bool sandbox,
        IReadOnlyList<string>? denied = null, Dictionary<string, string>? env = null)
    {
        var src = t.File("prog.cpp", code);
        var exe = Path.Combine(t.Path, "prog");
        var compile = await ProcessRunner.Instance.RunAsync(new RunRequest
        {
            FileName = "g++",
            Arguments = ["-std=c++17", "-O0", "-I", NativeSupport.IncludeDirectory, "-Wl,-stack_size,0x10000000", "-o", exe, src],
            WorkingDirectory = t.Path,
            WallTimeLimitMs = 60_000,
        });
        Assert.True(compile.Succeeded, compile.StderrText);

        var run = Path.Combine(t.Path, "run");
        Directory.CreateDirectory(run);
        var r = await ProcessRunner.Instance.RunAsync(new RunRequest
        {
            FileName = exe,
            WorkingDirectory = run,
            CpuTimeLimitMs = 2000,
            WallTimeLimitMs = 5000,
            MemoryLimitBytes = 512L * 1024 * 1024,
            MaxProcesses = 1,
            Sandbox = sandbox,
            SandboxDeniedReadDirectories = denied ?? [],
        });
        return (r, r.StdoutText);
    }

    [MacFact("cc")]
    public void Helper_IsBuiltFromEmbeddedSource()
    {
        Assert.NotNull(NativeSupport.HelperPath);
        Assert.True(File.Exists(NativeSupport.HelperPath));
        Assert.True(File.Exists(Path.Combine(NativeSupport.IncludeDirectory, "bits", "stdc++.h")));
        Assert.StartsWith("nqrun", ProcessRunner.Mechanism);
    }

    [MacFact("g++")]
    public async Task BitsStdcpp_And_DeepRecursion_Work()
    {
        using var t = new TempDir();
        var (r, output) = await CompileAndRun(t, """
            #include <bits/stdc++.h>
            using namespace std;
            int depth(int n) { volatile char buf[512]; buf[0] = (char)n; return n == 0 ? 0 : 1 + depth(n - 1) + buf[0] * 0; }
            int main() { vector<int> v{3, 1, 2}; sort(v.begin(), v.end()); cout << v[0] << " " << depth(200000) << endl; }
            """, sandbox: true);
        Assert.Equal(RunStatus.Exited, r.Status);
        Assert.Equal(0, r.ExitCode);
        Assert.Equal("1 200000", output.Trim());
    }

    [MacFact("g++")]
    public async Task Sandbox_BlocksForkWritesOutsideAndReadingProtectedFiles()
    {
        using var t = new TempDir();
        using var secret = new TempDir();
        var answer = secret.File("SUM.OUT", "42");
        var code = $$"""
            #include <cstdio>
            #include <unistd.h>
            int main() {
                pid_t p = fork();
                if (p == 0) _exit(0);
                std::printf("fork=%s\n", p < 0 ? "blocked" : "ok");
                FILE* a = std::fopen("/tmp/nqjudge_test_escape.txt", "w");
                std::printf("tmp=%s\n", a ? "ok" : "blocked");
                FILE* b = std::fopen("local.txt", "w");
                std::printf("local=%s\n", b ? "ok" : "blocked");
                FILE* c = std::fopen("{{answer}}", "r");
                std::printf("answer=%s\n", c ? "ok" : "blocked");
            }
            """;
        var (r, output) = await CompileAndRun(t, code, sandbox: true, denied: [secret.Path]);
        File.Delete("/tmp/nqjudge_test_escape.txt");

        Assert.Equal(RunStatus.Exited, r.Status);
        Assert.Contains("fork=blocked", output);
        Assert.Contains("tmp=blocked", output);
        Assert.Contains("local=ok", output);
        Assert.Contains("answer=blocked", output);
    }

    [MacFact("g++")]
    public async Task WithoutSandbox_FilesAreReadable_ButForkStillBlocked()
    {
        using var t = new TempDir();
        using var secret = new TempDir();
        var answer = secret.File("SUM.OUT", "42");
        var (_, output) = await CompileAndRun(t, $$"""
            #include <cstdio>
            #include <unistd.h>
            int main() {
                pid_t p = fork(); if (p == 0) _exit(0);
                std::printf("fork=%s answer=%s\n", p < 0 ? "blocked" : "ok", std::fopen("{{answer}}", "r") ? "ok" : "blocked");
            }
            """, sandbox: false);
        Assert.Contains("fork=blocked", output); // RLIMIT_NPROC vẫn chặn tạo tiến trình con
        Assert.Contains("answer=ok", output);
    }

    [MacFact("python")]
    public async Task Sandbox_BlocksNetwork()
    {
        using var t = new TempDir();
        var script = t.File("net.py", """
            import socket
            try:
                socket.create_connection(("1.1.1.1", 80), timeout=3)
                print("network=ok")
            except OSError:
                print("network=blocked")
            """);
        var r = await ProcessRunner.Instance.RunAsync(new RunRequest
        {
            FileName = TestTools.Python,
            Arguments = [script],
            WorkingDirectory = t.Path,
            WallTimeLimitMs = 10_000,
            Sandbox = true,
        });
        Assert.Equal("network=blocked", r.StdoutText.Trim());
    }

    [MacFact("g++")]
    public async Task CpuTime_IsMeasuredAccurately()
    {
        using var t = new TempDir();
        // Vòng lặp bận ~300 ms CPU rồi thoát.
        var (r, _) = await CompileAndRun(t, """
            #include <chrono>
            int main() {
                auto start = std::chrono::steady_clock::now();
                volatile unsigned long long x = 0;
                while (std::chrono::steady_clock::now() - start < std::chrono::milliseconds(300)) x = x + 1;
            }
            """, sandbox: false);
        Assert.Equal(RunStatus.Exited, r.Status);
        Assert.InRange(r.CpuTimeMs, 250, 450);
    }

    [MacFact]
    public void SandboxProfile_ContainsRules()
    {
        using var t = new TempDir();
        using var other = new TempDir();
        var profile = MacProcessRunner.BuildSandboxProfile(new RunRequest
        {
            FileName = "x",
            WorkingDirectory = t.Path,
            MaxProcesses = 1,
            Sandbox = true,
            SandboxDeniedReadDirectories = [other.Path, Path.GetDirectoryName(t.Path)!], // thư mục cha của thư mục làm việc bị bỏ qua
        });
        Assert.Contains("(deny network*)", profile);
        Assert.Contains("(deny process-fork)", profile);
        Assert.Contains($"(subpath \"{MacProcessRunner.Real(t.Path)}\")", profile);
        Assert.Contains($"(deny file-read* (subpath \"{MacProcessRunner.Real(other.Path)}\"))", profile);
        Assert.StartsWith("/private/", MacProcessRunner.Real(t.Path)); // /var → /private/var
    }

    [MacFact("g++")]
    public async Task Grading_WithSandbox_GivesSameVerdicts()
    {
        using var temp = new TempDir();
        var settings = JudgeSettings.CreateDefault();
        settings.TempRoot = temp.Path;
        settings.UseSandbox = true;
        var problem = TestLoader.LoadProblemDirectory(TestPaths.SumTasks);
        var service = new GradingService(settings, protectedDirectories: [Path.Combine(TestPaths.Samples, "Submissions")]);

        foreach (var (file, verdict) in new[] { ("AC.cpp", Verdict.AC), ("WA.cpp", Verdict.WA), ("RE.cpp", Verdict.RE) })
        {
            var sub = SubmissionScanner.FromFile(Path.Combine(TestPaths.Solutions, file), settings)!;
            sub.ProblemCode = "SUM";
            var r = await service.GradeAsync(sub, problem);
            Assert.Equal(verdict, r.Verdict);
        }
    }

    [Fact]
    public async Task PortableRunner_StillDetectsTle()
    {
        if (OperatingSystem.IsWindows()) return;
        using var t = new TempDir();
        var script = t.File("loop.py", "while True:\n    pass\n");
        var r = await PortableProcessRunner.RunAsync(new RunRequest
        {
            FileName = TestTools.Python,
            Arguments = [script],
            WorkingDirectory = t.Path,
            CpuTimeLimitMs = 300,
            WallTimeLimitMs = 3000,
        }, CancellationToken.None);
        Assert.Equal(RunStatus.TimeLimitExceeded, r.Status);
    }
}

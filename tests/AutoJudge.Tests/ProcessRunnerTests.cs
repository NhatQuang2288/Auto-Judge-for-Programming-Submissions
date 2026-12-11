using AutoJudge.Core.Execution;

namespace AutoJudge.Tests;

/// <summary>Phân loại kết quả chạy của ProcessRunner trên các bài mẫu C++.</summary>
public class ProcessRunnerTests(CompiledSamplesFixture samples) : IClassFixture<CompiledSamplesFixture>
{
    private static string Input(int test) => Path.Combine(TestPaths.SumTasks, $"Test{test:00}", "SUM.INP");
    private static string Answer(int test) => File.ReadAllText(Path.Combine(TestPaths.SumTasks, $"Test{test:00}", "SUM.OUT")).Trim();

    private async Task<RunResult> RunSample(string name, int test = 1, int timeMs = 1000, int memMb = 256)
    {
        var exe = samples.Compile(name);
        Assert.NotNull(exe);
        using var dir = new TempDir();
        return await ProcessRunner.Instance.RunAsync(new RunRequest
        {
            FileName = exe,
            WorkingDirectory = dir.Path,
            StdinPath = Input(test),
            CpuTimeLimitMs = timeMs,
            WallTimeLimitMs = timeMs * 3,
            MemoryLimitBytes = memMb * 1024L * 1024,
            MaxProcesses = 1,
            OutputLimitBytes = 64L * 1024 * 1024,
        });
    }

    [RequiresToolFact("g++")]
    public async Task AC_ExitsNormally_WithCorrectOutput()
    {
        var r = await RunSample("AC", test: 5);
        Assert.Equal(RunStatus.Exited, r.Status);
        Assert.Equal(0, r.ExitCode);
        Assert.Equal(Answer(5), r.StdoutText.Trim());
        Assert.True(r.CpuTimeMs < 1000);
    }

    [RequiresToolFact("g++")]
    public async Task WA_ProducesDifferentOutputOnBigTest()
    {
        var small = await RunSample("WA", test: 1);
        var big = await RunSample("WA", test: 5);
        Assert.Equal(Answer(1), small.StdoutText.Trim());
        Assert.Equal(RunStatus.Exited, big.Status);
        Assert.NotEqual(Answer(5), big.StdoutText.Trim());
    }

    [RequiresToolFact("g++")]
    public async Task TLE_InfiniteLoop_IsKilled()
    {
        var r = await RunSample("TLE", timeMs: 500);
        Assert.Equal(RunStatus.TimeLimitExceeded, r.Status);
        Assert.True(r.WallTimeMs < 5000, $"wall = {r.WallTimeMs}");
    }

    [RequiresToolFact("g++")]
    public async Task MLE_HugeVector_IsDetected()
    {
        var r = await RunSample("MLE", timeMs: 5000, memMb: 256);
        Assert.Equal(RunStatus.MemoryLimitExceeded, r.Status);
    }

    [RequiresToolFact("g++")]
    public async Task RE_CrashesWithNonZeroExitCode()
    {
        var r = await RunSample("RE");
        Assert.Equal(RunStatus.Exited, r.Status);
        Assert.NotEqual(0, r.ExitCode);
        Assert.False(string.IsNullOrEmpty(ExitCodeInfo.Describe(r.ExitCode)));
    }

    [Fact]
    public async Task MissingProgram_FailsToStart()
    {
        using var dir = new TempDir();
        var r = await ProcessRunner.Instance.RunAsync(new RunRequest { FileName = "khong-ton-tai-xyz", WorkingDirectory = dir.Path });
        Assert.Equal(RunStatus.FailedToStart, r.Status);
    }

    [RequiresToolFact("python")]
    public async Task OutputLimit_IsEnforced()
    {
        using var dir = new TempDir();
        var script = dir.File("spam.py", "import sys\nwhile True:\n    sys.stdout.write('x' * 65536)\n");
        var r = await ProcessRunner.Instance.RunAsync(new RunRequest
        {
            FileName = TestTools.Python,
            Arguments = [script],
            WorkingDirectory = dir.Path,
            StdoutPath = Path.Combine(dir.Path, "out.txt"),
            CpuTimeLimitMs = 10_000,
            WallTimeLimitMs = 20_000,
            OutputLimitBytes = 1024 * 1024,
        });
        Assert.Equal(RunStatus.OutputLimitExceeded, r.Status);
        Assert.True(new FileInfo(Path.Combine(dir.Path, "out.txt")).Length <= 1024 * 1024);
    }

    [RequiresToolFact("python")]
    public async Task SleepingProgram_HitsWallClockLimit()
    {
        using var dir = new TempDir();
        var script = dir.File("sleep.py", "import time\ntime.sleep(30)\n");
        var r = await ProcessRunner.Instance.RunAsync(new RunRequest
        {
            FileName = TestTools.Python,
            Arguments = [script],
            WorkingDirectory = dir.Path,
            CpuTimeLimitMs = 300,
            WallTimeLimitMs = 900,
        });
        Assert.Equal(RunStatus.TimeLimitExceeded, r.Status);
        Assert.True(r.WallTimeExceeded);
    }

    [RequiresToolFact("python")]
    public async Task Cancellation_StopsProcess()
    {
        using var dir = new TempDir();
        var script = dir.File("sleep.py", "import time\ntime.sleep(30)\n");
        using var cts = new CancellationTokenSource(300);
        var r = await ProcessRunner.Instance.RunAsync(new RunRequest
        {
            FileName = TestTools.Python,
            Arguments = [script],
            WorkingDirectory = dir.Path,
        }, cts.Token);
        Assert.Equal(RunStatus.Cancelled, r.Status);
    }

    [Theory]
    [InlineData("-o \"{exe}\" \"{src}\"", new[] { "-o", "{exe}", "{src}" })]
    [InlineData("-FE\"{dir}\" -o\"{exe}\"", new[] { "-FE{dir}", "-o{exe}" })]
    [InlineData("  a   b ", new[] { "a", "b" })]
    [InlineData("\"\"", new[] { "" })]
    public void CommandLine_SplitTemplate(string template, string[] expected) =>
        Assert.Equal(expected, CommandLine.SplitTemplate(template));

    [Fact]
    public void CommandLine_ExpandTemplate_KeepsPathsWithSpacesAsOneArgument()
    {
        var args = CommandLine.ExpandTemplate("-o \"{exe}\" {src}", new Dictionary<string, string>
        {
            ["exe"] = @"C:\Thu muc\a.exe",
            ["src"] = @"C:\Thu muc\a.cpp",
        });
        Assert.Equal(["-o", @"C:\Thu muc\a.exe", @"C:\Thu muc\a.cpp"], args);
    }

    [Theory]
    [InlineData(new[] { "a", "b c" }, "a \"b c\"")]
    [InlineData(new[] { @"C:\x y\" }, "\"C:\\x y\\\\\"")]
    [InlineData(new[] { "say \"hi\"" }, "\"say \\\"hi\\\"\"")]
    [InlineData(new[] { "" }, "\"\"")]
    public void CommandLine_Join_QuotesLikeWindows(string[] args, string expected) =>
        Assert.Equal(expected, CommandLine.Join(args));
}

using AutoJudge.Core.Grading;
using AutoJudge.Core.IO;
using AutoJudge.Core.Models;

namespace AutoJudge.Tests;

/// <summary>Chấm trọn quy trình (biên dịch → chạy → so sánh) trên các bài mẫu trong Samples/.</summary>
public class GradingServiceTests : IDisposable
{
    private readonly TempDir _temp = new();
    private readonly JudgeSettings _settings;

    public GradingServiceTests()
    {
        _settings = JudgeSettings.CreateDefault();
        _settings.TempRoot = _temp.Path;
        _settings.CompileTimeoutMs = 60_000;
    }

    public void Dispose() => _temp.Dispose();

    private static Problem SumProblem() => TestLoader.LoadProblemDirectory(TestPaths.SumTasks);

    private async Task<SubmissionResult> Grade(string solutionFile, Problem? problem = null)
    {
        var sub = SubmissionScanner.FromFile(Path.Combine(TestPaths.Solutions, solutionFile), _settings)!;
        sub.ProblemCode = "SUM";
        return await new GradingService(_settings).GradeAsync(sub, problem ?? SumProblem());
    }

    [RequiresToolFact("g++")]
    public async Task AC_cpp_GetsFullScore()
    {
        var r = await Grade("AC.cpp");
        Assert.Equal(Verdict.AC, r.Verdict);
        Assert.Equal(10, r.Score, 6);
        Assert.Equal(5, r.Tests.Count);
        Assert.All(r.Tests, t => Assert.Equal(Verdict.AC, t.Verdict));
    }

    [RequiresToolFact("g++")]
    public async Task WA_cpp_FailsOnlyTest05()
    {
        var r = await Grade("WA.cpp");
        Assert.Equal(Verdict.WA, r.Verdict);
        Assert.Equal(8, r.Score, 6);
        Assert.Equal(["Test05"], r.Tests.Where(t => t.Verdict != Verdict.AC).Select(t => t.TestName));
        Assert.Equal(1, r.Tests[4].FirstDiffLine);
    }

    [RequiresToolFact("g++")]
    public async Task TLE_cpp()
    {
        var p = SumProblem();
        p.TimeLimitMs = 300;
        p.Tests = p.Tests.Take(2).ToList();
        var r = await Grade("TLE.cpp", p);
        Assert.Equal(Verdict.TLE, r.Verdict);
        Assert.All(r.Tests, t => Assert.Equal(Verdict.TLE, t.Verdict));
        Assert.Equal(0, r.Score);
    }

    [RequiresToolFact("g++")]
    public async Task MLE_cpp()
    {
        var p = SumProblem();
        p.TimeLimitMs = 5000;
        p.Tests = p.Tests.Take(1).ToList();
        var r = await Grade("MLE.cpp", p);
        Assert.Equal(Verdict.MLE, r.Verdict);
    }

    [RequiresToolFact("g++")]
    public async Task RE_cpp()
    {
        var p = SumProblem();
        p.Tests = p.Tests.Take(2).ToList();
        var r = await Grade("RE.cpp", p);
        Assert.Equal(Verdict.RE, r.Verdict);
        Assert.All(r.Tests, t => Assert.StartsWith("Exit code", t.Message));
    }

    [RequiresToolFact("g++")]
    public async Task CE_cpp_HasCompilerMessage()
    {
        var r = await Grade("CE.cpp");
        Assert.Equal(Verdict.CE, r.Verdict);
        Assert.Empty(r.Tests);
        Assert.Contains("error", r.CompileMessage, StringComparison.OrdinalIgnoreCase);
    }

    [RequiresToolFact("python")]
    public async Task AC_py()
    {
        var r = await Grade("AC.py");
        Assert.Equal(Verdict.AC, r.Verdict);
        Assert.Equal(10, r.Score, 6);
    }

    [RequiresToolFact("fpc")]
    public async Task AC_pas()
    {
        var r = await Grade("AC.pas");
        Assert.Equal(Verdict.AC, r.Verdict);
    }

    [RequiresToolFact("python")]
    public async Task PythonSyntaxError_IsCE()
    {
        using var t = new TempDir();
        var file = t.File("SUM.py", "print(\n");
        var sub = SubmissionScanner.FromFile(file, _settings)!;
        var r = await new GradingService(_settings).GradeAsync(sub, SumProblem());
        Assert.Equal(Verdict.CE, r.Verdict);
    }

    [RequiresToolFact("python")]
    public async Task FileIoMode_ReadsAndWritesNamedFiles_WithPerTestScores()
    {
        var p = SumProblem();
        p.IoMode = IoMode.File;
        p.ScoringMode = ScoringMode.PerTest;
        for (int i = 0; i < p.Tests.Count; i++) p.Tests[i].Score = i + 1; // 1..5 → tổng 15

        using var t = new TempDir();
        var file = t.File("SUM.py",
            "d=open('SUM.INP').read().split()\nn=int(d[0])\ns=sum(map(int,d[1:n+1]))\n" +
            "open('SUM.OUT','w').write(str(s if n < 100 else 0)+'\\n')\n"); // cố ý sai test 5
        var sub = SubmissionScanner.FromFile(file, _settings)!;
        var r = await new GradingService(_settings).GradeAsync(sub, p);

        Assert.Equal(Verdict.WA, r.Verdict);
        Assert.Equal(10, r.Score, 6);
        Assert.Equal(15, r.MaxScore, 6);
    }

    [RequiresToolFact("python")]
    public async Task FileIoMode_MissingOutputFile_IsWA()
    {
        var p = SumProblem();
        p.IoMode = IoMode.File;
        p.Tests = p.Tests.Take(1).ToList();
        using var t = new TempDir();
        var sub = SubmissionScanner.FromFile(t.File("SUM.py", "print(15)\n"), _settings)!;
        var r = await new GradingService(_settings).GradeAsync(sub, p);
        Assert.Equal(Verdict.WA, r.Tests[0].Verdict);
        Assert.Contains("SUM.OUT", r.Tests[0].Message);
    }

    [Fact]
    public async Task MissingCompiler_IsInternalError_NotCE()
    {
        _settings.FindLanguage("cpp")!.CompilerPath = "khong-co-compiler-nay";
        var r = await Grade("AC.cpp");
        Assert.Equal(Verdict.IE, r.Verdict);
    }

    [RequiresToolFact("g++", "python")]
    public async Task GradeAll_RunsInParallel_AndBuildsScoreboard()
    {
        _settings.MaxParallelism = 4;
        var contest = new Contest { Problems = [SumProblem()] };
        // Giữ TL mặc định 1 s: lần chạy đầu của file vừa biên dịch trên macOS có thể chậm (Gatekeeper).
        foreach (var s in SubmissionScanner.Scan(Path.Combine(TestPaths.Samples, "Submissions"), _settings)
                     .Where(s => s.LanguageId != "pascal" || Core.Execution.ExecutableResolver.Resolve("fpc") is not null))
            contest.UpsertSubmission(s);

        var events = new List<GradingProgress>();
        var progress = new SyncProgress<GradingProgress>(events.Add);
        var jobs = contest.Submissions.Select(s => new GradingJob(s, contest.Problems[0])).ToList();
        var results = await new GradingService(_settings).GradeAllAsync(jobs, progress);
        foreach (var r in results) contest.UpsertResult(r);

        var byName = results.ToDictionary(r => r.Contestant);
        Assert.Equal(Verdict.AC, byName["TS01_AC_cpp"].Verdict);
        Assert.Equal(Verdict.WA, byName["TS02_WA_cpp"].Verdict);
        Assert.Equal(Verdict.TLE, byName["TS03_TLE_cpp"].Verdict);
        Assert.Equal(Verdict.MLE, byName["TS04_MLE_cpp"].Verdict);
        Assert.Equal(Verdict.RE, byName["TS05_RE_cpp"].Verdict);
        Assert.Equal(Verdict.CE, byName["TS06_CE_cpp"].Verdict);
        Assert.Equal(Verdict.AC, byName["TS07_AC_py"].Verdict);

        var board = Scoreboard.Build(contest);
        Assert.Equal(1, board[0].Rank);
        Assert.Equal(1, board[1].Rank); // hai bài AC đồng hạng
        Assert.Contains(events, e => e.Kind == GradingEventKind.SubmissionDone);
        Assert.Equal(events.Max(e => e.TotalUnits), events.Max(e => e.CompletedUnits));
    }

    [RequiresToolFact("python")]
    public async Task Cancellation_ThrowsOperationCanceled()
    {
        using var t = new TempDir();
        var sub = SubmissionScanner.FromFile(t.File("SUM.py", "import time\ntime.sleep(30)\n"), _settings)!;
        var p = SumProblem();
        p.TimeLimitMs = 20_000;
        using var cts = new CancellationTokenSource(1500);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new GradingService(_settings).GradeAsync(sub, p, null, cts.Token));
    }

    /// <summary>IProgress gọi đồng bộ (Progress&lt;T&gt; mặc định post sang thread pool).</summary>
    private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
    {
        private readonly Lock _gate = new();
        public void Report(T value) { lock (_gate) handler(value); }
    }
}

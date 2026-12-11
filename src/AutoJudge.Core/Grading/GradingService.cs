using AutoJudge.Core.Checking;
using AutoJudge.Core.Compilation;
using AutoJudge.Core.Execution;
using AutoJudge.Core.IO;
using AutoJudge.Core.Logging;
using AutoJudge.Core.Models;

namespace AutoJudge.Core.Grading;

public enum GradingEventKind { Info, Warning, Error, Compile, Test, SubmissionDone }

/// <summary>Sự kiện tiến độ chấm (dùng với IProgress&lt;T&gt;).</summary>
public sealed record GradingProgress(
    GradingEventKind Kind,
    string Message,
    string Contestant = "",
    string ProblemCode = "",
    string? TestName = null,
    int CompletedUnits = 0,
    int TotalUnits = 0,
    SubmissionResult? Result = null,
    Verdict? TestVerdict = null);

/// <summary>Một việc chấm: bài làm + bài thi tương ứng.</summary>
public sealed record GradingJob(Submission Submission, Problem Problem);

/// <summary>
/// Điều phối chấm: biên dịch → chạy từng test → so sánh → tổng hợp điểm.
/// Mỗi bài làm chạy trong thư mục tạm riêng, không bao giờ chạy trong thư mục bài làm gốc.
/// </summary>
/// <param name="protectedDirectories">
/// Thư mục bài làm chạy trong sandbox không được đọc (vd thư mục Submissions của kỳ thi) – ngoài thư mục test của bài.
/// </param>
public sealed class GradingService(JudgeSettings settings, IProcessRunner? runner = null, IEnumerable<string>? protectedDirectories = null)
{
    private readonly IReadOnlyList<string> _protected = (protectedDirectories ?? []).Where(d => !string.IsNullOrWhiteSpace(d)).ToList();

    private const int PreviewBytes = 8 * 1024;
    private readonly IProcessRunner _runner = runner ?? ProcessRunner.Instance;

    /// <summary>Đếm tiến độ chung khi chấm nhiều bài.</summary>
    private sealed class ProgressCounter(int total, IProgress<GradingProgress>? progress)
    {
        private int _done;
        public int Total => total;
        public int Done => Volatile.Read(ref _done);
        public IProgress<GradingProgress>? Progress => progress;
        public void Add(int units) => Interlocked.Add(ref _done, units);
    }

    /// <summary>Chấm nhiều bài làm, song song theo cấu hình. Trả về kết quả theo thứ tự job.</summary>
    public async Task<IReadOnlyList<SubmissionResult>> GradeAllAsync(
        IReadOnlyList<GradingJob> jobs, IProgress<GradingProgress>? progress = null, CancellationToken ct = default)
    {
        var results = new SubmissionResult[jobs.Count];
        var counter = new ProgressCounter(jobs.Sum(j => Math.Max(1, j.Problem.Tests.Count)), progress);
        int parallelism = settings.SequentialForTiming ? 1 : Math.Max(1, settings.MaxParallelism);

        progress?.Report(new GradingProgress(GradingEventKind.Info,
            $"Bắt đầu chấm {jobs.Count} bài làm ({(parallelism == 1 ? "tuần tự" : $"{parallelism} luồng song song")}).",
            TotalUnits: counter.Total));

        await Parallel.ForEachAsync(Enumerable.Range(0, jobs.Count),
            new ParallelOptions { MaxDegreeOfParallelism = parallelism, CancellationToken = ct },
            async (i, token) => results[i] = await GradeCoreAsync(jobs[i].Submission, jobs[i].Problem, counter, token).ConfigureAwait(false))
            .ConfigureAwait(false);

        return results;
    }

    /// <summary>Chấm một bài làm.</summary>
    public Task<SubmissionResult> GradeAsync(Submission submission, Problem problem,
        IProgress<GradingProgress>? progress = null, CancellationToken ct = default) =>
        GradeCoreAsync(submission, problem, new ProgressCounter(Math.Max(1, problem.Tests.Count), progress), ct);

    private async Task<SubmissionResult> GradeCoreAsync(Submission sub, Problem problem, ProgressCounter counter, CancellationToken ct)
    {
        var result = new SubmissionResult
        {
            Contestant = sub.Contestant,
            ProblemCode = problem.Code,
            SourcePath = sub.SourcePath,
            LanguageId = sub.LanguageId,
            GradedAt = DateTime.Now,
        };
        int unitsBudget = Math.Max(1, problem.Tests.Count);
        int unitsUsed = 0;
        string workDir = Path.Combine(settings.EffectiveTempRoot, Guid.NewGuid().ToString("N"));

        void Report(GradingEventKind kind, string message, string? test = null, Verdict? testVerdict = null) =>
            counter.Progress?.Report(new GradingProgress(kind, message, sub.Contestant, problem.Code, test,
                counter.Done, counter.Total, kind == GradingEventKind.SubmissionDone ? result : null, testVerdict));

        try
        {
            ct.ThrowIfCancellationRequested();
            Report(GradingEventKind.Info, $"Chấm {sub.Contestant} / {problem.Code} ({Path.GetFileName(sub.SourcePath)})");
            await GradeInWorkDirAsync(sub, problem, result, workDir, ct, (test, message) =>
            {
                unitsUsed++;
                counter.Add(1);
                Report(GradingEventKind.Test, message, test.TestName, test.Verdict);
            }, message => Report(GradingEventKind.Compile, message)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Không để lỗi một bài làm ảnh hưởng các bài khác.
            AppLog.Error($"Lỗi khi chấm {sub.Contestant}/{problem.Code}", ex);
            result.Verdict = Verdict.IE;
            result.Message = "Lỗi hệ thống: " + ex.Message;
            Report(GradingEventKind.Error, $"{sub.Contestant} / {problem.Code}: {result.Message}");
        }
        finally
        {
            if (unitsUsed < unitsBudget) counter.Add(unitsBudget - unitsUsed);
            if (!settings.KeepTempDirectories) TryDeleteDirectory(workDir);
        }

        result.MaxScore = problem.MaxScore;
        Report(GradingEventKind.SubmissionDone,
            $"{sub.Contestant} / {problem.Code}: {result.Verdict} – {result.Score:0.##}/{result.MaxScore:0.##} điểm" +
            (settings.KeepTempDirectories ? $" (thư mục tạm: {workDir})" : ""));
        AppLog.Info($"{sub.Contestant}/{problem.Code}: {result.Verdict} {result.Score:0.##}/{result.MaxScore:0.##}");
        return result;
    }

    private async Task GradeInWorkDirAsync(Submission sub, Problem problem, SubmissionResult result, string workDir,
        CancellationToken ct, Action<TestResult, string> onTestDone, Action<string> onCompile)
    {
        // ----- Kiểm tra đầu vào -----
        var lang = settings.FindLanguage(sub.LanguageId) ?? settings.FindLanguageByExtension(Path.GetExtension(sub.SourcePath));
        if (lang is null)
        {
            Fail(result, Verdict.IE, $"Không hỗ trợ ngôn ngữ của file {Path.GetFileName(sub.SourcePath)}");
            return;
        }
        result.LanguageId = lang.Id;
        if (!File.Exists(sub.SourcePath))
        {
            Fail(result, Verdict.IE, $"Không tìm thấy file bài làm {sub.SourcePath}");
            return;
        }
        if (problem.Tests.Count == 0)
        {
            Fail(result, Verdict.IE, $"Bài {problem.Code} chưa có test");
            return;
        }

        // ----- 1. Thư mục làm việc tạm riêng, copy source vào -----
        var buildDir = Path.Combine(workDir, "build");
        var outDir = Path.Combine(workDir, "out");
        Directory.CreateDirectory(buildDir);
        Directory.CreateDirectory(outDir);
        var source = Path.Combine(buildDir, Path.GetFileName(sub.SourcePath));
        File.Copy(sub.SourcePath, source, overwrite: true);

        // ----- 2. Biên dịch -----
        var compiler = CompilerFactory.Create(lang, _runner);
        var compile = await compiler.CompileAsync(source, buildDir, settings.CompileTimeoutMs, ct).ConfigureAwait(false);
        result.CompileMessage = compile.Output;
        if (!compile.Success)
        {
            Fail(result, compile.IsSystemError ? Verdict.IE : Verdict.CE,
                compile.IsSystemError ? compile.Output : "Lỗi biên dịch");
            onCompile($"{sub.Contestant} / {problem.Code}: {(compile.IsSystemError ? "lỗi hệ thống – " + compile.Output : "lỗi biên dịch (CE)")}");
            return;
        }
        if (lang.NeedsCompile) onCompile($"{sub.Contestant} / {problem.Code}: biên dịch xong ({compile.TimeMs} ms)");
        await WarmUpAsync(compiler, source, buildDir, workDir, problem, ct).ConfigureAwait(false);

        // ----- 3. Chạy từng test -----
        var checker = CheckerFactory.Create(problem, _runner, settings.CheckerTimeoutMs);
        var deniedDirs = SandboxDeniedDirectories(problem, sub, outDir);
        for (int i = 0; i < problem.Tests.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var test = problem.Tests[i];
            var tr = await RunTestAsync(problem, test, i, lang, compiler, source, buildDir, workDir, outDir, checker, deniedDirs, ct).ConfigureAwait(false);
            result.Tests.Add(tr);
            onTestDone(tr,
                $"{sub.Contestant} / {problem.Code} / {test.Name}: {tr.Verdict} ({tr.TimeMs} ms, {tr.MemoryMb:0.0} MB)" +
                (tr.Verdict is Verdict.AC ? "" : " – " + tr.Message));
        }

        // ----- Tổng hợp -----
        result.Score = Math.Round(result.Tests.Sum(t => t.Score), 6);
        var firstBad = result.Tests.FirstOrDefault(t => t.Verdict != Verdict.AC);
        result.Verdict = firstBad?.Verdict ?? Verdict.AC;
        result.Message = firstBad is null ? "Đúng tất cả test" : $"{firstBad.TestName}: {firstBad.Message}";
    }

    private async Task<TestResult> RunTestAsync(Problem problem, TestCase test, int index, LanguageConfig lang, ICompiler compiler,
        string source, string buildDir, string workDir, string outDir, IChecker checker, IReadOnlyList<string> deniedDirs, CancellationToken ct)
    {
        var tr = new TestResult { TestName = test.Name, MaxScore = problem.TestMaxScore(index) };
        int timeLimit = test.TimeLimitMs ?? problem.TimeLimitMs;
        int memLimit = test.MemoryLimitMb ?? problem.MemoryLimitMb;

        if (!File.Exists(test.InputPath) || !File.Exists(test.OutputPath))
        {
            tr.Verdict = Verdict.IE;
            tr.Message = "Thiếu file input hoặc đáp án của test";
            return tr;
        }

        // Mỗi test chạy trong thư mục riêng để file của test trước không ảnh hưởng test sau.
        var testDir = Path.Combine(workDir, $"t{index + 1:000}");
        Directory.CreateDirectory(testDir);
        bool fileMode = problem.IoMode == IoMode.File;
        if (fileMode)
            File.Copy(test.InputPath, Path.Combine(testDir, problem.EffectiveInputFileName), overwrite: true);

        var stdoutPath = Path.Combine(outDir, $"t{index + 1:000}.stdout");
        var cmd = compiler.GetRunCommand(source, buildDir, memLimit);
        long outputLimit = settings.OutputLimitMb * 1024L * 1024L;

        var run = await _runner.RunAsync(new RunRequest
        {
            FileName = cmd.FileName,
            Arguments = cmd.Arguments,
            WorkingDirectory = testDir,
            StdinPath = fileMode ? null : test.InputPath,
            StdoutPath = stdoutPath,
            CpuTimeLimitMs = timeLimit,
            // Wall-clock = hệ số × time limit (tối thiểu +1 giây) để bắt chương trình ngủ / chờ input.
            WallTimeLimitMs = (int)Math.Max(timeLimit * settings.WallClockMultiplier, timeLimit + 1000),
            MemoryLimitBytes = (memLimit + lang.MemoryOverheadMb) * 1024L * 1024L,
            MaxProcesses = lang.MaxProcesses,
            OutputLimitBytes = outputLimit,
            ExtraPathDirectories = cmd.ExtraPath,
            Sandbox = settings.UseSandbox,
            SandboxDeniedReadDirectories = deniedDirs,
        }, ct).ConfigureAwait(false);

        tr.TimeMs = run.CpuTimeMs;
        tr.WallTimeMs = run.WallTimeMs;
        tr.MemoryMb = Math.Round(run.PeakMemoryBytes / (1024.0 * 1024.0), 2);
        tr.ExitCode = run.ExitCode;

        // ----- Phân loại theo thứ tự ưu tiên: TLE → MLE → (OLE) → RE → so sánh output -----
        switch (run.Status)
        {
            case RunStatus.Cancelled:
                throw new OperationCanceledException(ct);
            case RunStatus.FailedToStart:
                tr.Verdict = Verdict.IE;
                tr.Message = run.ErrorMessage ?? "Không chạy được chương trình";
                return tr;
            case RunStatus.TimeLimitExceeded:
                tr.Verdict = Verdict.TLE;
                tr.Message = run.WallTimeExceeded
                    ? $"Quá thời gian thực {run.WallTimeMs} ms (chương trình ngủ hoặc chờ input?)"
                    : $"Quá thời gian: CPU > {timeLimit} ms";
                return tr;
            case RunStatus.MemoryLimitExceeded:
                tr.Verdict = Verdict.MLE;
                tr.Message = $"Quá bộ nhớ {memLimit} MB";
                return tr;
            case RunStatus.OutputLimitExceeded:
                tr.Verdict = Verdict.OLE;
                tr.Message = $"Output vượt {settings.OutputLimitMb} MB";
                return tr;
        }

        if (run.ExitCode != 0)
        {
            bool javaOom = run.StderrText.Contains("OutOfMemoryError", StringComparison.Ordinal);
            tr.Verdict = javaOom ? Verdict.MLE : Verdict.RE;
            var stderr = FirstLines(run.StderrText, 3);
            tr.Message = (javaOom ? $"Quá bộ nhớ {memLimit} MB (OutOfMemoryError)" : ExitCodeInfo.Describe(run.ExitCode)) +
                         (run.ErrorMessage is null ? "" : " – " + run.ErrorMessage) +
                         (stderr.Length > 0 ? " – " + stderr : "");
            return tr;
        }

        // ----- So sánh output -----
        string outputPath = stdoutPath;
        if (fileMode)
        {
            var found = FindFileIgnoreCase(testDir, problem.EffectiveOutputFileName);
            if (found is null)
            {
                tr.Verdict = Verdict.WA;
                tr.Message = $"Không tìm thấy file output {problem.EffectiveOutputFileName}";
                return tr;
            }
            if (new FileInfo(found).Length > outputLimit)
            {
                tr.Verdict = Verdict.OLE;
                tr.Message = $"File output vượt {settings.OutputLimitMb} MB";
                return tr;
            }
            outputPath = found;
        }

        tr.OutputPreview = TextFile.ReadPreview(outputPath, PreviewBytes, out bool truncated);
        tr.OutputTruncated = truncated;

        CheckResult check;
        try
        {
            check = await checker.CheckAsync(new CheckerInput(test.InputPath, outputPath, test.OutputPath), ct).ConfigureAwait(false);
        }
        catch (CheckerException ex)
        {
            tr.Verdict = Verdict.IE;
            tr.Message = "Lỗi checker: " + ex.Message;
            return tr;
        }

        double fraction = Math.Clamp(check.Fraction, 0, 1);
        tr.Score = Math.Round(fraction * tr.MaxScore, 6);
        tr.Verdict = fraction >= 1 - 1e-9 ? Verdict.AC : fraction <= 1e-9 ? Verdict.WA : Verdict.PC;
        tr.Message = check.Message;
        tr.FirstDiffLine = check.FirstDiffLine;

        if (!settings.KeepTempDirectories) TryDeleteDirectory(testDir);
        return tr;
    }

    /// <summary>
    /// macOS kiểm tra bảo mật (Gatekeeper / XProtect) mỗi file chạy mới ở lần chạy ĐẦU TIÊN, có thể mất vài giây
    /// khi máy bận – nếu tính vào test đầu sẽ thành TLE oan. Vì vậy chạy thử một lần (stdin rỗng, giới hạn CPU 50 ms,
    /// kết quả bỏ qua) trước khi chạy test thật.
    /// </summary>
    private async Task WarmUpAsync(ICompiler compiler, string source, string buildDir, string workDir, Problem problem, CancellationToken ct)
    {
        if (!OperatingSystem.IsMacOS() || !compiler.Config.RunPath.Contains("{exe}", StringComparison.OrdinalIgnoreCase)) return;
        var cmd = compiler.GetRunCommand(source, buildDir, problem.MemoryLimitMb);
        var dir = Path.Combine(workDir, "warmup");
        Directory.CreateDirectory(dir);
        await _runner.RunAsync(new RunRequest
        {
            FileName = cmd.FileName,
            Arguments = cmd.Arguments,
            WorkingDirectory = dir,
            CpuTimeLimitMs = 50,
            WallTimeLimitMs = 15_000,
            MemoryLimitBytes = (problem.MemoryLimitMb + compiler.Config.MemoryOverheadMb) * 1024L * 1024L,
            MaxProcesses = 1,
            OutputLimitBytes = 1024 * 1024,
            Sandbox = settings.UseSandbox,
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Thư mục cấm đọc khi chạy trong sandbox: thư mục test (đáp án) của bài, thư mục bài làm gốc,
    /// thư mục output của các test khác và các thư mục được bảo vệ của kỳ thi.
    /// </summary>
    private List<string> SandboxDeniedDirectories(Problem problem, Submission sub, string outDir)
    {
        var dirs = new List<string>();
        if (!string.IsNullOrWhiteSpace(problem.TestsDirectory)) dirs.Add(problem.TestsDirectory);
        dirs.AddRange(problem.Tests.SelectMany(t => new[] { t.InputPath, t.OutputPath })
            .Select(Path.GetDirectoryName).OfType<string>()
            .Where(d => dirs.Count == 0 || !d.StartsWith(dirs[0], StringComparison.Ordinal)));
        if (Path.GetDirectoryName(sub.SourcePath) is { } srcDir) dirs.Add(srcDir);
        dirs.Add(outDir);
        dirs.AddRange(_protected);
        return dirs.Distinct().ToList();
    }

    private static void Fail(SubmissionResult result, Verdict verdict, string message)
    {
        result.Verdict = verdict;
        result.Message = message;
        result.Score = 0;
    }

    private static string FirstLines(string text, int count) =>
        string.Join(" | ", text.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(count));

    private static string? FindFileIgnoreCase(string dir, string fileName)
    {
        var exact = Path.Combine(dir, fileName);
        if (File.Exists(exact)) return exact;
        return Directory.EnumerateFiles(dir).FirstOrDefault(f => string.Equals(Path.GetFileName(f), fileName, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Xóa thư mục tạm; thử lại vài lần vì tiến trình vừa bị kill có thể còn giữ file.</summary>
    internal static void TryDeleteDirectory(string dir)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
                return;
            }
            catch (Exception) when (attempt < 4)
            {
                Thread.Sleep(100 * (attempt + 1));
            }
            catch (Exception ex)
            {
                AppLog.Warn($"Không xóa được thư mục tạm {dir}: {ex.Message}");
            }
        }
    }
}

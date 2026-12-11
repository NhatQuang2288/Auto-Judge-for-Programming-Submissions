using System.Globalization;
using AutoJudge.Core.Execution;
using AutoJudge.Core.Models;

namespace AutoJudge.Core.Checking;

/// <summary>
/// (e) Checker tùy chỉnh: chạy <c>checker.exe input output answer</c>.
/// Nếu dòng đầu stdout là số trong [0, 1] thì đó là tỉ lệ điểm (chấm điểm từng phần);
/// ngược lại exit code 0 = đúng, khác 0 = sai. Phần còn lại của stdout/stderr là thông báo.
/// </summary>
public sealed class CustomChecker(string checkerPath, IProcessRunner runner, int timeoutMs = 10_000) : IChecker
{
    public async Task<CheckResult> CheckAsync(CheckerInput input, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(checkerPath))
            throw new CheckerException("Chưa cấu hình đường dẫn checker tùy chỉnh.");
        if (!File.Exists(input.OutputPath))
            return CheckResult.Wrong("Không có output");

        var workDir = Path.GetDirectoryName(input.OutputPath)!;
        var r = await runner.RunAsync(new RunRequest
        {
            FileName = checkerPath,
            Arguments = [input.InputPath, input.OutputPath, input.AnswerPath],
            WorkingDirectory = workDir,
            WallTimeLimitMs = timeoutMs,
            OutputLimitBytes = 1024 * 1024,
        }, ct).ConfigureAwait(false);

        switch (r.Status)
        {
            case RunStatus.FailedToStart:
                throw new CheckerException(r.ErrorMessage ?? "Không chạy được checker");
            case RunStatus.Cancelled:
                throw new OperationCanceledException(ct);
            case RunStatus.TimeLimitExceeded:
                throw new CheckerException($"Checker chạy quá {timeoutMs} ms");
        }

        var lines = r.StdoutText.Replace("\r\n", "\n").Split('\n');
        var first = lines[0].Trim();
        var message = string.Join(" ", lines.Skip(1).Append(r.StderrText).Select(l => l.Trim()).Where(l => l.Length > 0));

        if (double.TryParse(first, NumberStyles.Float, CultureInfo.InvariantCulture, out var score) && score is >= 0 and <= 1)
            return new CheckResult(score, string.IsNullOrEmpty(message) ? $"Checker cho điểm {score:0.###}" : message);

        if (first.Length > 0) message = string.IsNullOrEmpty(message) ? first : first + " " + message;
        return r.ExitCode == 0
            ? CheckResult.Accepted(string.IsNullOrEmpty(message) ? "Đúng" : message)
            : CheckResult.Wrong(string.IsNullOrEmpty(message) ? $"Checker trả exit code {r.ExitCode}" : message);
    }
}

/// <summary>Lỗi của checker (lỗi hệ thống, không phải lỗi thí sinh).</summary>
public sealed class CheckerException(string message) : Exception(message);

/// <summary>Tạo checker theo cấu hình bài.</summary>
public static class CheckerFactory
{
    public static IChecker Create(Problem problem, IProcessRunner runner, int customTimeoutMs = 10_000) => problem.Checker switch
    {
        CheckerKind.Exact => new ExactChecker(),
        CheckerKind.Tokens => new TokenChecker(problem.IgnoreCase),
        CheckerKind.Float => new FloatChecker(problem.FloatEpsilon),
        CheckerKind.Custom => new CustomChecker(problem.CustomCheckerPath, runner, customTimeoutMs),
        _ => new LineChecker(problem.IgnoreCase),
    };

    public static string DisplayName(CheckerKind kind) => kind switch
    {
        CheckerKind.Exact => "Chính xác từng byte",
        CheckerKind.IgnoreTrailingWhitespace => "Bỏ khoảng trắng cuối dòng",
        CheckerKind.Tokens => "So sánh theo token",
        CheckerKind.Float => "Số thực (epsilon)",
        CheckerKind.Custom => "Checker tùy chỉnh",
        _ => kind.ToString(),
    };
}

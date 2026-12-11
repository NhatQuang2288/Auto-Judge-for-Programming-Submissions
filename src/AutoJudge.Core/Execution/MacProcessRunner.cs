using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using AutoJudge.Core.Logging;

namespace AutoJudge.Core.Execution;

/// <summary>
/// Bộ chạy trên macOS: gọi helper <c>nqrun</c> (xem Native/nqrun.c) để giới hạn CPU / wall-clock / bộ nhớ /
/// số tiến trình / kích thước output, đo thời gian CPU và bộ nhớ đỉnh chính xác, và (tùy chọn) chạy trong
/// sandbox của macOS: chặn mạng, chỉ cho ghi trong thư mục test, cấm đọc thư mục đáp án / bài làm.
/// </summary>
[SupportedOSPlatform("macos")]
internal static partial class MacProcessRunner
{
    private const int SIGTERM = 15;

    [LibraryImport("libc", SetLastError = true)]
    private static partial int kill(int pid, int sig);

    [LibraryImport("libc", EntryPoint = "realpath", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr RealPath(string path, IntPtr resolved);

    [LibraryImport("libc")]
    private static partial void free(IntPtr ptr);

    public static async Task<RunResult> RunAsync(RunRequest req, CancellationToken ct)
    {
        var helper = NativeSupport.HelperPath;
        if (helper is null)
        {
            // Không có helper (thiếu Xcode Command Line Tools...) → bộ chạy dự phòng, kém chính xác hơn.
            LogFallbackOnce();
            return await PortableProcessRunner.RunAsync(req, ct).ConfigureAwait(false);
        }

        var exe = ExecutableResolver.Resolve(req.FileName, req.ExtraPathDirectories);
        if (exe is null) return ProcessRunner.FailedToStart(ProcessRunner.NotFoundMessage(req.FileName));

        var tmp = Path.Combine(Path.GetTempPath(), "AutoJudge", "run-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            var resultFile = Path.Combine(tmp, "result.txt");
            var stdoutFile = req.StdoutPath ?? Path.Combine(tmp, "stdout.txt");
            var stderrFile = Path.Combine(tmp, "stderr.txt");

            var psi = new ProcessStartInfo(helper) { UseShellExecute = false, CreateNoWindow = true };
            void Arg(string name, string value) { psi.ArgumentList.Add(name); psi.ArgumentList.Add(value); }
            if (req.CpuTimeLimitMs > 0) Arg("--cpu-ms", req.CpuTimeLimitMs.ToString(CultureInfo.InvariantCulture));
            if (req.WallTimeLimitMs > 0) Arg("--wall-ms", req.WallTimeLimitMs.ToString(CultureInfo.InvariantCulture));
            if (req.MemoryLimitBytes > 0) Arg("--mem", req.MemoryLimitBytes.ToString(CultureInfo.InvariantCulture));
            if (req.MaxProcesses == 1) Arg("--nproc", "1");
            // RLIMIT_FSIZE: 0 = không giới hạn; với stdout giữ trong bộ nhớ thì vẫn chặn ở mức 64 MB.
            long fsize = req.OutputLimitBytes > 0 ? req.OutputLimitBytes : 0;
            if (fsize > 0) Arg("--fsize", fsize.ToString(CultureInfo.InvariantCulture));
            if (req.StdinPath is not null) Arg("--stdin", Path.GetFullPath(req.StdinPath));
            Arg("--stdout", Path.GetFullPath(stdoutFile));
            Arg("--stderr", stderrFile);
            Arg("--cwd", Path.GetFullPath(req.WorkingDirectory));
            Arg("--result", resultFile);
            if (req.Sandbox)
            {
                var profile = Path.Combine(tmp, "sandbox.sb");
                File.WriteAllText(profile, BuildSandboxProfile(req));
                Arg("--sandbox", profile);
            }
            psi.ArgumentList.Add("--");
            psi.ArgumentList.Add(exe);
            foreach (var a in req.Arguments) psi.ArgumentList.Add(a);
            if (req.ExtraPathDirectories.Count > 0)
                psi.Environment["PATH"] = string.Join(Path.PathSeparator, req.ExtraPathDirectories) + Path.PathSeparator + psi.Environment["PATH"];

            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Không chạy được nqrun");
            try
            {
                await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // SIGTERM để helper tự kill cả nhóm tiến trình con rồi ghi kết quả "cancelled".
                kill(proc.Id, SIGTERM);
                try { await proc.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); }
                catch (TimeoutException) { proc.Kill(entireProcessTree: true); }
            }

            var result = ParseResult(resultFile, proc.ExitCode);
            if (req.StdoutPath is null) result.StdoutText = ReadCapped(stdoutFile, (int)Math.Min(int.MaxValue, req.OutputLimitBytes > 0 ? req.OutputLimitBytes : 16 * 1024 * 1024));
            result.StderrText = ReadCapped(stderrFile, req.StderrLimitBytes);
            if (req.Sandbox && result.Status == RunStatus.Exited && result.ExitCode == 65 && result.StderrText.StartsWith("sandbox-exec", StringComparison.Ordinal))
            {
                result.Status = RunStatus.FailedToStart;
                result.ErrorMessage = "Lỗi sandbox: " + result.StderrText.Trim();
            }
            return result;
        }
        finally
        {
            try { Directory.Delete(tmp, recursive: true); } catch { /* bỏ qua */ }
        }
    }

    private static RunResult ParseResult(string file, int helperExit)
    {
        if (!File.Exists(file))
            return ProcessRunner.FailedToStart($"nqrun không trả kết quả (exit code {helperExit})");

        var kv = File.ReadAllLines(file)
            .Select(l => l.Split('=', 2))
            .Where(p => p.Length == 2)
            .ToDictionary(p => p[0], p => p[1]);
        long Num(string key) => kv.TryGetValue(key, out var v) && long.TryParse(v, out var n) ? n : 0;

        var status = kv.GetValueOrDefault("status", "");
        if (status == "start_failed")
            return ProcessRunner.FailedToStart(kv.GetValueOrDefault("error", "Không chạy được chương trình"));

        return new RunResult
        {
            Status = status switch
            {
                "tle" => RunStatus.TimeLimitExceeded,
                "mle" => RunStatus.MemoryLimitExceeded,
                "ole" => RunStatus.OutputLimitExceeded,
                "cancelled" => RunStatus.Cancelled,
                _ => RunStatus.Exited,
            },
            ExitCode = (int)Num("exit_code"),
            CpuTimeMs = Num("cpu_us") / 1000,
            WallTimeMs = Num("wall_us") / 1000,
            PeakMemoryBytes = Num("peak_bytes"),
            WallTimeExceeded = Num("wall_exceeded") == 1,
        };
    }

    private static string ReadCapped(string path, int maxBytes)
    {
        if (!File.Exists(path) || maxBytes <= 0) return "";
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var buf = new byte[(int)Math.Min(fs.Length, maxBytes)];
        fs.ReadExactly(buf);
        return new UTF8Encoding(false, false).GetString(buf);
    }

    /// <summary>
    /// Tạo profile sandbox (ngôn ngữ SBPL của sandbox-exec). Đường dẫn phải là đường dẫn thật
    /// (đã giải symlink, vd /var → /private/var) vì sandbox so khớp theo đường dẫn thật.
    /// </summary>
    internal static string BuildSandboxProfile(RunRequest req)
    {
        var sb = new StringBuilder();
        sb.AppendLine("(version 1)");
        sb.AppendLine("(allow default)");
        sb.AppendLine("(deny network*)");                       // chặn mạng
        if (req.MaxProcesses == 1) sb.AppendLine("(deny process-fork)"); // chặn tạo tiến trình con
        sb.AppendLine("(deny file-write*)");                    // cấm ghi mọi nơi...
        sb.Append("(allow file-write* (literal \"/dev/null\") (literal \"/dev/zero\") (regex #\"^/dev/fd/\")");
        foreach (var dir in req.SandboxWritableDirectories.Append(req.WorkingDirectory).Select(Real).Distinct())
            sb.Append($" (subpath \"{Escape(dir)}\")");         // ...trừ thư mục test
        sb.AppendLine(")");

        var writable = req.SandboxWritableDirectories.Append(req.WorkingDirectory).Select(Real).ToList();
        var denied = req.SandboxDeniedReadDirectories
            .Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d))
            .Select(Real)
            .Distinct()
            // Không cấm thư mục chứa chính thư mục làm việc (vd thư mục tạm nằm bên trong).
            .Where(d => !writable.Any(w => IsSameOrInside(w, d)))
            .ToList();
        if (denied.Count > 0)
        {
            sb.Append("(deny file-read*");
            foreach (var d in denied) sb.Append($" (subpath \"{Escape(d)}\")");
            sb.AppendLine(")");
        }
        return sb.ToString();
    }

    private static bool IsSameOrInside(string path, string dir) =>
        path.Equals(dir, StringComparison.Ordinal) || path.StartsWith(dir.TrimEnd('/') + "/", StringComparison.Ordinal);

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    /// <summary>Đường dẫn thật (realpath của libc); lỗi thì trả về đường dẫn đầy đủ thường.</summary>
    internal static string Real(string path)
    {
        var full = Path.GetFullPath(path);
        var p = RealPath(full, IntPtr.Zero);
        if (p == IntPtr.Zero) return full.TrimEnd('/');
        try { return (Marshal.PtrToStringUTF8(p) ?? full).TrimEnd('/'); }
        finally { free(p); }
    }

    internal static void LogFallbackOnce()
    {
        if (Interlocked.Exchange(ref _fallbackLogged, 1) == 0)
            AppLog.Warn("Dùng bộ chạy dự phòng vì không có nqrun: " + NativeSupport.HelperError);
    }

    private static int _fallbackLogged;
}

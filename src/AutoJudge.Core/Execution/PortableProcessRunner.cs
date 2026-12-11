using System.ComponentModel;
using System.Diagnostics;

namespace AutoJudge.Core.Execution;

/// <summary>
/// Bộ chạy dự phòng cho hệ điều hành không phải Windows (phục vụ phát triển và unit test):
/// lấy mẫu thời gian CPU và bộ nhớ (working set) định kỳ, vượt giới hạn thì kill cả cây tiến trình.
/// KHÔNG chặn được tiến trình con và kém chính xác hơn Job Object – không dùng để chấm thi thật.
/// </summary>
internal static class PortableProcessRunner
{
    public static async Task<RunResult> RunAsync(RunRequest req, CancellationToken ct)
    {
        var exe = ExecutableResolver.Resolve(req.FileName, req.ExtraPathDirectories);
        if (exe is null) return ProcessRunner.FailedToStart(ProcessRunner.NotFoundMessage(req.FileName));

        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = req.WorkingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in req.Arguments) psi.ArgumentList.Add(a);
        if (req.ExtraPathDirectories.Count > 0)
            psi.Environment["PATH"] = string.Join(Path.PathSeparator, req.ExtraPathDirectories) + Path.PathSeparator + psi.Environment["PATH"];

        using var proc = new Process { StartInfo = psi };
        try
        {
            proc.Start();
        }
        catch (Win32Exception ex)
        {
            return ProcessRunner.FailedToStart($"Không khởi động được '{exe}': {ex.Message}");
        }

        var sw = Stopwatch.StartNew();
        bool outputExceeded = false;

        // stdin: bơm file input rồi đóng.
        var stdinTask = Task.Run(async () =>
        {
            try
            {
                if (req.StdinPath is not null)
                {
                    await using var fs = File.OpenRead(req.StdinPath);
                    await fs.CopyToAsync(proc.StandardInput.BaseStream);
                }
            }
            catch (IOException) { /* chương trình không đọc hết input */ }
            catch (InvalidOperationException) { }
            finally
            {
                try { proc.StandardInput.Close(); } catch { /* bỏ qua */ }
            }
        });

        Stream stdoutSink = req.StdoutPath is null
            ? new MemoryStream()
            : new FileStream(req.StdoutPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        var stderrSink = new MemoryStream();
        var stdoutPump = new StreamPump(proc.StandardOutput.BaseStream, stdoutSink, req.OutputLimitBytes, true,
            () => { outputExceeded = true; TryKill(proc); });
        var stderrPump = new StreamPump(proc.StandardError.BaseStream, stderrSink, req.StderrLimitBytes, false, null);
        var pumps = new[] { stdoutPump.StartAsync(), stderrPump.StartAsync() };

        bool cpuExceeded = false, wallExceeded = false, memExceeded = false, cancelled = false;
        long cpuMs = 0, peak = 0;

        while (!proc.HasExited)
        {
            Sample(proc, ref cpuMs, ref peak);
            if (req.CpuTimeLimitMs > 0 && cpuMs > req.CpuTimeLimitMs) { cpuExceeded = true; break; }
            if (req.WallTimeLimitMs > 0 && sw.ElapsedMilliseconds > req.WallTimeLimitMs) { wallExceeded = true; break; }
            if (req.MemoryLimitBytes > 0 && peak > req.MemoryLimitBytes) { memExceeded = true; break; }
            if (outputExceeded) break;
            if (ct.IsCancellationRequested) { cancelled = true; break; }
            try { await Task.Delay(ProcessRunner.PollIntervalMs, CancellationToken.None); } catch { /* bỏ qua */ }
        }

        TryKill(proc);
        try { await proc.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)); } catch { /* bỏ qua */ }
        sw.Stop();
        Sample(proc, ref cpuMs, ref peak);
        try { await Task.WhenAll(pumps).WaitAsync(TimeSpan.FromSeconds(5)); } catch { /* bỏ qua */ }
        try { await stdinTask.WaitAsync(TimeSpan.FromSeconds(1)); } catch { /* bỏ qua */ }

        if (req.CpuTimeLimitMs > 0 && cpuMs > req.CpuTimeLimitMs) cpuExceeded = true;

        var result = new RunResult
        {
            ExitCode = SafeExitCode(proc),
            CpuTimeMs = cpuMs,
            WallTimeMs = sw.ElapsedMilliseconds,
            PeakMemoryBytes = peak,
            WallTimeExceeded = wallExceeded,
            StderrText = StreamPump.DecodeMemory(stderrSink),
        };
        result.Status = cancelled ? RunStatus.Cancelled
            : cpuExceeded || wallExceeded ? RunStatus.TimeLimitExceeded
            : memExceeded ? RunStatus.MemoryLimitExceeded
            : outputExceeded ? RunStatus.OutputLimitExceeded
            : RunStatus.Exited;
        if (stdoutSink is MemoryStream ms) result.StdoutText = StreamPump.DecodeMemory(ms);
        stdoutSink.Dispose();
        return result;
    }

    private static void Sample(Process proc, ref long cpuMs, ref long peak)
    {
        try
        {
            proc.Refresh();
            cpuMs = Math.Max(cpuMs, (long)proc.TotalProcessorTime.TotalMilliseconds);
            peak = Math.Max(peak, proc.WorkingSet64);
        }
        catch
        {
            // Tiến trình đã thoát – giữ giá trị đo cuối cùng.
        }
    }

    private static void TryKill(Process proc)
    {
        try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { /* bỏ qua */ }
    }

    private static int SafeExitCode(Process proc)
    {
        try { return proc.ExitCode; } catch { return -1; }
    }
}

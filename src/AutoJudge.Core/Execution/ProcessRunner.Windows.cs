using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using static AutoJudge.Core.Execution.NativeMethods;

namespace AutoJudge.Core.Execution;

public sealed partial class ProcessRunner
{
    /// <summary>Mã thoát gán cho tiến trình khi app chấm chủ động kill job.</summary>
    private const uint KilledExitCode = 0xC000013A;

    private static int _errorModeSet;

    /// <summary>
    /// Quy trình chạy trên Windows:
    ///  1. Tạo Job Object mới với giới hạn bộ nhớ, số tiến trình, KILL_ON_JOB_CLOSE, DIE_ON_UNHANDLED_EXCEPTION.
    ///  2. Gắn job với một IO Completion Port để nhận thông báo "vượt bộ nhớ".
    ///  3. CreateProcess với CREATE_SUSPENDED → AssignProcessToJobObject → ResumeThread,
    ///     nhờ vậy tiến trình không chạy được lệnh nào khi chưa nằm trong job.
    ///  4. Vòng lặp: chờ tiến trình, lấy thời gian CPU (user + kernel) của job, kiểm tra
    ///     CPU limit, wall-clock limit, output limit, yêu cầu hủy → vượt thì TerminateJobObject.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static RunResult RunWithJobObject(RunRequest req, CancellationToken ct)
    {
        EnsureErrorMode();

        var exe = ExecutableResolver.Resolve(req.FileName, req.ExtraPathDirectories);
        if (exe is null) return FailedToStart(NotFoundMessage(req.FileName));

        using var job = CreateJob(req);
        IntPtr port = CreateIoCompletionPort(INVALID_HANDLE_VALUE, IntPtr.Zero, UIntPtr.Zero, 1);
        if (port == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateIoCompletionPort thất bại");

        try
        {
            var assoc = new JOBOBJECT_ASSOCIATE_COMPLETION_PORT { CompletionKey = IntPtr.Zero, CompletionPort = port };
            if (!SetInformationJobObject(job, JobObjectAssociateCompletionPortInformation, ref assoc, Marshal.SizeOf<JOBOBJECT_ASSOCIATE_COMPLETION_PORT>()))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Không gắn được completion port vào job");

            return RunInJob(req, exe, job, port, ct);
        }
        finally
        {
            CloseHandle(port);
        }
    }

    [SupportedOSPlatform("windows")]
    private static RunResult RunInJob(RunRequest req, string exe, SafeJobHandle job, IntPtr port, CancellationToken ct)
    {
        var result = new RunResult();

        // ----- Chuẩn bị stdin (file input hoặc NUL) và pipe cho stdout/stderr -----
        SafeFileHandle stdinHandle;
        try
        {
            stdinHandle = OpenInheritableForRead(req.StdinPath ?? "NUL");
        }
        catch (Exception ex)
        {
            return FailedToStart($"Không mở được file input: {ex.Message}");
        }

        CreateInheritablePipe(out var stdoutRead, out var stdoutWrite);
        CreateInheritablePipe(out var stderrRead, out var stderrWrite);

        PROCESS_INFORMATION pi;
        using (stdinHandle)
        using (stdoutWrite)
        using (stderrWrite)
        {
            var commandLine = CommandLine.Join([exe, .. req.Arguments]);
            var env = BuildEnvironmentBlock(req.ExtraPathDirectories);
            if (!TryCreateSuspendedProcess(exe, commandLine, env, req.WorkingDirectory,
                    [stdinHandle.DangerousGetHandle(), stdoutWrite.DangerousGetHandle(), stderrWrite.DangerousGetHandle()],
                    out pi, out var error))
            {
                stdoutRead.Dispose();
                stderrRead.Dispose();
                return FailedToStart($"Không khởi động được '{exe}': {error}");
            }
            // Ra khỏi khối using: đóng đầu ghi của pipe phía app, để khi tiến trình kết thúc thì đầu đọc nhận EOF.
        }

        try
        {
            // ----- Gán tiến trình (đang suspended) vào job TRƯỚC khi cho chạy -----
            if (!AssignProcessToJobObject(job, pi.hProcess))
            {
                int err = Marshal.GetLastWin32Error();
                TerminateProcess(pi.hProcess, 1);
                CloseHandle(pi.hThread);
                stdoutRead.Dispose();
                stderrRead.Dispose();
                return FailedToStart($"AssignProcessToJobObject thất bại: {new Win32Exception(err).Message}");
            }

            // ----- Đọc stdout/stderr bất đồng bộ để tránh deadlock khi pipe đầy -----
            bool outputExceeded = false;
            Stream stdoutSink = req.StdoutPath is null
                ? new MemoryStream()
                : new FileStream(req.StdoutPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
            var stderrSink = new MemoryStream();
            using var stdoutStream = new FileStream(stdoutRead, FileAccess.Read, 1, isAsync: false);
            using var stderrStream = new FileStream(stderrRead, FileAccess.Read, 1, isAsync: false);
            var stdoutPump = new StreamPump(stdoutStream, stdoutSink, req.OutputLimitBytes, stopOnLimit: true,
                onLimit: () => { outputExceeded = true; TerminateJobObject(job, KilledExitCode); });
            var stderrPump = new StreamPump(stderrStream, stderrSink, req.StderrLimitBytes, stopOnLimit: false, onLimit: null);
            var pumpTasks = new[] { stdoutPump.StartAsync(), stderrPump.StartAsync() };

            // ----- Cho tiến trình chạy -----
            var sw = Stopwatch.StartNew();
            ResumeThread(pi.hThread);
            CloseHandle(pi.hThread);

            bool cpuExceeded = false, wallExceeded = false, cancelled = false;
            bool memoryLimitHit = false, processLimitHit = false;
            long cpuLimitTicks = req.CpuTimeLimitMs * 10_000L;

            while (true)
            {
                uint wait = WaitForSingleObject(pi.hProcess, PollIntervalMs);
                DrainJobMessages(port, ref memoryLimitHit, ref processLimitHit);
                if (wait == WAIT_OBJECT_0) break;

                long cpu = QueryCpuTicks(job);
                if (cpuLimitTicks > 0 && cpu > cpuLimitTicks) { cpuExceeded = true; break; }
                if (req.WallTimeLimitMs > 0 && sw.ElapsedMilliseconds > req.WallTimeLimitMs) { wallExceeded = true; break; }
                if (outputExceeded) break;
                if (ct.IsCancellationRequested) { cancelled = true; break; }
            }

            // Kill mọi tiến trình còn sót trong job (kể cả khi tiến trình chính đã thoát).
            TerminateJobObject(job, KilledExitCode);
            WaitForSingleObject(pi.hProcess, 5000);
            sw.Stop();

            // Chờ đọc hết pipe (tối đa vài giây – phòng trường hợp handle bị kế thừa lạc).
            Task.WaitAll(pumpTasks, TimeSpan.FromSeconds(5));
            DrainJobMessages(port, ref memoryLimitHit, ref processLimitHit);

            GetExitCodeProcess(pi.hProcess, out uint exitCode);
            long cpuTicks = QueryCpuTicks(job);
            QueryInformationJobObject(job, JobObjectExtendedLimitInformation, out JOBOBJECT_EXTENDED_LIMIT_INFORMATION ext,
                Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>(), IntPtr.Zero);

            result.ExitCode = unchecked((int)exitCode);
            result.CpuTimeMs = cpuTicks / 10_000;
            result.WallTimeMs = sw.ElapsedMilliseconds;
            result.PeakMemoryBytes = (long)ext.PeakProcessMemoryUsed.ToUInt64();
            result.WallTimeExceeded = wallExceeded;
            if (cpuLimitTicks > 0 && cpuTicks > cpuLimitTicks) cpuExceeded = true;

            // Lưu ý: giới hạn bộ nhớ của Job Object làm lệnh cấp phát THẤT BẠI chứ không giết tiến trình,
            // nên MLE được xác định bằng thông báo JOB_OBJECT_MSG_PROCESS_MEMORY_LIMIT hoặc so bộ nhớ đỉnh với giới hạn.
            bool memoryExceeded = memoryLimitHit ||
                                  (req.MemoryLimitBytes > 0 && result.PeakMemoryBytes > req.MemoryLimitBytes);

            // Thứ tự ưu tiên: hủy → TLE → MLE → OLE → (exit code do GradingService phân loại RE).
            result.Status = cancelled ? RunStatus.Cancelled
                : cpuExceeded || wallExceeded ? RunStatus.TimeLimitExceeded
                : memoryExceeded ? RunStatus.MemoryLimitExceeded
                : outputExceeded ? RunStatus.OutputLimitExceeded
                : RunStatus.Exited;

            result.StderrText = StreamPump.DecodeMemory(stderrSink);
            if (stdoutSink is MemoryStream ms) result.StdoutText = StreamPump.DecodeMemory(ms);
            stdoutSink.Dispose();

            if (processLimitHit)
                result.ErrorMessage = "Chương trình cố tạo tiến trình con (bị chặn).";
            return result;
        }
        finally
        {
            CloseHandle(pi.hProcess);
        }
    }

    /// <summary>Tạo Job Object và đặt các giới hạn.</summary>
    [SupportedOSPlatform("windows")]
    private static SafeJobHandle CreateJob(RunRequest req)
    {
        var job = CreateJobObjectW(IntPtr.Zero, null);
        if (job.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateJobObject thất bại");

        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        // Luôn bật: đóng handle job → kill hết; ngoại lệ không xử lý → chết ngay, không hiện hộp thoại lỗi.
        info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE | JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION;

        if (req.MaxProcesses > 0)
        {
            // ActiveProcessLimit = 1: chặn fork / tạo tiến trình con (Java cần nới lỏng).
            info.BasicLimitInformation.LimitFlags |= JOB_OBJECT_LIMIT_ACTIVE_PROCESS;
            info.BasicLimitInformation.ActiveProcessLimit = (uint)req.MaxProcesses;
        }
        if (req.MemoryLimitBytes > 0)
        {
            // Giới hạn bộ nhớ commit của mỗi tiến trình.
            info.BasicLimitInformation.LimitFlags |= JOB_OBJECT_LIMIT_PROCESS_MEMORY;
            info.ProcessMemoryLimit = (UIntPtr)(ulong)req.MemoryLimitBytes;
        }
        if (req.CpuTimeLimitMs > 0)
        {
            // Chốt chặn phía kernel cho thời gian CPU user (dư 0.5s); vòng lặp polling vẫn là cơ chế chính.
            info.BasicLimitInformation.LimitFlags |= JOB_OBJECT_LIMIT_JOB_TIME;
            info.BasicLimitInformation.PerJobUserTimeLimit = (req.CpuTimeLimitMs + 500L) * 10_000L;
        }

        if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref info, Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>()))
        {
            int err = Marshal.GetLastWin32Error();
            job.Dispose();
            throw new Win32Exception(err, "SetInformationJobObject thất bại");
        }
        return job;
    }

    /// <summary>Tổng thời gian CPU (user + kernel) của mọi tiến trình trong job, đơn vị 100ns.</summary>
    [SupportedOSPlatform("windows")]
    private static long QueryCpuTicks(SafeJobHandle job)
    {
        if (!QueryInformationJobObject(job, JobObjectBasicAccountingInformation, out JOBOBJECT_BASIC_ACCOUNTING_INFORMATION acc,
                Marshal.SizeOf<JOBOBJECT_BASIC_ACCOUNTING_INFORMATION>(), IntPtr.Zero))
            return 0;
        return acc.TotalUserTime + acc.TotalKernelTime;
    }

    /// <summary>Đọc (không chờ) các thông báo job gửi về completion port.</summary>
    [SupportedOSPlatform("windows")]
    private static void DrainJobMessages(IntPtr port, ref bool memoryLimitHit, ref bool processLimitHit)
    {
        while (GetQueuedCompletionStatus(port, out uint message, out _, out _, 0))
        {
            if (message is JOB_OBJECT_MSG_PROCESS_MEMORY_LIMIT or JOB_OBJECT_MSG_JOB_MEMORY_LIMIT) memoryLimitHit = true;
            else if (message == JOB_OBJECT_MSG_ACTIVE_PROCESS_LIMIT) processLimitHit = true;
        }
    }

    /// <summary>
    /// CreateProcess ở trạng thái suspended. Dùng PROC_THREAD_ATTRIBUTE_HANDLE_LIST để tiến trình con
    /// CHỈ kế thừa đúng 3 handle stdin/stdout/stderr – tránh rò handle giữa các luồng chấm song song
    /// (nếu rò, đầu đọc pipe không nhận được EOF).
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static unsafe bool TryCreateSuspendedProcess(string exe, string commandLine, string? environment, string workingDir,
        IntPtr[] inheritHandles, out PROCESS_INFORMATION pi, out string error)
    {
        pi = default;
        error = "";
        IntPtr size = IntPtr.Zero;
        InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
        IntPtr attrList = Marshal.AllocHGlobal(size);
        IntPtr handleArray = Marshal.AllocHGlobal(IntPtr.Size * inheritHandles.Length);
        bool attrInitialized = false;
        try
        {
            if (!InitializeProcThreadAttributeList(attrList, 1, 0, ref size))
            {
                error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
                return false;
            }
            attrInitialized = true;
            for (int i = 0; i < inheritHandles.Length; i++)
                Marshal.WriteIntPtr(handleArray, i * IntPtr.Size, inheritHandles[i]);
            if (!UpdateProcThreadAttribute(attrList, 0, PROC_THREAD_ATTRIBUTE_HANDLE_LIST, handleArray,
                    IntPtr.Size * inheritHandles.Length, IntPtr.Zero, IntPtr.Zero))
            {
                error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
                return false;
            }

            var si = new STARTUPINFOEX();
            si.StartupInfo.cb = Marshal.SizeOf<STARTUPINFOEX>();
            si.StartupInfo.dwFlags = STARTF_USESTDHANDLES;
            si.StartupInfo.hStdInput = inheritHandles[0];
            si.StartupInfo.hStdOutput = inheritHandles[1];
            si.StartupInfo.hStdError = inheritHandles[2];
            si.lpAttributeList = attrList;

            uint flags = CREATE_SUSPENDED | CREATE_NO_WINDOW | EXTENDED_STARTUPINFO_PRESENT;
            if (environment is not null) flags |= CREATE_UNICODE_ENVIRONMENT;

            // lpCommandLine phải là bộ đệm ghi được, kết thúc bằng \0.
            var cmd = (commandLine + "\0").ToCharArray();
            fixed (char* pCmd = cmd)
            fixed (char* pEnv = environment)
            {
                if (!CreateProcessW(exe, pCmd, IntPtr.Zero, IntPtr.Zero, true, flags,
                        environment is null ? null : pEnv, workingDir, ref si, out pi))
                {
                    error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
                    return false;
                }
            }
            return true;
        }
        finally
        {
            if (attrInitialized) DeleteProcThreadAttributeList(attrList);
            Marshal.FreeHGlobal(attrList);
            Marshal.FreeHGlobal(handleArray);
        }
    }

    /// <summary>Tạo pipe: đầu ghi được kế thừa (cho tiến trình con), đầu đọc thì không.</summary>
    [SupportedOSPlatform("windows")]
    private static void CreateInheritablePipe(out SafeFileHandle read, out SafeFileHandle write)
    {
        var sa = new SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(), bInheritHandle = 1 };
        if (!CreatePipe(out read, out write, ref sa, 64 * 1024))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "CreatePipe thất bại");
        SetHandleInformation(read, HANDLE_FLAG_INHERIT, 0);
    }

    [SupportedOSPlatform("windows")]
    private static SafeFileHandle OpenInheritableForRead(string path)
    {
        var sa = new SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(), bInheritHandle = 1 };
        var h = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, ref sa, OPEN_EXISTING, 0, IntPtr.Zero);
        if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        return h;
    }

    /// <summary>Tạo khối biến môi trường (Unicode) với PATH được bổ sung; null = kế thừa nguyên vẹn.</summary>
    private static string? BuildEnvironmentBlock(IReadOnlyList<string> extraPath)
    {
        if (extraPath.Count == 0) return null;
        var env = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables())
            env[(string)e.Key] = (string?)e.Value ?? "";
        env.TryGetValue("PATH", out var oldPath);
        env["PATH"] = string.Join(Path.PathSeparator, extraPath) + Path.PathSeparator + oldPath;
        return string.Concat(env.Select(kv => kv.Key + "=" + kv.Value + "\0")) + "\0";
    }

    /// <summary>Tắt hộp thoại lỗi của Windows; tiến trình con kế thừa chế độ này.</summary>
    [SupportedOSPlatform("windows")]
    private static void EnsureErrorMode()
    {
        if (Interlocked.Exchange(ref _errorModeSet, 1) == 0)
            SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX | SEM_NOOPENFILEERRORBOX);
    }
}

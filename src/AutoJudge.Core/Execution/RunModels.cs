namespace AutoJudge.Core.Execution;

/// <summary>Yêu cầu chạy một tiến trình với giới hạn tài nguyên.</summary>
public sealed class RunRequest
{
    /// <summary>Chương trình (đường dẫn hoặc tên tìm trong PATH).</summary>
    public required string FileName { get; init; }
    public IReadOnlyList<string> Arguments { get; init; } = [];
    public required string WorkingDirectory { get; init; }

    /// <summary>File dùng làm stdin; null = stdin rỗng.</summary>
    public string? StdinPath { get; init; }

    /// <summary>File nhận stdout; null = giữ stdout trong bộ nhớ (<see cref="RunResult.StdoutText"/>).</summary>
    public string? StdoutPath { get; init; }

    /// <summary>Giới hạn thời gian CPU (ms); 0 = không giới hạn.</summary>
    public int CpuTimeLimitMs { get; init; }

    /// <summary>Giới hạn thời gian thực (ms); 0 = không giới hạn.</summary>
    public int WallTimeLimitMs { get; init; }

    /// <summary>Giới hạn bộ nhớ (byte); 0 = không giới hạn.</summary>
    public long MemoryLimitBytes { get; init; }

    /// <summary>Số tiến trình tối đa trong job; 0 = không giới hạn, 1 = chặn tạo tiến trình con.</summary>
    public int MaxProcesses { get; init; }

    /// <summary>Giới hạn tổng số byte stdout; 0 = không giới hạn.</summary>
    public long OutputLimitBytes { get; init; }

    /// <summary>Giới hạn số byte stderr giữ lại.</summary>
    public int StderrLimitBytes { get; init; } = 64 * 1024;

    /// <summary>Các thư mục thêm vào đầu biến PATH (vd thư mục bin của MinGW).</summary>
    public IReadOnlyList<string> ExtraPathDirectories { get; init; } = [];

    /// <summary>
    /// macOS: chạy trong sandbox – chặn mạng, chỉ cho ghi trong thư mục làm việc và
    /// <see cref="SandboxWritableDirectories"/>, cấm đọc <see cref="SandboxDeniedReadDirectories"/>.
    /// (Windows: Job Object không cô lập file/mạng nên tùy chọn này bị bỏ qua.)
    /// </summary>
    public bool Sandbox { get; init; }
    public IReadOnlyList<string> SandboxWritableDirectories { get; init; } = [];
    public IReadOnlyList<string> SandboxDeniedReadDirectories { get; init; } = [];
}

public enum RunStatus
{
    /// <summary>Chạy xong (exit code có thể khác 0).</summary>
    Exited,
    TimeLimitExceeded,
    MemoryLimitExceeded,
    OutputLimitExceeded,
    /// <summary>Bị hủy bởi người dùng.</summary>
    Cancelled,
    /// <summary>Không khởi động được (không tìm thấy file...).</summary>
    FailedToStart,
}

/// <summary>Kết quả chạy tiến trình.</summary>
public sealed class RunResult
{
    public RunStatus Status { get; set; }
    public int ExitCode { get; set; }

    /// <summary>Thời gian CPU user + kernel (ms).</summary>
    public long CpuTimeMs { get; set; }

    /// <summary>Thời gian thực (ms).</summary>
    public long WallTimeMs { get; set; }

    /// <summary>Bộ nhớ đỉnh (byte).</summary>
    public long PeakMemoryBytes { get; set; }

    /// <summary>True nếu vượt TLE theo wall-clock (chương trình ngủ / chờ input).</summary>
    public bool WallTimeExceeded { get; set; }

    /// <summary>stdout khi không chỉ định <see cref="RunRequest.StdoutPath"/>.</summary>
    public string StdoutText { get; set; } = "";
    public string StderrText { get; set; } = "";
    public string? ErrorMessage { get; set; }

    public bool Succeeded => Status == RunStatus.Exited && ExitCode == 0;
}

/// <summary>Trừu tượng hóa việc chạy tiến trình (để test / thay thế).</summary>
public interface IProcessRunner
{
    Task<RunResult> RunAsync(RunRequest request, CancellationToken cancellationToken = default);
}

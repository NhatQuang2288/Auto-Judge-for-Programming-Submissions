using System.Text;

namespace AutoJudge.Core.Execution;

/// <summary>
/// Chạy tiến trình với giới hạn thời gian / bộ nhớ / số tiến trình / kích thước output.
/// macOS: helper nqrun + sandbox (xem <see cref="MacProcessRunner"/>).
/// Windows: Job Object (xem ProcessRunner.Windows.cs).
/// Hệ điều hành khác: bộ chạy dự phòng (<see cref="PortableProcessRunner"/>), chỉ để phát triển.
/// </summary>
public sealed partial class ProcessRunner : IProcessRunner
{
    public static readonly ProcessRunner Instance = new();

    /// <summary>Chu kỳ lấy mẫu CPU / kiểm tra giới hạn (ms).</summary>
    internal const int PollIntervalMs = 10;

    public Task<RunResult> RunAsync(RunRequest request, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(request.WorkingDirectory);
        if (OperatingSystem.IsWindows())
        {
            // Vòng chờ dùng WaitForSingleObject nên chạy trên luồng riêng để không chiếm thread pool.
            return Task.Factory.StartNew(
                () => OperatingSystem.IsWindows()
                    ? RunWithJobObject(request, cancellationToken)
                    : throw new PlatformNotSupportedException(),
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
        }
        if (OperatingSystem.IsMacOS())
            return MacProcessRunner.RunAsync(request, cancellationToken);
        return PortableProcessRunner.RunAsync(request, cancellationToken);
    }

    /// <summary>Mô tả cơ chế cô lập đang dùng (hiển thị trên giao diện).</summary>
    public static string Mechanism =>
        OperatingSystem.IsWindows() ? "Windows Job Object"
        : OperatingSystem.IsMacOS() && NativeSupport.HelperPath is not null ? "nqrun (rlimit + sandbox macOS)"
        : "bộ chạy dự phòng (kém chính xác" + (NativeSupport.HelperError is { } e ? ": " + e : "") + ")";

    internal static RunResult FailedToStart(string message) => new()
    {
        Status = RunStatus.FailedToStart,
        ExitCode = -1,
        ErrorMessage = message,
    };

    internal static string NotFoundMessage(string fileName) =>
        $"Không tìm thấy chương trình '{fileName}'. Hãy kiểm tra đường dẫn trong tab Cài đặt hoặc biến PATH.";
}

/// <summary>Bơm dữ liệu từ pipe sang đích với giới hạn kích thước (tránh deadlock pipe và output vô hạn).</summary>
internal sealed class StreamPump
{
    private readonly Stream _source;
    private readonly Stream? _sink;
    private readonly long _limit;
    private readonly bool _stopOnLimit;
    private readonly Action? _onLimit;

    public long TotalBytes { get; private set; }
    public bool LimitExceeded { get; private set; }

    /// <param name="sink">Nơi ghi dữ liệu (null = bỏ đi).</param>
    /// <param name="limit">Số byte tối đa ghi vào sink (0 = không giới hạn).</param>
    /// <param name="stopOnLimit">True: dừng đọc khi vượt (dùng cho stdout → OLE). False: tiếp tục đọc nhưng bỏ phần thừa.</param>
    public StreamPump(Stream source, Stream? sink, long limit, bool stopOnLimit, Action? onLimit)
    {
        _source = source;
        _sink = sink;
        _limit = limit;
        _stopOnLimit = stopOnLimit;
        _onLimit = onLimit;
    }

    public Task StartAsync() => Task.Factory.StartNew(Run, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private void Run()
    {
        var buffer = new byte[64 * 1024];
        try
        {
            int n;
            while ((n = _source.Read(buffer, 0, buffer.Length)) > 0)
            {
                long before = TotalBytes;
                TotalBytes += n;
                if (_limit > 0 && TotalBytes > _limit)
                {
                    int keep = (int)Math.Max(0, _limit - before);
                    if (keep > 0) _sink?.Write(buffer, 0, keep);
                    if (!LimitExceeded)
                    {
                        LimitExceeded = true;
                        _onLimit?.Invoke();
                    }
                    if (_stopOnLimit) break;
                    continue;
                }
                _sink?.Write(buffer, 0, n);
            }
        }
        catch (IOException)
        {
            // Pipe bị đóng do tiến trình bị kill – bình thường.
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            try { _sink?.Flush(); } catch { /* bỏ qua */ }
        }
    }

    public static string DecodeMemory(MemoryStream ms) => TextDecode(ms.GetBuffer().AsSpan(0, (int)ms.Length));

    private static string TextDecode(ReadOnlySpan<byte> bytes) =>
        new UTF8Encoding(false, false).GetString(bytes);
}

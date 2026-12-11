namespace AutoJudge.Core.Execution;

/// <summary>Mô tả mã thoát (NTSTATUS trên Windows, tín hiệu trên Unix) bằng tiếng Việt.</summary>
public static class ExitCodeInfo
{
    private static readonly Dictionary<uint, string> NtStatus = new()
    {
        [0xC0000005] = "truy cập bộ nhớ không hợp lệ (access violation)",
        [0xC0000094] = "chia số nguyên cho 0",
        [0xC0000095] = "tràn số nguyên",
        [0xC000008C] = "truy cập ngoài mảng",
        [0xC000008E] = "chia số thực cho 0",
        [0xC0000090] = "lỗi phép toán số thực",
        [0xC00000FD] = "tràn stack (stack overflow)",
        [0xC0000409] = "stack buffer overrun / chương trình tự hủy (abort)",
        [0xC0000017] = "không đủ bộ nhớ",
        [0xC000001D] = "lệnh máy không hợp lệ",
        [0xC0000135] = "thiếu file DLL",
        [0xC0000142] = "khởi tạo DLL thất bại",
        [0xC000013A] = "bị dừng bằng Ctrl+C",
        [0xE06D7363] = "ngoại lệ C++ không được bắt",
        [3] = "abort() – thường do ngoại lệ không được bắt hoặc assert",
        [1816] = "bị hệ thống dừng do vượt giới hạn thời gian của job",
    };

    private static readonly Dictionary<int, string> UnixSignals = new()
    {
        [4] = "SIGILL – lệnh không hợp lệ",
        [6] = "SIGABRT – abort()",
        [7] = "SIGBUS – lỗi bus",
        [8] = "SIGFPE – lỗi số học (chia cho 0)",
        [9] = "SIGKILL – bị kill",
        [10] = "SIGBUS – lỗi bus",
        [11] = "SIGSEGV – truy cập bộ nhớ không hợp lệ",
        [24] = "SIGXCPU – vượt giới hạn CPU",
    };

    public static string Describe(int exitCode)
    {
        if (OperatingSystem.IsWindows())
        {
            var code = unchecked((uint)exitCode);
            var hex = exitCode < 0 || exitCode > 0xFFFF ? $"0x{code:X8}" : exitCode.ToString();
            return NtStatus.TryGetValue(code, out var desc) ? $"Exit code {hex} ({desc})" : $"Exit code {hex}";
        }
        // .NET trên Unix: chết vì tín hiệu n → exit code 128 + n.
        if (exitCode > 128 && UnixSignals.TryGetValue(exitCode - 128, out var sig))
            return $"Exit code {exitCode} ({sig})";
        return $"Exit code {exitCode}";
    }
}

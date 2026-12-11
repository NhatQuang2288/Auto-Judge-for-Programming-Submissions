using System.Diagnostics;
using AutoJudge.Core.Logging;

namespace AutoJudge.Core.Execution;

/// <summary>
/// App mở từ Finder / Dock chỉ nhận PATH tối giản (/usr/bin:/bin:/usr/sbin:/sbin), nên không thấy compiler
/// cài bằng Homebrew, conda... Lớp này lấy PATH từ shell đăng nhập của người dùng và bổ sung các thư mục phổ biến.
/// </summary>
public static class MacEnvironment
{
    private static readonly string[] CommonDirectories =
    [
        "/opt/homebrew/bin",
        "/opt/homebrew/sbin",
        "/usr/local/bin",
        "/opt/local/bin",
        "/Library/Frameworks/Python.framework/Versions/Current/bin",
        "/usr/local/fpc/bin",
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"),
    ];

    /// <summary>Gọi một lần khi khởi động app (chỉ có tác dụng trên macOS).</summary>
    public static void EnsureUserPath()
    {
        if (!OperatingSystem.IsMacOS()) return;
        try
        {
            var current = Environment.GetEnvironmentVariable("PATH") ?? "";
            var parts = current.Split(':', StringSplitOptions.RemoveEmptyEntries).ToList();
            foreach (var p in (ReadLoginShellPath() ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries).Concat(CommonDirectories))
                if (!parts.Contains(p) && Directory.Exists(p)) parts.Add(p);
            var merged = string.Join(':', parts);
            if (merged != current)
            {
                Environment.SetEnvironmentVariable("PATH", merged);
                AppLog.Info("PATH đã bổ sung: " + merged);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("Không bổ sung được PATH: " + ex.Message);
        }
    }

    private static string? ReadLoginShellPath()
    {
        var shell = Environment.GetEnvironmentVariable("SHELL");
        if (string.IsNullOrEmpty(shell) || !File.Exists(shell)) shell = "/bin/zsh";
        var psi = new ProcessStartInfo(shell) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-l", "-c", "printf '%s' \"$PATH\"" }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi);
        if (p is null) return null;
        var output = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit(3000))
        {
            try { p.Kill(true); } catch { /* bỏ qua */ }
            return null;
        }
        return output.Result.Trim();
    }
}

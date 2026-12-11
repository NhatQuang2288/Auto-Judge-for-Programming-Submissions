using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using AutoJudge.Core.Logging;

namespace AutoJudge.Core.Execution;

/// <summary>
/// Tài nguyên native cho macOS: helper <c>nqrun</c> (biên dịch từ mã C nhúng trong assembly bằng
/// <c>cc</c> của Xcode Command Line Tools, cache trong ~/Library/Application Support/NQJudge)
/// và thư mục include chứa <c>bits/stdc++.h</c> cho Apple clang.
/// </summary>
public static class NativeSupport
{
    private static readonly Lock Gate = new();
    private static string? _helperPath;
    private static bool _helperTried;
    private static string? _includeDir;

    /// <summary>Thư mục cache: ~/Library/Application Support/NQJudge/native.</summary>
    public static string CacheDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NQJudge", "native");

    /// <summary>Lỗi khi chuẩn bị helper (nếu có) để hiển thị cho người dùng.</summary>
    public static string? HelperError { get; private set; }

    /// <summary>
    /// Đường dẫn helper nqrun; null nếu không chuẩn bị được (khi đó dùng bộ chạy dự phòng).
    /// Ưu tiên file nqrun đặt cạnh ứng dụng (bản đóng gói .app), sau đó bản biên dịch trong cache.
    /// </summary>
    public static string? HelperPath
    {
        get
        {
            lock (Gate)
            {
                if (_helperTried) return _helperPath;
                _helperTried = true;
                try
                {
                    _helperPath = LocateOrBuildHelper();
                }
                catch (Exception ex)
                {
                    HelperError = ex.Message;
                    AppLog.Error("Không chuẩn bị được helper nqrun", ex);
                }
                return _helperPath;
            }
        }
    }

    /// <summary>Thư mục chứa bits/stdc++.h (dùng cho placeholder {include}).</summary>
    public static string IncludeDirectory
    {
        get
        {
            lock (Gate)
            {
                if (_includeDir is not null) return _includeDir;
                var dir = Path.Combine(CacheDirectory, "include");
                try
                {
                    var target = Path.Combine(dir, "bits", "stdc++.h");
                    var content = ReadResource("stdc++.h");
                    if (!File.Exists(target) || File.ReadAllText(target) != content)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        File.WriteAllText(target, content);
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Warn($"Không tạo được thư mục include: {ex.Message}");
                }
                return _includeDir = dir;
            }
        }
    }

    private static string? LocateOrBuildHelper()
    {
        var bundled = Path.Combine(AppContext.BaseDirectory, "nqrun");
        if (File.Exists(bundled)) return bundled;

        var source = ReadResource("nqrun.c");
        var hash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(source)))[..12].ToLowerInvariant();
        var exe = Path.Combine(CacheDirectory, $"nqrun-{hash}-{RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()}");
        if (File.Exists(exe)) return exe;

        Directory.CreateDirectory(CacheDirectory);
        var src = Path.Combine(CacheDirectory, "nqrun.c");
        File.WriteAllText(src, source);

        var cc = ExecutableResolver.Resolve("cc") ?? ExecutableResolver.Resolve("clang")
                 ?? throw new InvalidOperationException("Không tìm thấy trình biên dịch C (cc). Hãy cài Xcode Command Line Tools: xcode-select --install");
        var psi = new System.Diagnostics.ProcessStartInfo(cc)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        foreach (var a in new[] { "-O2", "-o", exe + ".tmp", src }) psi.ArgumentList.Add(a);
        using var p = System.Diagnostics.Process.Start(psi)!;
        var err = p.StandardError.ReadToEnd();
        p.StandardOutput.ReadToEnd();
        if (!p.WaitForExit(60_000)) { p.Kill(); throw new TimeoutException("Biên dịch nqrun quá lâu"); }
        if (p.ExitCode != 0) throw new InvalidOperationException("Biên dịch nqrun thất bại: " + err);
        File.Move(exe + ".tmp", exe, overwrite: true);
        AppLog.Info($"Đã biên dịch helper {exe}");
        return exe;
    }

    private static string ReadResource(string suffix)
    {
        var asm = Assembly.GetExecutingAssembly();
        var name = asm.GetManifestResourceNames().First(n => n.EndsWith(suffix, StringComparison.Ordinal));
        using var s = asm.GetManifestResourceStream(name)!;
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }
}

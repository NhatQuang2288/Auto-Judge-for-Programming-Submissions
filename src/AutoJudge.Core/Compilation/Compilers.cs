using AutoJudge.Core.Execution;
using AutoJudge.Core.Models;

namespace AutoJudge.Core.Compilation;

/// <summary>Tìm GCC thật cài bằng Homebrew trên macOS (g++-15, g++-14...), bản mới nhất.</summary>
internal static class HomebrewGcc
{
    public static string? Find(string tool)
    {
        if (!OperatingSystem.IsMacOS()) return null;
        foreach (var dir in new[] { "/opt/homebrew/bin", "/usr/local/bin" })
        {
            if (!Directory.Exists(dir)) continue;
            var best = Directory.GetFiles(dir, tool + "-*")
                .Select(f => (Path: f, Ok: int.TryParse(Path.GetFileName(f)[(tool.Length + 1)..], out var v), Version: v))
                .Where(x => x.Ok)
                .OrderByDescending(x => x.Version)
                .FirstOrDefault();
            if (best.Path is not null) return best.Path;
        }
        return null;
    }
}

/// <summary>C++ với g++ (MinGW-w64 trên Windows; GCC Homebrew hoặc Apple clang trên macOS).</summary>
public sealed class CppCompiler(LanguageConfig config, IProcessRunner runner) : CompilerBase(config, runner)
{
    public static LanguageConfig CreateDefault()
    {
        var brew = HomebrewGcc.Find("g++");
        return new()
        {
            Id = "cpp",
            DisplayName = "C++",
            Extensions = ".cpp;.cc;.cxx;.c++",
            CompilerPath = brew ?? "g++",
            CompileArgs = OperatingSystem.IsWindows()
                // Windows: link tĩnh (không phụ thuộc DLL của MinGW) và stack 256 MB như các kỳ thi.
                ? "-std=c++17 -O2 -pipe -static -Wl,--stack,268435456 -o \"{exe}\" \"{src}\""
                : OperatingSystem.IsMacOS()
                    // macOS: stack luồng chính 256 MB; với Apple clang thêm -I để có bits/stdc++.h.
                    ? "-std=c++17 -O2 -pipe " + (brew is null ? "-I\"{include}\" " : "") + "-Wl,-stack_size,0x10000000 -o \"{exe}\" \"{src}\""
                    : "-std=c++17 -O2 -pipe -o \"{exe}\" \"{src}\"",
            RunPath = "{exe}",
        };
    }
}

/// <summary>C với gcc.</summary>
public sealed class CCompiler(LanguageConfig config, IProcessRunner runner) : CompilerBase(config, runner)
{
    public static LanguageConfig CreateDefault() => new()
    {
        Id = "c",
        DisplayName = "C",
        Extensions = ".c",
        CompilerPath = HomebrewGcc.Find("gcc") ?? "gcc",
        CompileArgs = OperatingSystem.IsWindows()
            ? "-std=c11 -O2 -pipe -static -Wl,--stack,268435456 -o \"{exe}\" \"{src}\" -lm"
            : OperatingSystem.IsMacOS()
                ? "-std=c11 -O2 -pipe -Wl,-stack_size,0x10000000 -o \"{exe}\" \"{src}\" -lm"
                : "-std=c11 -O2 -pipe -o \"{exe}\" \"{src}\" -lm",
        RunPath = "{exe}",
    };
}

/// <summary>Pascal với Free Pascal (fpc).</summary>
public sealed class PascalCompiler(LanguageConfig config, IProcessRunner runner) : CompilerBase(config, runner)
{
    public static LanguageConfig CreateDefault() => new()
    {
        Id = "pascal",
        DisplayName = "Pascal",
        Extensions = ".pas;.pp;.dpr",
        CompilerPath = "fpc",
        // -XS: link tĩnh (macOS không hỗ trợ), -Sg: cho phép goto, -FE: thư mục xuất, -o: tên file chạy.
        CompileArgs = OperatingSystem.IsMacOS()
            ? "-O2 -Sg -FE\"{dir}\" -o\"{exe}\" \"{src}\""
            : "-O2 -XS -Sg -FE\"{dir}\" -o\"{exe}\" \"{src}\"",
        RunPath = "{exe}",
        VersionArgs = "-iV",
    };
}

/// <summary>Python: "biên dịch" = kiểm tra cú pháp bằng py_compile để báo CE sớm.</summary>
public sealed class PythonCompiler(LanguageConfig config, IProcessRunner runner) : CompilerBase(config, runner)
{
    public static LanguageConfig CreateDefault() => new()
    {
        Id = "python",
        DisplayName = "Python 3",
        Extensions = ".py",
        CompilerPath = OperatingSystem.IsWindows() ? "python" : "python3",
        CompileArgs = "-m py_compile \"{src}\"",
        RunPath = "{compiler}",
        RunArgs = "\"{src}\"",
    };

    protected override bool ProducesExecutable => false;
}

/// <summary>Java: javac để biên dịch, java để chạy (lớp chính trùng tên file).</summary>
public sealed class JavaCompiler(LanguageConfig config, IProcessRunner runner) : CompilerBase(config, runner)
{
    public static LanguageConfig CreateDefault() => new()
    {
        Id = "java",
        DisplayName = "Java",
        Extensions = ".java",
        CompilerPath = "javac",
        CompileArgs = "-encoding UTF-8 -d \"{dir}\" \"{src}\"",
        RunPath = "java",
        // -XX:-UsePerfData: không ghi file hsperfdata vào /tmp (sandbox cấm ghi ngoài thư mục test).
        RunArgs = "-Xmx{mem}m -Xss64m -XX:+UseSerialGC -XX:-UsePerfData -cp \"{dir}\" {name}",
        // JVM cần nới lỏng: cho phép nhiều tiến trình và thêm bộ nhớ cho runtime.
        MaxProcesses = 0,
        MemoryOverheadMb = 256,
    };

    protected override bool ProducesExecutable => false;

    public override async Task<CompileResult> CompileAsync(string sourcePath, string buildDir, int timeoutMs, CancellationToken ct)
    {
        var result = await base.CompileAsync(sourcePath, buildDir, timeoutMs, ct).ConfigureAwait(false);
        var classFile = Path.Combine(buildDir, Path.GetFileNameWithoutExtension(sourcePath) + ".class");
        if (result.Success && !File.Exists(classFile))
            return new CompileResult
            {
                Success = false,
                TimeMs = result.TimeMs,
                Output = $"Không thấy {Path.GetFileName(classFile)}: lớp chứa main phải có tên trùng tên file.\n{result.Output}",
            };
        return result;
    }
}

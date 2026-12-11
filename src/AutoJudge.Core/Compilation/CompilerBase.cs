using AutoJudge.Core.Execution;
using AutoJudge.Core.Models;

namespace AutoJudge.Core.Compilation;

/// <summary>
/// Compiler chạy theo template trong <see cref="LanguageConfig"/>. Các lớp con cung cấp cấu hình
/// mặc định và tinh chỉnh riêng cho từng ngôn ngữ.
/// </summary>
public abstract class CompilerBase : ICompiler
{
    private const int CompileOutputLimit = 1024 * 1024;

    protected CompilerBase(LanguageConfig config, IProcessRunner runner)
    {
        Config = config;
        Runner = runner;
    }

    public LanguageConfig Config { get; }
    protected IProcessRunner Runner { get; }

    protected static string ExeSuffix => OperatingSystem.IsWindows() ? ".exe" : "";

    /// <summary>Đường dẫn file chạy sinh ra sau khi biên dịch.</summary>
    protected virtual string GetExecutablePath(string sourcePath, string buildDir) =>
        Path.Combine(buildDir, Path.GetFileNameWithoutExtension(sourcePath) + ExeSuffix);

    /// <summary>True nếu biên dịch thành công phải sinh ra file chạy.</summary>
    protected virtual bool ProducesExecutable => true;

    /// <summary>Bảng giá trị cho các placeholder.</summary>
    protected virtual Dictionary<string, string> BuildVariables(string sourcePath, string buildDir, int memoryLimitMb) => new()
    {
        ["src"] = sourcePath,
        ["exe"] = GetExecutablePath(sourcePath, buildDir),
        ["dir"] = buildDir,
        ["name"] = Path.GetFileNameWithoutExtension(sourcePath),
        ["compiler"] = Config.CompilerPath.Trim().Trim('"'),
        ["mem"] = memoryLimitMb.ToString(),
        // Thư mục chứa bits/stdc++.h cho Apple clang (chỉ macOS).
        ["include"] = OperatingSystem.IsMacOS() ? NativeSupport.IncludeDirectory : "",
    };

    /// <summary>Thư mục chứa compiler được thêm vào PATH (để tìm DLL của MinGW...).</summary>
    protected IReadOnlyList<string> ExtraPath
    {
        get
        {
            var resolved = ExecutableResolver.Resolve(Config.CompilerPath);
            var dir = resolved is null ? null : Path.GetDirectoryName(resolved);
            return dir is null ? [] : [dir];
        }
    }

    public virtual async Task<CompileResult> CompileAsync(string sourcePath, string buildDir, int timeoutMs, CancellationToken ct)
    {
        if (!Config.NeedsCompile)
            return new CompileResult { Success = true };

        var vars = BuildVariables(sourcePath, buildDir, 0);
        var request = new RunRequest
        {
            FileName = vars["compiler"],
            Arguments = CommandLine.ExpandTemplate(Config.CompileArgs, vars),
            WorkingDirectory = buildDir,
            WallTimeLimitMs = timeoutMs,
            MaxProcesses = 0,            // compiler cần tạo tiến trình con (cc1plus, as, ld...)
            OutputLimitBytes = CompileOutputLimit,
            StderrLimitBytes = CompileOutputLimit,
            ExtraPathDirectories = ExtraPath,
        };

        var r = await Runner.RunAsync(request, ct).ConfigureAwait(false);
        var output = (r.StdoutText + Environment.NewLine + r.StderrText).Trim();

        if (r.Status == RunStatus.FailedToStart)
            return new CompileResult { Success = false, IsSystemError = true, Output = r.ErrorMessage ?? "Không chạy được compiler" };
        if (r.Status == RunStatus.Cancelled)
            throw new OperationCanceledException(ct);
        if (r.Status == RunStatus.TimeLimitExceeded)
            return new CompileResult { Success = false, TimeMs = r.WallTimeMs, Output = $"Biên dịch quá thời gian ({timeoutMs / 1000.0:0.#} giây).\n{output}" };

        bool ok = r.ExitCode == 0 && (!ProducesExecutable || File.Exists(GetExecutablePath(sourcePath, buildDir)));
        if (r.ExitCode == 0 && !ok)
            output = $"Compiler không sinh ra file chạy.\n{output}";
        return new CompileResult { Success = ok, TimeMs = r.WallTimeMs, Output = output };
    }

    public virtual RunCommand GetRunCommand(string sourcePath, string buildDir, int memoryLimitMb)
    {
        var vars = BuildVariables(sourcePath, buildDir, memoryLimitMb);
        var file = CommandLine.Expand(Config.RunPath.Trim().Trim('"'), vars);
        return new RunCommand(file, CommandLine.ExpandTemplate(Config.RunArgs, vars), ExtraPath);
    }

    public virtual Task<RunResult> CheckVersionAsync(CancellationToken ct) =>
        Runner.RunAsync(new RunRequest
        {
            FileName = Config.CompilerPath.Trim().Trim('"'),
            Arguments = CommandLine.SplitTemplate(Config.VersionArgs),
            WorkingDirectory = Path.GetTempPath(),
            WallTimeLimitMs = 15_000,
            OutputLimitBytes = 256 * 1024,
            ExtraPathDirectories = ExtraPath,
        }, ct);
}

/// <summary>Compiler chung cho ngôn ngữ do người dùng tự thêm.</summary>
public sealed class GenericCompiler(LanguageConfig config, IProcessRunner runner) : CompilerBase(config, runner)
{
    protected override bool ProducesExecutable => Config.RunPath.Contains("{exe}", StringComparison.OrdinalIgnoreCase);
}

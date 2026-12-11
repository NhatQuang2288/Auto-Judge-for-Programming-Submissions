using AutoJudge.Core.Execution;
using AutoJudge.Core.Models;

namespace AutoJudge.Core.Compilation;

/// <summary>Kết quả biên dịch.</summary>
public sealed class CompileResult
{
    public bool Success { get; init; }

    /// <summary>Thông báo của compiler (stdout + stderr).</summary>
    public string Output { get; init; } = "";
    public long TimeMs { get; init; }

    /// <summary>True nếu lỗi do hệ thống (không tìm thấy compiler...) chứ không phải lỗi bài làm.</summary>
    public bool IsSystemError { get; init; }
}

/// <summary>Lệnh chạy bài đã biên dịch.</summary>
public sealed record RunCommand(string FileName, IReadOnlyList<string> Arguments, IReadOnlyList<string> ExtraPath);

/// <summary>Biên dịch và tạo lệnh chạy cho một ngôn ngữ.</summary>
public interface ICompiler
{
    LanguageConfig Config { get; }

    /// <summary>Biên dịch <paramref name="sourcePath"/> (đã nằm trong <paramref name="buildDir"/>).</summary>
    Task<CompileResult> CompileAsync(string sourcePath, string buildDir, int timeoutMs, CancellationToken ct);

    /// <summary>Lệnh để chạy bài làm sau khi biên dịch.</summary>
    RunCommand GetRunCommand(string sourcePath, string buildDir, int memoryLimitMb);

    /// <summary>Chạy compiler với tham số kiểm tra phiên bản (vd --version).</summary>
    Task<RunResult> CheckVersionAsync(CancellationToken ct);
}

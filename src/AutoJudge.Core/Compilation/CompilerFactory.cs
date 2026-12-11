using AutoJudge.Core.Execution;
using AutoJudge.Core.Models;

namespace AutoJudge.Core.Compilation;

/// <summary>Tạo compiler phù hợp cho từng ngôn ngữ từ cấu hình.</summary>
public static class CompilerFactory
{
    /// <summary>Cấu hình mặc định của 5 ngôn ngữ.</summary>
    public static IEnumerable<LanguageConfig> DefaultLanguages() =>
    [
        CppCompiler.CreateDefault(),
        CCompiler.CreateDefault(),
        PascalCompiler.CreateDefault(),
        PythonCompiler.CreateDefault(),
        JavaCompiler.CreateDefault(),
    ];

    public static ICompiler Create(LanguageConfig config, IProcessRunner runner) => config.Id.ToLowerInvariant() switch
    {
        "cpp" => new CppCompiler(config, runner),
        "c" => new CCompiler(config, runner),
        "pascal" => new PascalCompiler(config, runner),
        "python" => new PythonCompiler(config, runner),
        "java" => new JavaCompiler(config, runner),
        // Ngôn ngữ người dùng tự thêm: dùng compiler chung theo template.
        _ => new GenericCompiler(config, runner),
    };
}

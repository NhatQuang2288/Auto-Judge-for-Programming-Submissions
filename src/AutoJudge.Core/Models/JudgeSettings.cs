using System.Text.Json.Serialization;

namespace AutoJudge.Core.Models;

/// <summary>
/// Cấu hình một ngôn ngữ. Các tham số là template, hỗ trợ placeholder:
/// {src} file nguồn, {exe} file chạy, {dir} thư mục build, {name} tên file không đuôi,
/// {compiler} đường dẫn compiler, {mem} giới hạn bộ nhớ (MB).
/// Dấu nháy kép dùng để nhóm tham số có khoảng trắng.
/// </summary>
public sealed class LanguageConfig
{
    public string Id { get; set; } = "";
    public string DisplayName { get; set; } = "";

    /// <summary>Các phần mở rộng, vd ".cpp;.cc;.cxx".</summary>
    public string Extensions { get; set; } = "";

    /// <summary>Đường dẫn compiler/interpreter (vd g++ hoặc C:\mingw64\bin\g++.exe).</summary>
    public string CompilerPath { get; set; } = "";

    /// <summary>Tham số biên dịch; rỗng = không cần biên dịch.</summary>
    public string CompileArgs { get; set; } = "";

    /// <summary>Chương trình để chạy bài, vd "{exe}" hoặc "{compiler}" hoặc "java".</summary>
    public string RunPath { get; set; } = "{exe}";

    public string RunArgs { get; set; } = "";

    /// <summary>Tham số kiểm tra phiên bản compiler.</summary>
    public string VersionArgs { get; set; } = "--version";

    /// <summary>Số tiến trình tối đa trong Job Object khi chạy (1 = chặn tạo tiến trình con; 0 = không giới hạn).</summary>
    public int MaxProcesses { get; set; } = 1;

    /// <summary>Bộ nhớ cộng thêm cho runtime (vd JVM), MB.</summary>
    public int MemoryOverheadMb { get; set; }

    [JsonIgnore]
    public IEnumerable<string> ExtensionList =>
        Extensions.Split([';', ',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                  .Select(e => e.StartsWith('.') ? e.ToLowerInvariant() : "." + e.ToLowerInvariant());

    [JsonIgnore]
    public bool NeedsCompile => !string.IsNullOrWhiteSpace(CompileArgs);

    public LanguageConfig Clone() => (LanguageConfig)MemberwiseClone();
}

/// <summary>Cấu hình chung của trình chấm.</summary>
public sealed class JudgeSettings
{
    public List<LanguageConfig> Languages { get; set; } = [];

    /// <summary>Số bài làm chấm song song.</summary>
    public int MaxParallelism { get; set; } = Math.Max(1, Environment.ProcessorCount / 2);

    /// <summary>Chấm tuần tự để đo thời gian chính xác.</summary>
    public bool SequentialForTiming { get; set; }

    /// <summary>Giữ lại thư mục tạm để debug.</summary>
    public bool KeepTempDirectories { get; set; }

    public int CompileTimeoutMs { get; set; } = 10_000;

    /// <summary>Giới hạn kích thước output (MB).</summary>
    public int OutputLimitMb { get; set; } = 64;

    /// <summary>Giới hạn wall-clock = hệ số × time limit.</summary>
    public double WallClockMultiplier { get; set; } = 2.5;

    /// <summary>Thời gian tối đa cho checker tùy chỉnh (ms).</summary>
    public int CheckerTimeoutMs { get; set; } = 10_000;

    /// <summary>
    /// macOS: chạy bài trong sandbox (chặn mạng, chỉ ghi trong thư mục test, cấm đọc thư mục đề / bài làm).
    /// </summary>
    public bool UseSandbox { get; set; } = true;

    /// <summary>Thư mục tạm gốc; rỗng = %TEMP%/AutoJudge.</summary>
    public string TempRoot { get; set; } = "";

    [JsonIgnore]
    public string EffectiveTempRoot =>
        string.IsNullOrWhiteSpace(TempRoot) ? Path.Combine(Path.GetTempPath(), "AutoJudge") : TempRoot;

    public LanguageConfig? FindLanguageByExtension(string extension)
    {
        var ext = extension.ToLowerInvariant();
        return Languages.FirstOrDefault(l => l.ExtensionList.Contains(ext));
    }

    public LanguageConfig? FindLanguage(string id) =>
        Languages.FirstOrDefault(l => string.Equals(l.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Tạo cấu hình mặc định với đủ 5 ngôn ngữ.</summary>
    public static JudgeSettings CreateDefault() => new()
    {
        Languages = Compilation.CompilerFactory.DefaultLanguages().ToList(),
    };
}

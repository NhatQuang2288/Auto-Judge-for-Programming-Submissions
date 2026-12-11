using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using AutoJudge.Core.Models;

namespace AutoJudge.Core.Persistence;

internal static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        // Giữ nguyên tiếng Việt trong file JSON cho dễ đọc.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true,
        // Khai báo rõ resolver để vẫn chạy khi ứng dụng tắt serialization dựa trên reflection mặc định.
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
    };

    /// <summary>Ghi file an toàn: ghi ra file tạm rồi đổi tên, tránh hỏng file khi đang ghi.</summary>
    public static void WriteAtomic(string path, string content)
    {
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var tmp = full + ".tmp";
        File.WriteAllText(tmp, content);
        File.Move(tmp, full, overwrite: true);
    }
}

/// <summary>
/// Lưu / đọc kỳ thi ra file JSON. Đường dẫn được lưu tương đối so với thư mục chứa file JSON
/// (nếu được) để có thể chép cả thư mục kỳ thi sang máy khác.
/// </summary>
public static class ContestRepository
{
    public const string FileFilter = "Kỳ thi NQJudge (*.json)|*.json|Tất cả file (*.*)|*.*";

    public static void Save(Contest contest, string path)
    {
        var baseDir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        // Sao chép sâu để không đổi đường dẫn của đối tượng đang dùng trên giao diện.
        var copy = JsonSerializer.Deserialize<Contest>(JsonSerializer.Serialize(contest, JsonDefaults.Options), JsonDefaults.Options)!;
        RewritePaths(copy, p => ToRelative(baseDir, p));
        JsonDefaults.WriteAtomic(path, JsonSerializer.Serialize(copy, JsonDefaults.Options));
    }

    public static Contest Load(string path)
    {
        var baseDir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var contest = JsonSerializer.Deserialize<Contest>(File.ReadAllText(path), JsonDefaults.Options)
                      ?? throw new InvalidDataException("File kỳ thi rỗng hoặc không hợp lệ");
        RewritePaths(contest, p => ToAbsolute(baseDir, p));
        return contest;
    }

    private static void RewritePaths(Contest c, Func<string, string> map)
    {
        c.TasksDirectory = map(c.TasksDirectory);
        c.SubmissionsDirectory = map(c.SubmissionsDirectory);
        foreach (var p in c.Problems)
        {
            p.TestsDirectory = map(p.TestsDirectory);
            p.CustomCheckerPath = map(p.CustomCheckerPath);
            foreach (var t in p.Tests)
            {
                t.InputPath = map(t.InputPath);
                t.OutputPath = map(t.OutputPath);
            }
        }
        foreach (var s in c.Submissions) s.SourcePath = map(s.SourcePath);
        foreach (var r in c.Results) r.SourcePath = map(r.SourcePath);
    }

    private static string ToRelative(string baseDir, string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path)) return path;
        var rel = Path.GetRelativePath(baseDir, path);
        // Khác ổ đĩa → GetRelativePath trả về đường dẫn tuyệt đối; giữ nguyên.
        return Path.IsPathRooted(rel) ? path : rel;
    }

    private static string ToAbsolute(string baseDir, string path)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path)) return path;
        var full = Path.GetFullPath(Path.Combine(baseDir, path));
        // Tên lệnh trơn (vd "checker" trong PATH) không tồn tại tương đối thì giữ nguyên.
        bool looksLikePath = path.Contains('/') || path.Contains('\\') || File.Exists(full) || Directory.Exists(full);
        return looksLikePath ? full : path;
    }
}

/// <summary>Lưu / đọc cấu hình chung (%APPDATA%/NQJudge/settings.json).</summary>
public static class SettingsRepository
{
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NQJudge", "settings.json");

    public static JudgeSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        JudgeSettings settings;
        try
        {
            settings = File.Exists(path)
                ? JsonSerializer.Deserialize<JudgeSettings>(File.ReadAllText(path), JsonDefaults.Options) ?? JudgeSettings.CreateDefault()
                : JudgeSettings.CreateDefault();
        }
        catch (Exception ex)
        {
            Logging.AppLog.Error($"Không đọc được cấu hình {path}, dùng mặc định", ex);
            settings = JudgeSettings.CreateDefault();
        }

        // Bổ sung ngôn ngữ mặc định còn thiếu (vd file cấu hình cũ).
        foreach (var lang in Compilation.CompilerFactory.DefaultLanguages())
            if (settings.FindLanguage(lang.Id) is null) settings.Languages.Add(lang);
        if (settings.MaxParallelism < 1) settings.MaxParallelism = 1;
        return settings;
    }

    public static void Save(JudgeSettings settings, string? path = null) =>
        JsonDefaults.WriteAtomic(path ?? DefaultPath, JsonSerializer.Serialize(settings, JsonDefaults.Options));
}

using System.Text.RegularExpressions;
using AutoJudge.Core.Models;

namespace AutoJudge.Core.IO;

/// <summary>
/// Quét bài làm. Cấu trúc chuẩn: Submissions/ThiSinh01/SUM.cpp (tên file không đuôi = mã bài,
/// phần mở rộng = ngôn ngữ). Hỗ trợ thêm kiểu Themis phẳng: ThiSinh01[SUM].cpp.
/// </summary>
public static partial class SubmissionScanner
{
    [GeneratedRegex(@"^(?<who>.+?)\[(?<code>[^\]]+)\]$")]
    private static partial Regex ThemisFlatName();

    /// <summary>
    /// Quét một đường dẫn bất kỳ (file, thư mục thí sinh hoặc thư mục gốc chứa nhiều thí sinh).
    /// </summary>
    public static List<Submission> Scan(string path, JudgeSettings settings)
    {
        if (File.Exists(path))
            return FromFile(path, settings) is { } s ? [s] : [];
        if (!Directory.Exists(path))
            return [];

        var result = new List<Submission>();
        var subDirs = Directory.GetDirectories(path).Order(NaturalStringComparer.Instance).ToList();
        var subDirSubmissions = subDirs.SelectMany(d => ScanContestantDirectory(d, settings)).ToList();
        var ownFiles = Directory.GetFiles(path).Order(NaturalStringComparer.Instance)
                                .Select(f => FromFile(f, settings)).OfType<Submission>().ToList();

        if (subDirSubmissions.Count > 0)
        {
            // Thư mục gốc chứa nhiều thí sinh (+ có thể có file phẳng kiểu Themis).
            result.AddRange(subDirSubmissions);
            result.AddRange(ownFiles.Where(s => IsThemisFlat(s.SourcePath)));
        }
        else
        {
            // Bản thân là thư mục của một thí sinh.
            result.AddRange(ownFiles);
        }
        return result;
    }

    /// <summary>Quét thư mục của một thí sinh (tên thư mục = tên thí sinh).</summary>
    public static List<Submission> ScanContestantDirectory(string dir, JudgeSettings settings) =>
        Directory.GetFiles(dir).Order(NaturalStringComparer.Instance)
                 .Select(f => FromFile(f, settings)).OfType<Submission>().ToList();

    /// <summary>Tạo bài làm từ một file; trả về null nếu phần mở rộng không được hỗ trợ.</summary>
    public static Submission? FromFile(string file, JudgeSettings settings)
    {
        var lang = settings.FindLanguageByExtension(Path.GetExtension(file));
        if (lang is null) return null;

        var stem = Path.GetFileNameWithoutExtension(file);
        var contestant = Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(file))) ?? "ThiSinh";
        var code = stem;

        var m = ThemisFlatName().Match(stem);
        if (m.Success)
        {
            contestant = m.Groups["who"].Value.Trim();
            code = m.Groups["code"].Value.Trim();
        }

        return new Submission
        {
            Contestant = contestant,
            ProblemCode = code.ToUpperInvariant(),
            SourcePath = Path.GetFullPath(file),
            LanguageId = lang.Id,
        };
    }

    private static bool IsThemisFlat(string file) => ThemisFlatName().IsMatch(Path.GetFileNameWithoutExtension(file));
}

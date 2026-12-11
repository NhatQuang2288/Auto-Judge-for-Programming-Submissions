using System.Text.Json.Serialization;

namespace AutoJudge.Core.Models;

/// <summary>Một file bài làm của một thí sinh.</summary>
public sealed class Submission
{
    public string Contestant { get; set; } = "";

    /// <summary>Mã bài (mặc định = tên file không đuôi).</summary>
    public string ProblemCode { get; set; } = "";

    public string SourcePath { get; set; } = "";

    /// <summary>Id ngôn ngữ (cpp, c, pascal, python, java) xác định theo phần mở rộng.</summary>
    public string LanguageId { get; set; } = "";

    [JsonIgnore]
    public string Key => MakeKey(Contestant, ProblemCode);

    public static string MakeKey(string contestant, string problemCode) =>
        contestant.ToUpperInvariant() + "\u001F" + problemCode.ToUpperInvariant();

    public override string ToString() => $"{Contestant} / {Path.GetFileName(SourcePath)}";
}

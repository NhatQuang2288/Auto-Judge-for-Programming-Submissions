using System.Text.Json.Serialization;

namespace AutoJudge.Core.Models;

/// <summary>Một test: cặp file input / đáp án.</summary>
public sealed class TestCase
{
    public string Name { get; set; } = "";
    public string InputPath { get; set; } = "";
    public string OutputPath { get; set; } = "";

    /// <summary>Điểm riêng của test (chỉ dùng khi <see cref="ScoringMode.PerTest"/>).</summary>
    public double Score { get; set; } = 1;

    /// <summary>Giới hạn thời gian riêng (ms); null = dùng của bài.</summary>
    public int? TimeLimitMs { get; set; }

    /// <summary>Giới hạn bộ nhớ riêng (MB); null = dùng của bài.</summary>
    public int? MemoryLimitMb { get; set; }

    public override string ToString() => Name;
}

/// <summary>Cấu hình một bài thi.</summary>
public sealed class Problem
{
    /// <summary>Mã bài, cũng là tên file bài làm (không đuôi), vd SUM.</summary>
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";

    public int TimeLimitMs { get; set; } = 1000;
    public int MemoryLimitMb { get; set; } = 256;

    public IoMode IoMode { get; set; } = IoMode.Stdio;

    /// <summary>Tên file input khi <see cref="IoMode.File"/>; rỗng = &lt;Code&gt;.INP.</summary>
    public string InputFileName { get; set; } = "";

    /// <summary>Tên file output khi <see cref="IoMode.File"/>; rỗng = &lt;Code&gt;.OUT.</summary>
    public string OutputFileName { get; set; } = "";

    /// <summary>Tổng điểm của bài (dùng khi chia đều).</summary>
    public double TotalScore { get; set; } = 10;
    public ScoringMode ScoringMode { get; set; } = ScoringMode.Equal;

    public CheckerKind Checker { get; set; } = CheckerKind.IgnoreTrailingWhitespace;

    /// <summary>Không phân biệt hoa thường (cho chế độ theo dòng / token).</summary>
    public bool IgnoreCase { get; set; }

    /// <summary>Sai số cho phép khi so sánh số thực (tuyệt đối hoặc tương đối).</summary>
    public double FloatEpsilon { get; set; } = 1e-6;

    /// <summary>Đường dẫn checker tùy chỉnh (chế độ Custom).</summary>
    public string CustomCheckerPath { get; set; } = "";

    /// <summary>Thư mục chứa bộ test của bài.</summary>
    public string TestsDirectory { get; set; } = "";

    public List<TestCase> Tests { get; set; } = [];

    [JsonIgnore]
    public string EffectiveInputFileName =>
        string.IsNullOrWhiteSpace(InputFileName) ? Code + ".INP" : InputFileName.Trim();

    [JsonIgnore]
    public string EffectiveOutputFileName =>
        string.IsNullOrWhiteSpace(OutputFileName) ? Code + ".OUT" : OutputFileName.Trim();

    /// <summary>Điểm tối đa của bài.</summary>
    [JsonIgnore]
    public double MaxScore => ScoringMode == ScoringMode.Equal
        ? (Tests.Count == 0 ? 0 : TotalScore)
        : Tests.Sum(t => t.Score);

    /// <summary>Điểm tối đa của test thứ <paramref name="index"/>.</summary>
    public double TestMaxScore(int index) => ScoringMode == ScoringMode.Equal
        ? TotalScore / Math.Max(1, Tests.Count)
        : Tests[index].Score;

    public override string ToString() => string.IsNullOrWhiteSpace(Name) ? Code : $"{Code} - {Name}";
}

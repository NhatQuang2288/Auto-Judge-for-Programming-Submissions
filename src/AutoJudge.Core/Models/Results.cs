using System.Text.Json.Serialization;

namespace AutoJudge.Core.Models;

/// <summary>Kết quả chấm một test.</summary>
public sealed class TestResult
{
    public string TestName { get; set; } = "";
    public Verdict Verdict { get; set; } = Verdict.Pending;

    /// <summary>Thời gian CPU (user + kernel), ms.</summary>
    public long TimeMs { get; set; }

    /// <summary>Thời gian thực (wall-clock), ms.</summary>
    public long WallTimeMs { get; set; }

    /// <summary>Bộ nhớ đỉnh, MB.</summary>
    public double MemoryMb { get; set; }

    public double Score { get; set; }
    public double MaxScore { get; set; }
    public int? ExitCode { get; set; }

    /// <summary>Ghi chú: thông báo checker, mô tả mã lỗi...</summary>
    public string Message { get; set; } = "";

    /// <summary>Phần đầu output của thí sinh (đã cắt bớt) để xem lại.</summary>
    public string OutputPreview { get; set; } = "";
    public bool OutputTruncated { get; set; }

    /// <summary>Dòng khác đầu tiên (1-based) nếu checker xác định được.</summary>
    public int? FirstDiffLine { get; set; }
}

/// <summary>Kết quả chấm một bài làm (một thí sinh × một bài).</summary>
public sealed class SubmissionResult
{
    public string Contestant { get; set; } = "";
    public string ProblemCode { get; set; } = "";
    public string SourcePath { get; set; } = "";
    public string LanguageId { get; set; } = "";
    public Verdict Verdict { get; set; } = Verdict.Pending;
    public double Score { get; set; }
    public double MaxScore { get; set; }
    public string CompileMessage { get; set; } = "";
    public string Message { get; set; } = "";
    public DateTime GradedAt { get; set; } = DateTime.Now;
    public List<TestResult> Tests { get; set; } = [];

    [JsonIgnore]
    public string Key => Submission.MakeKey(Contestant, ProblemCode);
}

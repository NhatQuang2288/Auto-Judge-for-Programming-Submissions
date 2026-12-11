namespace AutoJudge.Core.Models;

/// <summary>Một kỳ thi: danh sách bài, bài làm và kết quả. Lưu ra file JSON.</summary>
public sealed class Contest
{
    public string Name { get; set; } = "Kỳ thi mới";

    /// <summary>Thư mục gốc chứa đề (Tasks/), dùng khi nạp test dạng phẳng/zip.</summary>
    public string TasksDirectory { get; set; } = "";

    /// <summary>Thư mục gốc chứa bài làm (Submissions/).</summary>
    public string SubmissionsDirectory { get; set; } = "";

    public List<Problem> Problems { get; set; } = [];
    public List<Submission> Submissions { get; set; } = [];
    public List<SubmissionResult> Results { get; set; } = [];

    public Problem? FindProblem(string code) =>
        Problems.FirstOrDefault(p => string.Equals(p.Code, code, StringComparison.OrdinalIgnoreCase));

    public SubmissionResult? FindResult(string contestant, string problemCode) =>
        Results.FirstOrDefault(r =>
            string.Equals(r.Contestant, contestant, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(r.ProblemCode, problemCode, StringComparison.OrdinalIgnoreCase));

    /// <summary>Thêm hoặc thay thế kết quả cũ của cùng thí sinh × bài.</summary>
    public void UpsertResult(SubmissionResult result)
    {
        Results.RemoveAll(r => r.Key == result.Key);
        Results.Add(result);
    }

    /// <summary>Thêm bài làm; nếu đã có cùng thí sinh × bài thì thay thế.</summary>
    public void UpsertSubmission(Submission submission)
    {
        Submissions.RemoveAll(s => s.Key == submission.Key);
        Submissions.Add(submission);
    }
}

using AutoJudge.Core.IO;
using AutoJudge.Core.Models;

namespace AutoJudge.Core.Grading;

/// <summary>Một dòng bảng điểm: thí sinh, kết quả từng bài, tổng điểm, hạng.</summary>
public sealed class ScoreboardRow
{
    public int Rank { get; set; }
    public string Contestant { get; init; } = "";
    public Dictionary<string, SubmissionResult?> Cells { get; } = new(StringComparer.OrdinalIgnoreCase);
    public double Total { get; set; }
}

/// <summary>Tính bảng điểm thí sinh × bài, xếp hạng (đồng điểm đồng hạng: 1, 1, 3...).</summary>
public static class Scoreboard
{
    public static List<ScoreboardRow> Build(Contest contest)
    {
        var contestants = contest.Submissions.Select(s => s.Contestant)
            .Concat(contest.Results.Select(r => r.Contestant))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(NaturalStringComparer.Instance)
            .ToList();

        var rows = contestants.Select(name =>
        {
            var row = new ScoreboardRow { Contestant = name };
            foreach (var p in contest.Problems)
                row.Cells[p.Code] = contest.FindResult(name, p.Code);
            row.Total = Math.Round(row.Cells.Values.Sum(r => r?.Score ?? 0), 6);
            return row;
        }).ToList();

        rows = rows.OrderByDescending(r => r.Total)
                   .ThenBy(r => r.Contestant, NaturalStringComparer.Instance)
                   .ToList();
        for (int i = 0; i < rows.Count; i++)
            rows[i].Rank = i > 0 && Math.Abs(rows[i].Total - rows[i - 1].Total) < 1e-9 ? rows[i - 1].Rank : i + 1;
        return rows;
    }
}

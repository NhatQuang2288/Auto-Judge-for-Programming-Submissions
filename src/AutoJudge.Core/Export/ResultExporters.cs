using System.Globalization;
using System.Text;
using AutoJudge.Core.Grading;
using AutoJudge.Core.Models;
using ClosedXML.Excel;

namespace AutoJudge.Core.Export;

/// <summary>Màu và tên hiển thị của từng verdict (dùng chung cho giao diện và Excel).</summary>
public static class VerdictStyle
{
    /// <summary>Màu nền (hex) – AC xanh lá, WA đỏ, TLE cam, MLE tím, RE nâu, CE xám.</summary>
    public static string BackgroundHex(Verdict v) => v switch
    {
        Verdict.AC => "#B7E4C7",
        Verdict.WA => "#F4A6A6",
        Verdict.PC => "#FFF3B0",
        Verdict.TLE => "#FFC078",
        Verdict.MLE => "#D0BFFF",
        Verdict.RE => "#C8A27C",
        Verdict.CE => "#CED4DA",
        Verdict.OLE => "#FFD6E7",
        Verdict.IE => "#ADB5BD",
        _ => "#FFFFFF",
    };

    public static string Describe(Verdict v) => v switch
    {
        Verdict.AC => "Đúng",
        Verdict.WA => "Sai kết quả",
        Verdict.PC => "Đúng một phần",
        Verdict.TLE => "Quá thời gian",
        Verdict.MLE => "Quá bộ nhớ",
        Verdict.RE => "Lỗi khi chạy",
        Verdict.CE => "Lỗi biên dịch",
        Verdict.OLE => "Output quá lớn",
        Verdict.IE => "Lỗi hệ thống",
        _ => "Chưa chấm",
    };
}

/// <summary>Xuất bảng điểm ra CSV (UTF-8 có BOM để Excel đọc đúng tiếng Việt).</summary>
public static class CsvExporter
{
    public static void ExportScoreboard(Contest contest, string path)
    {
        var sb = new StringBuilder();
        var header = new List<string> { "Hạng", "Thí sinh" };
        header.AddRange(contest.Problems.Select(p => p.Code));
        header.Add("Tổng");
        AppendRow(sb, header);

        foreach (var row in Scoreboard.Build(contest))
        {
            var cells = new List<string> { row.Rank.ToString(), row.Contestant };
            foreach (var p in contest.Problems)
                cells.Add(row.Cells[p.Code] is { } r ? Num(r.Score) : "");
            cells.Add(Num(row.Total));
            AppendRow(sb, cells);
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    /// <summary>Xuất chi tiết từng test.</summary>
    public static void ExportDetails(Contest contest, string path)
    {
        var sb = new StringBuilder();
        AppendRow(sb, ["Thí sinh", "Bài", "Ngôn ngữ", "Kết quả bài", "Điểm bài", "Test", "Kết quả", "Thời gian (ms)", "Bộ nhớ (MB)", "Điểm test", "Ghi chú"]);
        foreach (var r in OrderedResults(contest))
        {
            if (r.Tests.Count == 0)
                AppendRow(sb, [r.Contestant, r.ProblemCode, r.LanguageId, r.Verdict.ToString(), Num(r.Score), "", "", "", "", "", r.Message]);
            foreach (var t in r.Tests)
                AppendRow(sb, [r.Contestant, r.ProblemCode, r.LanguageId, r.Verdict.ToString(), Num(r.Score), t.TestName,
                    t.Verdict.ToString(), t.TimeMs.ToString(), t.MemoryMb.ToString("0.##", CultureInfo.InvariantCulture), Num(t.Score), t.Message]);
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    internal static IEnumerable<SubmissionResult> OrderedResults(Contest contest) =>
        contest.Results.OrderBy(r => r.Contestant, IO.NaturalStringComparer.Instance)
                       .ThenBy(r => r.ProblemCode, StringComparer.OrdinalIgnoreCase);

    private static string Num(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static void AppendRow(StringBuilder sb, IEnumerable<string> cells)
    {
        sb.AppendJoin(',', cells.Select(Escape));
        sb.Append("\r\n");
    }

    private static string Escape(string s) =>
        s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
}

/// <summary>Xuất kết quả ra Excel (.xlsx) bằng ClosedXML: bảng điểm tô màu + chi tiết từng test.</summary>
public static class ExcelExporter
{
    public static void Export(Contest contest, string path)
    {
        using var wb = new XLWorkbook();
        WriteScoreboard(wb.Worksheets.Add("Bảng điểm"), contest);
        WriteDetails(wb.Worksheets.Add("Chi tiết"), contest);
        WriteProblems(wb.Worksheets.Add("Đề bài"), contest);
        wb.SaveAs(path);
    }

    private static void WriteScoreboard(IXLWorksheet ws, Contest contest)
    {
        ws.Cell(1, 1).Value = contest.Name;
        ws.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);
        ws.Cell(2, 1).Value = $"Xuất lúc {DateTime.Now:dd/MM/yyyy HH:mm}";

        int r = 4, c = 1;
        ws.Cell(r, c++).Value = "Hạng";
        ws.Cell(r, c++).Value = "Thí sinh";
        foreach (var p in contest.Problems) ws.Cell(r, c++).Value = $"{p.Code} ({p.MaxScore:0.##})";
        ws.Cell(r, c).Value = "Tổng";
        var header = ws.Range(r, 1, r, c);
        header.Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#DEE2E6"));

        foreach (var row in Scoreboard.Build(contest))
        {
            r++;
            c = 1;
            ws.Cell(r, c++).Value = row.Rank;
            ws.Cell(r, c++).Value = row.Contestant;
            foreach (var p in contest.Problems)
            {
                var cell = ws.Cell(r, c++);
                if (row.Cells[p.Code] is { } res)
                {
                    cell.Value = res.Score;
                    cell.Style.Fill.SetBackgroundColor(XLColor.FromHtml(VerdictStyle.BackgroundHex(res.Verdict)));
                    cell.CreateComment().AddText($"{res.Verdict} – {VerdictStyle.Describe(res.Verdict)}");
                }
            }
            ws.Cell(r, c).Value = row.Total;
            ws.Cell(r, c).Style.Font.SetBold();
        }

        var table = ws.Range(4, 1, r, c);
        table.Style.Border.SetOutsideBorder(XLBorderStyleValues.Thin).Border.SetInsideBorder(XLBorderStyleValues.Thin);
        ws.Range(5, 3, Math.Max(5, r), c).Style.NumberFormat.Format = "0.##";
        ws.Columns().AdjustToContents();
        ws.SheetView.FreezeRows(4);
    }

    private static void WriteDetails(IXLWorksheet ws, Contest contest)
    {
        string[] headers = ["Thí sinh", "Bài", "Ngôn ngữ", "Kết quả bài", "Điểm bài", "Test", "Kết quả", "Thời gian (ms)", "Bộ nhớ (MB)", "Điểm test", "Ghi chú"];
        for (int i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
        ws.Range(1, 1, 1, headers.Length).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#DEE2E6"));

        int r = 1;
        foreach (var res in CsvExporter.OrderedResults(contest))
        {
            List<TestResult?> tests = res.Tests.Count == 0 ? [null] : [.. res.Tests];
            foreach (var t in tests)
            {
                r++;
                ws.Cell(r, 1).Value = res.Contestant;
                ws.Cell(r, 2).Value = res.ProblemCode;
                ws.Cell(r, 3).Value = res.LanguageId;
                ws.Cell(r, 4).Value = res.Verdict.ToString();
                ws.Cell(r, 5).Value = res.Score;
                if (t is null)
                {
                    ws.Cell(r, 11).Value = res.Message;
                    continue;
                }
                ws.Cell(r, 6).Value = t.TestName;
                ws.Cell(r, 7).Value = t.Verdict.ToString();
                ws.Cell(r, 7).Style.Fill.SetBackgroundColor(XLColor.FromHtml(VerdictStyle.BackgroundHex(t.Verdict)));
                ws.Cell(r, 8).Value = t.TimeMs;
                ws.Cell(r, 9).Value = t.MemoryMb;
                ws.Cell(r, 10).Value = t.Score;
                ws.Cell(r, 11).Value = t.Message;
            }
        }
        ws.Columns(1, 10).AdjustToContents();
        ws.Column(11).Width = 80;
        ws.SheetView.FreezeRows(1);
        if (r > 1) ws.Range(1, 1, r, headers.Length).SetAutoFilter();
    }

    private static void WriteProblems(IXLWorksheet ws, Contest contest)
    {
        string[] headers = ["Mã bài", "Tên bài", "Thời gian (ms)", "Bộ nhớ (MB)", "Nhập/xuất", "Checker", "Số test", "Điểm tối đa"];
        for (int i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
        ws.Range(1, 1, 1, headers.Length).Style.Font.SetBold();
        int r = 1;
        foreach (var p in contest.Problems)
        {
            r++;
            ws.Cell(r, 1).Value = p.Code;
            ws.Cell(r, 2).Value = p.Name;
            ws.Cell(r, 3).Value = p.TimeLimitMs;
            ws.Cell(r, 4).Value = p.MemoryLimitMb;
            ws.Cell(r, 5).Value = p.IoMode == IoMode.Stdio ? "stdin/stdout" : $"{p.EffectiveInputFileName} / {p.EffectiveOutputFileName}";
            ws.Cell(r, 6).Value = Checking.CheckerFactory.DisplayName(p.Checker);
            ws.Cell(r, 7).Value = p.Tests.Count;
            ws.Cell(r, 8).Value = p.MaxScore;
        }
        ws.Columns().AdjustToContents();
    }
}

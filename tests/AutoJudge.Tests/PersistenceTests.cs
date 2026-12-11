using System.Runtime.InteropServices;
using AutoJudge.Core.Export;
using AutoJudge.Core.IO;
using AutoJudge.Core.Models;
using AutoJudge.Core.Persistence;
using ClosedXML.Excel;

namespace AutoJudge.Tests;

public class PersistenceTests
{
    private static Contest SampleContest(string root)
    {
        var problem = TestLoader.LoadProblemDirectory(Path.Combine(root, "Tasks", "SUM"));
        var contest = new Contest
        {
            Name = "Kỳ thi thử – Tin học trẻ",
            TasksDirectory = Path.Combine(root, "Tasks"),
            SubmissionsDirectory = Path.Combine(root, "Submissions"),
            Problems = [problem],
        };
        contest.Submissions.Add(new Submission { Contestant = "An", ProblemCode = "SUM", LanguageId = "cpp", SourcePath = Path.Combine(root, "Submissions", "An", "SUM.cpp") });
        contest.Submissions.Add(new Submission { Contestant = "Bình", ProblemCode = "SUM", LanguageId = "python", SourcePath = Path.Combine(root, "Submissions", "Bình", "SUM.py") });
        contest.Results.Add(new SubmissionResult
        {
            Contestant = "An", ProblemCode = "SUM", LanguageId = "cpp", Verdict = Verdict.WA, Score = 8, MaxScore = 10,
            SourcePath = contest.Submissions[0].SourcePath,
            Tests = [new TestResult { TestName = "Test01", Verdict = Verdict.AC, Score = 2, MaxScore = 2, TimeMs = 5, MemoryMb = 1.5 },
                     new TestResult { TestName = "Test05", Verdict = Verdict.WA, Score = 0, MaxScore = 2, Message = "Dòng 1 khác" }],
        });
        contest.Results.Add(new SubmissionResult { Contestant = "Bình", ProblemCode = "SUM", Verdict = Verdict.AC, Score = 10, MaxScore = 10 });
        return contest;
    }

    [Fact]
    public void Contest_RoundTrips_WithRelativePaths()
    {
        using var t = new TempDir();
        CopyDirectory(TestPaths.SumTasks, Path.Combine(t.Path, "Tasks", "SUM"));
        var contest = SampleContest(t.Path);
        var file = Path.Combine(t.Path, "kythi.json");

        ContestRepository.Save(contest, file);
        var json = File.ReadAllText(file);
        Assert.DoesNotContain(t.Path, json);           // đường dẫn được lưu tương đối
        Assert.Contains("Kỳ thi thử – Tin học trẻ", json); // giữ nguyên tiếng Việt
        Assert.Contains("\"WA\"", json);                // enum lưu dạng chuỗi
        Assert.Equal(Path.Combine(t.Path, "Tasks"), contest.TasksDirectory); // đối tượng gốc không bị đổi

        var loaded = ContestRepository.Load(file);
        Assert.Equal(contest.Name, loaded.Name);
        Assert.Equal(5, loaded.Problems[0].Tests.Count);
        Assert.True(File.Exists(loaded.Problems[0].Tests[0].InputPath));
        Assert.Equal(contest.Submissions[1].SourcePath, loaded.Submissions[1].SourcePath);
        Assert.Equal(Verdict.WA, loaded.Results[0].Verdict);
        Assert.Equal(2, loaded.Results[0].Tests.Count);
    }

    [Fact]
    public void Contest_MovedFolder_StillResolvesTests()
    {
        using var t = new TempDir();
        var a = Path.Combine(t.Path, "A");
        CopyDirectory(TestPaths.SumTasks, Path.Combine(a, "Tasks", "SUM"));
        ContestRepository.Save(SampleContest(a), Path.Combine(a, "kythi.json"));

        var b = Path.Combine(t.Path, "B");
        Directory.Move(a, b);
        var loaded = ContestRepository.Load(Path.Combine(b, "kythi.json"));
        Assert.StartsWith(b, loaded.Problems[0].Tests[0].InputPath);
        Assert.True(File.Exists(loaded.Problems[0].Tests[0].OutputPath));
    }

    [Fact]
    public void Settings_RoundTrip_AndAddMissingLanguages()
    {
        using var t = new TempDir();
        var path = Path.Combine(t.Path, "settings.json");
        var s = JudgeSettings.CreateDefault();
        s.MaxParallelism = 3;
        s.Languages.RemoveAll(l => l.Id == "java");
        s.FindLanguage("cpp")!.CompilerPath = @"C:\mingw64\bin\g++.exe";
        SettingsRepository.Save(s, path);

        var loaded = SettingsRepository.Load(path);
        Assert.Equal(3, loaded.MaxParallelism);
        Assert.Equal(@"C:\mingw64\bin\g++.exe", loaded.FindLanguage("cpp")!.CompilerPath);
        Assert.NotNull(loaded.FindLanguage("java")); // ngôn ngữ thiếu được bổ sung
    }

    [Fact]
    public void Scoreboard_RanksWithTies()
    {
        var c = new Contest { Problems = [new Problem { Code = "A" }, new Problem { Code = "B" }] };
        void R(string who, string p, double score) => c.Results.Add(new SubmissionResult { Contestant = who, ProblemCode = p, Score = score, Verdict = Verdict.AC });
        R("X", "A", 10); R("X", "B", 5);
        R("Y", "A", 15);
        R("Z", "A", 3);
        var board = Core.Grading.Scoreboard.Build(c);
        Assert.Equal([("X", 1), ("Y", 1), ("Z", 3)], board.Select(r => (r.Contestant, r.Rank)));
        Assert.Equal(15, board[0].Total);
    }

    [Fact]
    public void Csv_HasBomAndQuotedFields()
    {
        using var t = new TempDir();
        var c = SampleContest(t.Path);
        c.Results[1].Contestant = "Bình, Trần"; // dấu phẩy phải được bọc nháy
        c.Submissions[1].Contestant = "Bình, Trần";
        var file = Path.Combine(t.Path, "bd.csv");
        CsvExporter.ExportScoreboard(c, file);

        var bytes = File.ReadAllBytes(file);
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        var lines = File.ReadAllLines(file);
        Assert.Equal("Hạng,Thí sinh,SUM,Tổng", lines[0]);
        Assert.Equal("1,\"Bình, Trần\",10,10", lines[1]);
        Assert.Equal("2,An,8,8", lines[2]);

        var detail = Path.Combine(t.Path, "ct.csv");
        CsvExporter.ExportDetails(c, detail);
        Assert.Contains(File.ReadAllLines(detail), l => l.Contains("Test05") && l.Contains("WA"));
    }

    [Fact]
    public void Excel_ContainsScoreboardWithColors()
    {
        using var t = new TempDir();
        var file = Path.Combine(t.Path, "kq.xlsx");
        ExcelExporter.Export(SampleContest(t.Path), file);

        using var wb = new XLWorkbook(file);
        var ws = wb.Worksheet("Bảng điểm");
        Assert.Equal("Thí sinh", ws.Cell(4, 2).GetString());
        Assert.Equal("Bình", ws.Cell(5, 2).GetString());
        Assert.Equal(10, ws.Cell(5, 3).GetDouble());
        Assert.Equal(XLColor.FromHtml(VerdictStyle.BackgroundHex(Verdict.WA)), ws.Cell(6, 3).Style.Fill.BackgroundColor);
        Assert.True(wb.Worksheet("Chi tiết").LastRowUsed()!.RowNumber() >= 3);
    }

#pragma warning disable CA1416 // Chỉ kiểm tra layout struct, không gọi API Windows.
    /// <summary>Kiểm tra kích thước struct P/Invoke khớp Windows SDK (x64/ARM64) – sai layout là lỗi nguy hiểm khi gọi API.</summary>
    [Fact]
    public void NativeStructs_HaveWindowsSdkSizes()
    {
        Assert.True(Environment.Is64BitProcess);
        Assert.Equal(64, Marshal.SizeOf<Core.Execution.NativeMethods.JOBOBJECT_BASIC_LIMIT_INFORMATION>());
        Assert.Equal(48, Marshal.SizeOf<Core.Execution.NativeMethods.IO_COUNTERS>());
        Assert.Equal(144, Marshal.SizeOf<Core.Execution.NativeMethods.JOBOBJECT_EXTENDED_LIMIT_INFORMATION>());
        Assert.Equal(48, Marshal.SizeOf<Core.Execution.NativeMethods.JOBOBJECT_BASIC_ACCOUNTING_INFORMATION>());
        Assert.Equal(16, Marshal.SizeOf<Core.Execution.NativeMethods.JOBOBJECT_ASSOCIATE_COMPLETION_PORT>());
        Assert.Equal(104, Marshal.SizeOf<Core.Execution.NativeMethods.STARTUPINFO>());
        Assert.Equal(112, Marshal.SizeOf<Core.Execution.NativeMethods.STARTUPINFOEX>());
        Assert.Equal(24, Marshal.SizeOf<Core.Execution.NativeMethods.PROCESS_INFORMATION>());
        Assert.Equal(24, Marshal.SizeOf<Core.Execution.NativeMethods.SECURITY_ATTRIBUTES>());
        Assert.Equal(112, Marshal.OffsetOf<Core.Execution.NativeMethods.JOBOBJECT_EXTENDED_LIMIT_INFORMATION>("ProcessMemoryLimit").ToInt32());
        Assert.Equal(128, Marshal.OffsetOf<Core.Execution.NativeMethods.JOBOBJECT_EXTENDED_LIMIT_INFORMATION>("PeakProcessMemoryUsed").ToInt32());
    }
#pragma warning restore CA1416

    private static void CopyDirectory(string src, string dst)
    {
        foreach (var dir in Directory.GetDirectories(src, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(dir.Replace(src, dst));
        Directory.CreateDirectory(dst);
        foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            File.Copy(file, file.Replace(src, dst));
    }
}

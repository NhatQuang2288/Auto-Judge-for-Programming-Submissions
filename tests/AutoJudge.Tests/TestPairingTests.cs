using AutoJudge.Core.IO;
using AutoJudge.Core.Models;

namespace AutoJudge.Tests;

public class TestPairingTests
{
    [Fact]
    public void Pair_MatchesInOutByStem_AndSortsNaturally()
    {
        var files = new[] { "10.in", "2.out", "1.in", "10.out", "1.out", "2.in" }.Select(f => Path.Combine("x", f));
        var r = TestPairing.Pair(files);

        Assert.Equal(["1", "2", "10"], r.Pairs.Select(p => p.Name));
        Assert.Empty(r.Unmatched);
        Assert.EndsWith("10.in", r.Pairs[2].InputPath);
        Assert.EndsWith("10.out", r.Pairs[2].OutputPath);
    }

    [Fact]
    public void Pair_IsCaseInsensitive_AndAcceptsInpAns()
    {
        var r = TestPairing.Pair(["a/SUM1.INP", "a/sum1.ans", "a/Sum2.inp", "a/SUM2.OUT"]);
        Assert.Equal(2, r.Pairs.Count);
        Assert.Empty(r.Unmatched);
    }

    [Fact]
    public void Pair_ReportsUnmatchedFiles()
    {
        var r = TestPairing.Pair(["1.in", "1.out", "2.in", "3.out", "readme.md"]);
        Assert.Single(r.Pairs);
        Assert.Equal(3, r.Unmatched.Count);
        Assert.Contains("2.in", r.Unmatched);
        Assert.Contains("3.out", r.Unmatched);
        Assert.Contains("readme.md", r.Unmatched);
    }

    [Fact]
    public void Pair_SupportsInputOutputTxtNaming()
    {
        var r = TestPairing.Pair(["input01.txt", "output01.txt", "input02.txt", "output02.txt"]);
        Assert.Equal(["01", "02"], r.Pairs.Select(p => p.Name));
    }

    [Fact]
    public void NaturalComparer_OrdersNumbersByValue()
    {
        var list = new[] { "Test10", "test2", "Test1", "Test02b" }.Order(NaturalStringComparer.Instance).ToList();
        Assert.Equal(["Test1", "test2", "Test02b", "Test10"], list);
    }

    [Fact]
    public void ScanTests_ReadsThemisLayout_FromSamples()
    {
        var tests = TestLoader.ScanTests(TestPaths.SumTasks, "SUM");
        Assert.Equal(5, tests.Count);
        Assert.Equal("Test01", tests[0].Name);
        Assert.Equal("SUM.INP", Path.GetFileName(tests[0].InputPath));
        Assert.Equal("SUM.OUT", Path.GetFileName(tests[0].OutputPath));
    }

    [Fact]
    public void ScanTests_AcceptsInAnsInSubfolders_CaseInsensitive()
    {
        using var t = new TempDir();
        t.File("T1/sum.in", "1");
        t.File("T1/sum.ans", "1");
        t.File("T2/SUM.Inp", "2");
        t.File("T2/SUM.Out", "2");
        var tests = TestLoader.ScanTests(t.Path, "SUM");
        Assert.Equal(["T1", "T2"], tests.Select(x => x.Name));
    }

    [Fact]
    public void ScanTests_FallsBackToFlatFiles()
    {
        using var t = new TempDir();
        t.File("1.in", "a");
        t.File("1.out", "a");
        t.File("2.in", "b");
        t.File("2.out", "b");
        Assert.Equal(2, TestLoader.ScanTests(t.Path, "X").Count);
    }

    [Fact]
    public void ImportFlatFiles_CreatesThemisFolders()
    {
        using var src = new TempDir();
        using var dst = new TempDir();
        var files = new[] { src.File("1.in", "1"), src.File("1.out", "1"), src.File("2.in", "2"), src.File("2.out", "2") };

        var r = TestLoader.ImportFlatFiles(files, Path.Combine(dst.Path, "SUM"), "SUM");

        Assert.Equal(2, r.Pairs.Count);
        Assert.True(File.Exists(Path.Combine(dst.Path, "SUM", "Test01", "SUM.INP")));
        Assert.True(File.Exists(Path.Combine(dst.Path, "SUM", "Test02", "SUM.OUT")));
        Assert.Equal(2, TestLoader.ScanTests(Path.Combine(dst.Path, "SUM"), "SUM").Count);
    }

    [Fact]
    public void ImportZip_PairsFlatEntries()
    {
        using var src = new TempDir();
        using var dst = new TempDir();
        src.File("z/a.in", "1");
        src.File("z/a.out", "1");
        src.File("z/b.in", "2");
        src.File("z/b.out", "2");
        var zip = Path.Combine(src.Path, "tests.zip");
        System.IO.Compression.ZipFile.CreateFromDirectory(Path.Combine(src.Path, "z"), zip);

        var r = TestLoader.ImportZip(zip, Path.Combine(dst.Path, "P"), "P");
        Assert.Equal(2, r.Pairs.Count);
        Assert.Equal(2, TestLoader.ScanTests(Path.Combine(dst.Path, "P"), "P").Count);
    }

    [Fact]
    public void ThemisSettings_AppliesLimitsScoresAndChecker()
    {
        using var t = new TempDir();
        t.File("P/Test01/P.INP", "1");
        t.File("P/Test01/P.OUT", "1");
        t.File("P/Test02/P.INP", "2");
        t.File("P/Test02/P.OUT", "2");
        var xml = """
            <ExamInformation Name="P" InputFile="P.INP" UseStdIn="false" OutputFile="P.OUT" UseStdOut="false"
              EvaluatorName="C1LinesWordsIgnoreCase.dll" Mark="4" TimeLimit="1.5" MemoryLimit="512">
              <TestCase Name="Test01" Mark="0" TimeLimit="-1" MemoryLimit="-1"/>
              <TestCase Name="Test02" Mark="-1" TimeLimit="2" MemoryLimit="-1"/>
            </ExamInformation>
            """;
        // Settings.cfg thật của Themis được nén zlib.
        using (var fs = File.Create(Path.Combine(t.Path, "P", "Settings.cfg")))
        using (var z = new System.IO.Compression.ZLibStream(fs, System.IO.Compression.CompressionLevel.Optimal))
            z.Write(System.Text.Encoding.UTF8.GetBytes(xml));

        var p = TestLoader.LoadProblemDirectory(Path.Combine(t.Path, "P"));

        Assert.Equal(IoMode.File, p.IoMode);
        Assert.Equal(1500, p.TimeLimitMs);
        Assert.Equal(512, p.MemoryLimitMb);
        Assert.Equal(CheckerKind.Tokens, p.Checker);
        Assert.True(p.IgnoreCase);
        Assert.Equal(ScoringMode.PerTest, p.ScoringMode);
        Assert.Equal(0, p.Tests[0].Score);
        Assert.Equal(4, p.Tests[1].Score);
        Assert.Equal(2000, p.Tests[1].TimeLimitMs);
        Assert.Equal(4, p.MaxScore);
    }

    [Fact]
    public void SubmissionScanner_ReadsContestantFolders()
    {
        var settings = JudgeSettings.CreateDefault();
        var subs = SubmissionScanner.Scan(Path.Combine(TestPaths.Samples, "Submissions"), settings);

        Assert.Equal(8, subs.Count);
        Assert.All(subs, s => Assert.Equal("SUM", s.ProblemCode));
        Assert.Contains(subs, s => s.Contestant == "TS07_AC_py" && s.LanguageId == "python");
        Assert.Contains(subs, s => s.Contestant == "TS08_AC_pas" && s.LanguageId == "pascal");
    }

    [Fact]
    public void SubmissionScanner_ParsesThemisFlatNames()
    {
        using var t = new TempDir();
        var f = t.File("NguyenVanA[BAI2].py", "print(1)");
        var s = SubmissionScanner.FromFile(f, JudgeSettings.CreateDefault());
        Assert.NotNull(s);
        Assert.Equal("NguyenVanA", s.Contestant);
        Assert.Equal("BAI2", s.ProblemCode);
    }
}

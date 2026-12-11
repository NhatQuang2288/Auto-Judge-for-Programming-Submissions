using System.Text;
using AutoJudge.Core.Checking;
using AutoJudge.Core.Execution;

namespace AutoJudge.Tests;

public class CheckerTests
{
    private static async Task<CheckResult> Check(IChecker checker, string output, string answer)
    {
        using var t = new TempDir();
        var o = t.File("out.txt", output);
        var a = t.File("ans.txt", answer);
        var i = t.File("in.txt", "");
        return await checker.CheckAsync(new CheckerInput(i, o, a), CancellationToken.None);
    }

    // ===== (a) Chính xác từng byte =====
    [Fact]
    public async Task Exact_AcceptsIdenticalBytes() =>
        Assert.Equal(1, (await Check(new ExactChecker(), "1 2\n3\n", "1 2\n3\n")).Fraction);

    [Theory]
    [InlineData("1 2\r\n3\r\n", "1 2\n3\n")] // khác CRLF
    [InlineData("1 2 \n3\n", "1 2\n3\n")]    // thừa khoảng trắng
    [InlineData("1 2\n3", "1 2\n3\n")]       // thiếu xuống dòng cuối
    public async Task Exact_RejectsAnyDifference(string output, string answer) =>
        Assert.Equal(0, (await Check(new ExactChecker(), output, answer)).Fraction);

    // ===== (b) Bỏ khoảng trắng cuối dòng / dòng trống cuối file =====
    [Theory]
    [InlineData("1 2   \n3\t\n\n\n", "1 2\n3\n")]
    [InlineData("1 2\r\n3\r\n", "1 2\n3")]
    [InlineData("﻿1 2\n3\n", "1 2\n3\n")] // có BOM UTF-8
    [InlineData("Xin chào\n", "Xin chào")]
    public async Task Line_IgnoresTrailingWhitespaceAndBlankLines(string output, string answer) =>
        Assert.Equal(1, (await Check(new LineChecker(), output, answer)).Fraction);

    [Theory]
    [InlineData("1  2\n3\n", "1 2\n3\n")]   // khoảng trắng giữa dòng vẫn tính
    [InlineData(" 1 2\n3\n", "1 2\n3\n")]   // khoảng trắng đầu dòng vẫn tính
    [InlineData("1 2\n\n3\n", "1 2\n3\n")]  // dòng trống ở giữa vẫn tính
    [InlineData("1 2\n", "1 2\n3\n")]
    public async Task Line_RejectsOtherDifferences(string output, string answer) =>
        Assert.Equal(0, (await Check(new LineChecker(), output, answer)).Fraction);

    [Fact]
    public async Task Line_ReportsFirstDifferentLine()
    {
        var r = await Check(new LineChecker(), "a\nb\nX\nd\n", "a\nb\nc\nd\n");
        Assert.Equal(3, r.FirstDiffLine);
        Assert.Contains("Dòng 3", r.Message);
    }

    [Fact]
    public async Task Line_IgnoreCase()
    {
        Assert.Equal(1, (await Check(new LineChecker(ignoreCase: true), "YES\n", "yes\n")).Fraction);
        Assert.Equal(0, (await Check(new LineChecker(), "YES\n", "yes\n")).Fraction);
    }

    // ===== (c) Theo token =====
    [Theory]
    [InlineData("1   2\n\n3", "1 2 3\n")]
    [InlineData("  1\t2\r\n3  ", "1\n2\n3")]
    [InlineData("", "\n  \n")]
    public async Task Token_IgnoresAllWhitespaceLayout(string output, string answer) =>
        Assert.Equal(1, (await Check(new TokenChecker(), output, answer)).Fraction);

    [Theory]
    [InlineData("1 2", "1 2 3")]
    [InlineData("1 2 3 4", "1 2 3")]
    [InlineData("1 2 4", "1 2 3")]
    [InlineData("12 3", "1 23")]
    public async Task Token_RejectsDifferentTokens(string output, string answer) =>
        Assert.Equal(0, (await Check(new TokenChecker(), output, answer)).Fraction);

    [Fact]
    public async Task Token_IgnoreCase() =>
        Assert.Equal(1, (await Check(new TokenChecker(ignoreCase: true), "Yes NO", "YES no")).Fraction);

    // ===== (d) Số thực =====
    [Theory]
    [InlineData("3.1415926", "3.14159265", 1e-6)]
    [InlineData("0.333333", "0.3333333333", 1e-6)]
    [InlineData("1000000.5", "1000000.0", 1e-6)]   // sai số tương đối 5e-7
    [InlineData("1e3 abc", "1000.0000001 abc", 1e-6)]
    [InlineData("-0", "0", 1e-9)]
    public async Task Float_AcceptsWithinEpsilon(string output, string answer, double eps) =>
        Assert.Equal(1, (await Check(new FloatChecker(eps), output, answer)).Fraction);

    [Theory]
    [InlineData("3.14", "3.14159265", 1e-6)]
    [InlineData("1.0 2.0", "1.0 2.1", 1e-3)]
    [InlineData("abc", "abd", 1e-3)]
    [InlineData("1.0", "1.0 2.0", 1e-3)]
    public async Task Float_RejectsOutsideEpsilon(string output, string answer, double eps) =>
        Assert.Equal(0, (await Check(new FloatChecker(eps), output, answer)).Fraction);

    // ===== (e) Checker tùy chỉnh (dùng script Python thay cho checker.exe) =====
    [RequiresToolFact("python")]
    public async Task Custom_UsesScoreFromFirstLine()
    {
        using var t = new TempDir();
        var script = t.File("checker.py", "import sys\nprint('0.5')\nprint('nua so diem')\n");
        var wrapper = CreateWrapper(t, script);
        var r = await Check(new CustomChecker(wrapper, ProcessRunner.Instance), "x", "y");
        Assert.Equal(0.5, r.Fraction, 6);
        Assert.Contains("nua so diem", r.Message);
    }

    [RequiresToolFact("python")]
    public async Task Custom_UsesExitCodeWhenNoScore()
    {
        using var t = new TempDir();
        var script = t.File("checker.py",
            "import sys\nout=open(sys.argv[2]).read().split()\nans=open(sys.argv[3]).read().split()\nsys.exit(0 if out==ans else 1)\n");
        var wrapper = CreateWrapper(t, script);
        Assert.Equal(1, (await Check(new CustomChecker(wrapper, ProcessRunner.Instance), "1 2", "1 2")).Fraction);
        Assert.Equal(0, (await Check(new CustomChecker(wrapper, ProcessRunner.Instance), "1 3", "1 2")).Fraction);
    }

    /// <summary>Tạo file chạy bọc script Python (.cmd trên Windows, shell script trên Unix).</summary>
    private static string CreateWrapper(TempDir t, string script)
    {
        if (OperatingSystem.IsWindows())
            return t.File("checker.cmd", $"@\"{TestTools.Python}\" \"{script}\" %*\r\n");
        var path = t.File("checker.sh", $"#!/bin/sh\nexec {TestTools.Python} \"{script}\" \"$@\"\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    [Fact]
    public void TextFile_DecodesUtf8WithAndWithoutBom()
    {
        var withBom = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("Tổng")).ToArray();
        Assert.Equal("Tổng", Core.IO.TextFile.Decode(withBom));
        Assert.Equal("Tổng", Core.IO.TextFile.Decode(Encoding.UTF8.GetBytes("Tổng")));
    }
}

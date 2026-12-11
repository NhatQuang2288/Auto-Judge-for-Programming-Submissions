using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using AutoJudge.Core.Models;
using AutoJudge.Desktop;

[assembly: AvaloniaTestApplication(typeof(AutoJudge.Desktop.Tests.TestAppBuilder))]

namespace AutoJudge.Desktop.Tests;

public class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont();
}

/// <summary>
/// Kiểm thử giao diện ở chế độ headless: mở cửa sổ thật, nạp kỳ thi mẫu, chấm, mở các cửa sổ phụ
/// và lưu ảnh chụp màn hình vào thư mục screenshots/ cạnh file test để xem lại.
/// </summary>
public class MainWindowTests
{
    private static readonly string Root = FindRoot();
    private static readonly string Shots = Path.Combine(AppContext.BaseDirectory, "screenshots");

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "NQJudge.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }

    private static void Snap(Window w, string name)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Directory.CreateDirectory(Shots);
        w.CaptureRenderedFrame()?.Save(Path.Combine(Shots, name + ".png"));
    }

    private static async Task WaitUntil(Func<bool> condition, int timeoutMs)
    {
        var deadline = DateTime.Now.AddMilliseconds(timeoutMs);
        while (!condition() && DateTime.Now < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(50);
        }
    }

    [AvaloniaFact]
    public async Task SampleContest_LoadsGradesAndShowsAllViews()
    {
        var w = new MainWindow { Width = 1320, Height = 860 };
        w.Show();
        w.LoadContestFile(Path.Combine(Root, "Samples", "KyThiMau.json"));
        Assert.Single(w.CurrentContest.Problems);
        Assert.Equal(8, w.CurrentContest.Submissions.Count);

        w.SelectTab(0);
        Snap(w, "1-de-bai");
        w.SelectTab(1);
        Snap(w, "2-bai-lam");
        w.SelectTab(3);
        Snap(w, "4-cai-dat");

        // Chấm 7 bài (bỏ Pascal nếu máy không có fpc).
        var subs = w.CurrentContest.Submissions
            .Where(s => s.LanguageId != "pascal" || AutoJudge.Core.Execution.ExecutableResolver.Resolve("fpc") is not null)
            .ToList();
        var grading = w.GradeAsync(subs);
        await WaitUntil(() => grading.IsCompleted, 120_000);
        await grading;
        await WaitUntil(() => w.CurrentContest.Results.Count == subs.Count, 5_000);
        w.FlushLogNow();

        var byName = w.CurrentContest.Results.ToDictionary(r => r.Contestant);
        Assert.Equal(Verdict.AC, byName["TS01_AC_cpp"].Verdict);
        Assert.Equal(Verdict.WA, byName["TS02_WA_cpp"].Verdict);
        Assert.Equal(Verdict.TLE, byName["TS03_TLE_cpp"].Verdict);
        Assert.Equal(Verdict.MLE, byName["TS04_MLE_cpp"].Verdict);
        Assert.Equal(Verdict.RE, byName["TS05_RE_cpp"].Verdict);
        Assert.Equal(Verdict.CE, byName["TS06_CE_cpp"].Verdict);
        Assert.True(w.LogLineCount > 10);

        w.SelectTab(2);
        Snap(w, "3-ket-qua");
        w.SelectTab(1);
        Snap(w, "2b-bai-lam-sau-cham");

        var detail = new ResultDetailWindow(byName["TS02_WA_cpp"], w.CurrentContest.Problems[0], JudgeSettings.CreateDefault());
        detail.Show();
        Snap(detail, "5-chi-tiet-WA");
        detail.Close();

        var ce = new ResultDetailWindow(byName["TS06_CE_cpp"], w.CurrentContest.Problems[0], JudgeSettings.CreateDefault());
        ce.Show();
        Snap(ce, "6-chi-tiet-CE");
        ce.Close();

        var edit = new ProblemEditWindow(w.CurrentContest.Problems[0], w.CurrentContest);
        edit.Show();
        Snap(edit, "7-sua-bai");
        edit.Close();
    }
}

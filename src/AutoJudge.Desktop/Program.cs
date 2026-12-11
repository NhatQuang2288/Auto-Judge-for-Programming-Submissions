using Avalonia;
using AutoJudge.Core.Logging;

namespace AutoJudge.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Mọi ngoại lệ chưa xử lý đều được ghi vào file log.
        AppDomain.CurrentDomain.UnhandledException += (_, e) => AppLog.Error("Ngoại lệ chưa xử lý", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AppLog.Error("Ngoại lệ Task chưa được quan sát", e.Exception);
            e.SetObserved();
        };

        AppLog.Info("Khởi động NQJudge");
        // Mở từ Finder thì PATH rất ngắn → lấy PATH của shell đăng nhập để tìm thấy g++/python/fpc/java.
        AutoJudge.Core.Execution.MacEnvironment.EnsureUserPath();
        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            AppLog.Error("NQJudge dừng vì lỗi", ex);
            throw;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}

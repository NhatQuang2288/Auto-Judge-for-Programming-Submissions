using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace AutoJudge.Desktop;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Chạy một thao tác giao diện bất đồng bộ; lỗi được ghi log và báo cho người dùng thay vì làm app crash.</summary>
    public static async Task Guard(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            AutoJudge.Core.Logging.AppLog.Error("Lỗi giao diện", ex);
            var owner = (Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
            if (owner is null) return;
            // .NET nạp thư viện theo đường dẫn lúc khởi động; nếu NQJudge.app bị di chuyển / xóa khi đang chạy
            // thì các thư viện chưa nạp sẽ không tìm thấy nữa.
            if (ex is FileNotFoundException or FileLoadException && !Directory.Exists(AppContext.BaseDirectory))
                await Dialogs.Error(owner, "NQJudge.app đã bị di chuyển hoặc xóa trong lúc đang chạy nên không nạp được thư viện cần thiết.\n\n" +
                    "Hãy lưu kỳ thi (nếu cần), thoát app (⌘Q) rồi mở lại NQJudge.app từ vị trí mới.");
            else
                await Dialogs.Error(owner, $"Đã xảy ra lỗi:\n{ex.Message}\n\nChi tiết trong file log:\n{AutoJudge.Core.Logging.AppLog.CurrentLogFile}");
        }
    }
}

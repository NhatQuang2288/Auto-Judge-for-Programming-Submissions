using System.Collections.ObjectModel;
using System.Collections.Concurrent;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using AutoJudge.Core.Export;
using AutoJudge.Core.Grading;
using AutoJudge.Core.Logging;
using AutoJudge.Core.Models;
using AutoJudge.Core.Persistence;

namespace AutoJudge.Desktop;

/// <summary>
/// Cửa sổ chính: menu (thanh menu macOS), 4 tab (Đề bài, Bài làm, Kết quả, Cài đặt),
/// nhật ký chấm và thanh trạng thái. Mỗi tab nằm trong một file partial riêng.
/// </summary>
public sealed partial class MainWindow : Window
{
    private JudgeSettings _settings;
    private Contest _contest = new();
    private string? _contestPath;
    private bool _dirty;
    private bool _closeConfirmed;
    private CancellationTokenSource? _gradingCts;

    private readonly TabControl _tabs = new();
    private readonly TabItem _problemsTab, _submissionsTab, _resultsTab, _settingsTab;
    private readonly TextBlock _statusText = new() { Text = "Sẵn sàng", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0) };
    private readonly ProgressBar _progress = new() { Minimum = 0, Maximum = 1000, Width = 260, Height = 14, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _progressText = new() { Width = 50, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right };

    // Nhật ký: gom vào hàng đợi rồi đẩy lên giao diện theo chu kỳ để không đơ khi có hàng nghìn dòng.
    private readonly ObservableCollection<LogLine> _logLines = [];
    private readonly ConcurrentQueue<LogLine> _logQueue = new();
    private readonly ListBox _logList = new();
    private readonly DispatcherTimer _logTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private const int MaxLogLines = 5000;

    private readonly List<NativeMenuItem> _busySensitiveMenu = [];

    internal static readonly IBrush LogNormal = new SolidColorBrush(Color.Parse("#D4D4D4"));
    internal static readonly IBrush LogGood = new SolidColorBrush(Color.Parse("#8FD19E"));
    internal static readonly IBrush LogWarn = new SolidColorBrush(Color.Parse("#F0B357"));
    internal static readonly IBrush LogError = new SolidColorBrush(Color.Parse("#FF7B6B"));
    internal static readonly IBrush LogInfo = new SolidColorBrush(Color.Parse("#7FC4FF"));
    internal static readonly IBrush LogDim = new SolidColorBrush(Color.Parse("#8A8A8A"));

    public MainWindow()
    {
        Title = "NQJudge";
        Width = 1320;
        Height = 860;
        MinWidth = 960;
        MinHeight = 620;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        try
        {
            Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://NQJudge/Assets/NQJudge.png")));
        }
        catch (Exception ex)
        {
            AppLog.Warn("Không nạp được icon: " + ex.Message);
        }

        _settings = SettingsRepository.Load();

        _problemsTab = new TabItem { Header = "Đề bài", Content = BuildProblemsTab() };
        _submissionsTab = new TabItem { Header = "Bài làm", Content = BuildSubmissionsTab() };
        _resultsTab = new TabItem { Header = "Kết quả", Content = BuildResultsTab() };
        _settingsTab = new TabItem { Header = "Cài đặt", Content = BuildSettingsTab() };
        _tabs.Items.Add(_problemsTab);
        _tabs.Items.Add(_submissionsTab);
        _tabs.Items.Add(_resultsTab);
        _tabs.Items.Add(_settingsTab);

        // ----- Nhật ký -----
        _logList.ItemsSource = _logLines;
        _logList.Background = new SolidColorBrush(Color.Parse("#1E1E1E"));
        _logList.ItemTemplate = new FuncDataTemplate<LogLine>((_, _) => new SelectableTextBlock
        {
            FontFamily = Ui.Mono,
            FontSize = 12,
            [!TextBlock.TextProperty] = new Binding(nameof(LogLine.Text)),
            [!TextBlock.ForegroundProperty] = new Binding(nameof(LogLine.Brush)),
        });
        _logList.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters =
            {
                new Avalonia.Styling.Setter(PaddingProperty, new Thickness(6, 0)),
                new Avalonia.Styling.Setter(MinHeightProperty, 0d),
            },
        });
        var logPanel = Ui.Titled("Nhật ký chấm", _logList);

        // ----- Thanh trạng thái -----
        var status = new DockPanel { Height = 28, Background = new SolidColorBrush(Color.FromArgb(24, 128, 128, 128)) };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 10, 0) };
        right.Children.Add(_progressText);
        right.Children.Add(_progress);
        DockPanel.SetDock(right, Dock.Right);
        status.Children.Add(right);
        status.Children.Add(_statusText);

        var body = Ui.Split(_tabs, logPanel, vertical: true, sizes: "3*,*");
        var root = new DockPanel();
        var menuBar = new NativeMenuBar(); // chỉ hiện trên Windows/Linux; macOS dùng thanh menu hệ thống
        DockPanel.SetDock(menuBar, Dock.Top);
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(menuBar);
        root.Children.Add(status);
        root.Children.Add(body);
        Content = root;

        NativeMenu.SetMenu(this, BuildMenu());

        // ----- Kéo-thả file/thư mục -----
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);

        _logTimer.Tick += (_, _) => FlushLog();
        _logTimer.Start();

        Opened += (_, _) =>
        {
            Log("NQJudge sẵn sàng. Bắt đầu bằng tab \"Đề bài\" → \"Nạp thư mục đề\" hoặc Tệp → Mở kỳ thi.", LogInfo);
            Log($"Cơ chế chạy bài: {AutoJudge.Core.Execution.ProcessRunner.Mechanism}", LogDim);
            Log($"File log: {AppLog.CurrentLogFile}", LogDim);
            RefreshMechanismLabel();
        };
        Closing += OnClosing;

        RefreshAll();
    }

    // ===================== Menu =====================

    private NativeMenu BuildMenu()
    {
        NativeMenuItem Item(string header, Func<Task> action, string? gesture = null, bool busySensitive = false)
        {
            var item = new NativeMenuItem(header);
            if (gesture is not null) item.Gesture = KeyGesture.Parse(gesture);
            item.Click += async (_, _) => await App.Guard(action);
            if (busySensitive) _busySensitiveMenu.Add(item);
            return item;
        }
        NativeMenuItem Sync(string header, Action action, string? gesture = null, bool busySensitive = false) =>
            Item(header, () => { action(); return Task.CompletedTask; }, gesture, busySensitive);

        var file = new NativeMenu();
        file.Add(Item("Kỳ thi mới", NewContest, "Meta+N", true));
        file.Add(Item("Mở kỳ thi...", OpenContest, "Meta+O", true));
        file.Add(Item("Lưu", () => SaveContest(false), "Meta+S"));
        file.Add(Item("Lưu thành...", () => SaveContest(true), "Meta+Shift+S"));
        file.Add(Item("Đổi tên kỳ thi...", RenameContest));
        file.Add(new NativeMenuItemSeparator());
        file.Add(Item("Xuất Excel (.xlsx)...", ExportExcel, "Meta+E"));
        file.Add(Item("Xuất CSV...", ExportCsv));

        var grading = new NativeMenu();
        grading.Add(Item("Chấm tất cả", () => GradeAsync(_contest.Submissions.ToList()), "Meta+R", true));
        grading.Add(Item("Chấm mục đã chọn", () => GradeAsync(SelectedSubmissions()), "Meta+Shift+R", true));
        grading.Add(Sync("Hủy chấm", CancelGrading, "Meta+OemPeriod"));

        var help = new NativeMenu();
        help.Add(Sync("Mở thư mục log", () => OpenInFinder(AppLog.LogDirectory)));
        help.Add(Sync("Mở thư mục tạm", () => OpenInFinder(_settings.EffectiveTempRoot)));
        help.Add(new NativeMenuItemSeparator());
        help.Add(Item("Giới thiệu NQJudge", () => Dialogs.Info(this,
            "NQJudge 1.0 – chấm bài lập trình thi đấu tự động.\n\n" +
            "Hỗ trợ C, C++, Pascal, Python, Java; bộ test tương thích Themis.\n" +
            $"Cơ chế chạy bài: {AutoJudge.Core.Execution.ProcessRunner.Mechanism}.\n\n" +
            "Trên macOS bài làm chạy trong sandbox: chặn mạng, chỉ được ghi trong thư mục test, " +
            "không đọc được thư mục đề và bài làm. Khi chấm thi quan trọng vẫn nên dùng một tài khoản macOS riêng.")));

        var menu = new NativeMenu();
        menu.Add(new NativeMenuItem("Tệp") { Menu = file });
        menu.Add(new NativeMenuItem("Chấm bài") { Menu = grading });
        menu.Add(new NativeMenuItem("Trợ giúp") { Menu = help });
        return menu;
    }

    private static void OpenInFinder(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var opener = OperatingSystem.IsMacOS() ? "open" : OperatingSystem.IsWindows() ? "explorer" : "xdg-open";
            System.Diagnostics.Process.Start(opener, dir);
        }
        catch (Exception ex)
        {
            AppLog.Error("Không mở được thư mục", ex);
        }
    }

    // ===================== Kỳ thi: mới / mở / lưu =====================

    private async Task<bool> ConfirmDiscardChanges()
    {
        if (!_dirty) return true;
        return await Dialogs.YesNoCancel(this, "Kỳ thi hiện tại có thay đổi chưa lưu. Lưu lại?", "Lưu", "Không lưu") switch
        {
            Choice.Yes => await SaveContest(false),
            Choice.No => true,
            _ => false,
        };
    }

    private async Task NewContest()
    {
        if (IsGrading || !await ConfirmDiscardChanges()) return;
        _contest = new Contest();
        _contestPath = null;
        _dirty = false;
        RefreshAll();
        Log("Đã tạo kỳ thi mới.");
    }

    private async Task OpenContest()
    {
        if (IsGrading || !await ConfirmDiscardChanges()) return;
        var files = await Dialogs.PickFiles(this, "Mở kỳ thi", false, ("Kỳ thi NQJudge", ["*.json"]));
        if (files.Length == 0) return;
        try
        {
            LoadContestFile(files[0]);
        }
        catch (Exception ex)
        {
            AppLog.Error("Mở kỳ thi thất bại", ex);
            await Dialogs.Error(this, "Không mở được file kỳ thi:\n" + ex.Message);
        }
    }

    /// <summary>Mở file kỳ thi (dùng cho menu và test giao diện).</summary>
    internal void LoadContestFile(string path)
    {
        _contest = ContestRepository.Load(path);
        _contestPath = path;
        _dirty = false;
        RefreshAll();
        Log($"Đã mở kỳ thi \"{_contest.Name}\" ({_contest.Problems.Count} bài, {_contest.Submissions.Count} bài làm, {_contest.Results.Count} kết quả).", LogGood);
        var missing = _contest.Problems.SelectMany(p => p.Tests).Count(t => !File.Exists(t.InputPath) || !File.Exists(t.OutputPath));
        if (missing > 0) Log($"Cảnh báo: {missing} test không còn tìm thấy file. Hãy nạp lại bộ test.", LogWarn);
    }

    private async Task<bool> SaveContest(bool saveAs)
    {
        var path = _contestPath;
        if (saveAs || path is null)
        {
            path = await Dialogs.SaveFile(this, "Lưu kỳ thi", SafeFileName(_contest.Name) + ".json", "Kỳ thi NQJudge", "json");
            if (path is null) return false;
        }
        try
        {
            ContestRepository.Save(_contest, path);
            _contestPath = path;
            _dirty = false;
            UpdateTitle();
            Log($"Đã lưu kỳ thi: {path}", LogGood);
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error("Lưu kỳ thi thất bại", ex);
            await Dialogs.Error(this, "Không lưu được kỳ thi:\n" + ex.Message);
            return false;
        }
    }

    private async Task RenameContest()
    {
        var name = await Dialogs.Prompt(this, "Đổi tên kỳ thi", "Tên kỳ thi:", _contest.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        _contest.Name = name;
        MarkDirty();
    }

    private static string SafeFileName(string name) =>
        string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == ':' ? '_' : c));

    // ===================== Xuất kết quả =====================

    private async Task ExportExcel()
    {
        if (_contest.Results.Count == 0) { await Dialogs.Info(this, "Chưa có kết quả để xuất."); return; }
        var path = await Dialogs.SaveFile(this, "Xuất Excel", SafeFileName(_contest.Name) + "_KetQua.xlsx", "Excel", "xlsx");
        if (path is null) return;
        try
        {
            ExcelExporter.Export(_contest, path);
            Log($"Đã xuất Excel: {path}", LogGood);
        }
        catch (Exception ex)
        {
            AppLog.Error("Xuất Excel thất bại", ex);
            await Dialogs.Error(this, "Không xuất được Excel (file có đang mở?):\n" + ex.Message);
        }
    }

    private async Task ExportCsv()
    {
        if (_contest.Results.Count == 0) { await Dialogs.Info(this, "Chưa có kết quả để xuất."); return; }
        var path = await Dialogs.SaveFile(this, "Xuất CSV", SafeFileName(_contest.Name) + "_BangDiem.csv", "CSV", "csv");
        if (path is null) return;
        try
        {
            CsvExporter.ExportScoreboard(_contest, path);
            var detail = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + "_ChiTiet.csv");
            CsvExporter.ExportDetails(_contest, detail);
            Log($"Đã xuất CSV: {path} (chi tiết: {Path.GetFileName(detail)})", LogGood);
        }
        catch (Exception ex)
        {
            AppLog.Error("Xuất CSV thất bại", ex);
            await Dialogs.Error(this, "Không xuất được CSV:\n" + ex.Message);
        }
    }

    // ===================== Hỗ trợ test giao diện =====================

    internal Contest CurrentContest => _contest;
    internal void SelectTab(int index) => _tabs.SelectedIndex = index;
    internal void FlushLogNow() => FlushLog();
    internal int LogLineCount => _logLines.Count;

        // ===================== Trạng thái chung =====================

    private bool IsGrading => _gradingCts is not null;

    private void MarkDirty()
    {
        _dirty = true;
        UpdateTitle();
    }

    private void UpdateTitle() =>
        Title = $"NQJudge – {_contest.Name}{(_dirty ? " •" : "")}{(_contestPath is null ? "" : "  —  " + _contestPath)}";

    private void RefreshAll()
    {
        UpdateTitle();
        RefreshProblems();
        RefreshSubmissions();
        RefreshResults();
    }

    private void SetBusy(bool busy)
    {
        _problemsPanel.IsEnabled = !busy;
        _settingsPanel.IsEnabled = !busy;
        foreach (var m in _busySensitiveMenu) m.IsEnabled = !busy;
        foreach (var b in _submissionEditButtons) b.IsEnabled = !busy;
        _btnCancel.IsEnabled = busy;
        if (!busy) _statusText.Text = "Sẵn sàng";
    }

    // ===================== Nhật ký =====================

    internal void Log(string message, IBrush? brush = null) =>
        _logQueue.Enqueue(new LogLine($"[{DateTime.Now:HH:mm:ss}] {message}", brush ?? LogNormal));

    private void FlushLog()
    {
        if (_logQueue.IsEmpty) return;
        int count = 0;
        while (count++ < 2000 && _logQueue.TryDequeue(out var line)) _logLines.Add(line);
        while (_logLines.Count > MaxLogLines) _logLines.RemoveAt(0);
        if (_logLines.Count > 0) _logList.ScrollIntoView(_logLines[^1]);
    }

    private static IBrush BrushOf(GradingEventKind kind, Verdict? verdict = null) => kind switch
    {
        GradingEventKind.Error => LogError,
        GradingEventKind.Warning => LogWarn,
        GradingEventKind.Compile => LogInfo,
        GradingEventKind.SubmissionDone => verdict == Verdict.AC ? LogGood : LogWarn,
        GradingEventKind.Test => verdict == Verdict.AC ? LogGood : LogError,
        _ => LogNormal,
    };

    // ===================== Kéo-thả =====================

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = !IsGrading && e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        if (IsGrading) return;
        var paths = e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray() ?? [];
        if (paths.Length == 0) return;
        await App.Guard(async () =>
        {
            if (_tabs.SelectedItem == _problemsTab) await DropOnProblems(paths);
            else await AddSubmissionPaths(paths);
        });
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeConfirmed) return;
        e.Cancel = true; // hỏi bất đồng bộ rồi tự đóng lại
        if (IsGrading)
        {
            if (!await Dialogs.Confirm(this, "Đang chấm bài. Hủy và thoát?")) return;
            _gradingCts?.Cancel();
        }
        if (!await ConfirmDiscardChanges()) return;
        SaveSettingsQuietly();
        AppLog.Info("Thoát NQJudge");
        _closeConfirmed = true;
        Close();
    }
}

using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using AutoJudge.Core.Compilation;
using AutoJudge.Core.Execution;
using AutoJudge.Core.Logging;
using AutoJudge.Core.Models;
using AutoJudge.Core.Persistence;

namespace AutoJudge.Desktop;

/// <summary>Tab "Cài đặt": compiler từng ngôn ngữ, lệnh biên dịch/chạy, số luồng chấm, sandbox...</summary>
public sealed partial class MainWindow
{
    private Control _settingsPanel = null!;
    private DataGrid _langGrid = null!;
    private ObservableCollection<LanguageConfig> _langItems = null!;
    private NumericUpDown _numThreads = null!, _numCompileTimeout = null!, _numOutputLimit = null!, _numCheckerTimeout = null!, _numWall = null!;
    private CheckBox _chkSequential = null!, _chkKeepTemp = null!, _chkSandbox = null!;
    private TextBox _txtTempRoot = null!;
    private TextBlock _mechanismLabel = null!;

    private Control BuildSettingsTab()
    {
        // ----- Bảng ngôn ngữ (sửa trực tiếp trong bảng) -----
        _langGrid = Ui.Grid(
            Ui.Column("Id", nameof(LanguageConfig.Id), 70, readOnly: false),
            Ui.Column("Tên", nameof(LanguageConfig.DisplayName), 90, readOnly: false),
            Ui.Column("Đuôi file", nameof(LanguageConfig.Extensions), 110, readOnly: false),
            Ui.Column("Compiler / interpreter", nameof(LanguageConfig.CompilerPath), 190, readOnly: false),
            Ui.Column("Tham số biên dịch", nameof(LanguageConfig.CompileArgs), 0, readOnly: false),
            Ui.Column("Lệnh chạy", nameof(LanguageConfig.RunPath), 90, readOnly: false),
            Ui.Column("Tham số chạy", nameof(LanguageConfig.RunArgs), 200, readOnly: false),
            Ui.Column("Tiến trình tối đa", nameof(LanguageConfig.MaxProcesses), 90, readOnly: false),
            Ui.Column("Bộ nhớ thêm (MB)", nameof(LanguageConfig.MemoryOverheadMb), 90, readOnly: false));
        _langGrid.IsReadOnly = false;
        _langGrid.Height = 250;
        BindLanguages();

        var langButtons = Ui.Toolbar(
            Ui.Button("Kiểm tra compiler (dòng chọn)", () => CheckCompilersAsync(selectedOnly: true)),
            Ui.Button("Kiểm tra tất cả", () => CheckCompilersAsync(selectedOnly: false)),
            Ui.Button("Chọn file compiler...", BrowseCompiler),
            Ui.Button("Thêm ngôn ngữ", () => _langItems.Add(new LanguageConfig { Id = "lang" + (_langItems.Count + 1), DisplayName = "Ngôn ngữ mới", RunPath = "{exe}" })),
            Ui.Button("Xóa ngôn ngữ", async () =>
            {
                if (_langGrid.SelectedItem is LanguageConfig l && await Dialogs.Confirm(this, $"Xóa ngôn ngữ {l.DisplayName}?"))
                    _langItems.Remove(l);
            }),
            Ui.Button("Khôi phục mặc định", async () =>
            {
                if (!await Dialogs.Confirm(this, "Khôi phục cấu hình ngôn ngữ về mặc định (tự dò GCC Homebrew nếu có)?")) return;
                _settings.Languages = CompilerFactory.DefaultLanguages().ToList();
                BindLanguages();
            }));

        var help = Ui.Hint(
            "Placeholder: {src} file nguồn, {exe} file chạy, {dir} thư mục build, {name} tên file không đuôi, {compiler} đường dẫn compiler, " +
            "{mem} giới hạn bộ nhớ (MB), {include} thư mục chứa bits/stdc++.h cho Apple clang. Dùng dấu \" để nhóm tham số có khoảng trắng. " +
            "Tiến trình tối đa: 1 = chặn tạo tiến trình con (khuyến nghị), 0 = không giới hạn (Java). Bộ nhớ thêm: cộng vào giới hạn bộ nhớ cho runtime (vd JVM). " +
            "Double-click một ô để sửa.");


        // ----- Cấu hình chấm -----
        _numThreads = new NumericUpDown { Minimum = 1, Maximum = 64, Increment = 1, FormatString = "0", Width = 130 };
        _numCompileTimeout = new NumericUpDown { Minimum = 1, Maximum = 600, Increment = 1, FormatString = "0", Width = 130 };
        _numOutputLimit = new NumericUpDown { Minimum = 1, Maximum = 4096, Increment = 16, FormatString = "0", Width = 130 };
        _numCheckerTimeout = new NumericUpDown { Minimum = 1, Maximum = 600, Increment = 1, FormatString = "0", Width = 130 };
        _numWall = new NumericUpDown { Minimum = 1, Maximum = 10, Increment = 0.5m, FormatString = "0.0", Width = 130 };
        _chkSequential = new CheckBox { Content = "Chấm tuần tự để đo thời gian chính xác (bỏ qua số luồng)" };
        _chkKeepTemp = new CheckBox { Content = "Giữ lại thư mục tạm sau khi chấm (để debug)" };
        _chkSandbox = new CheckBox { Content = "Chạy bài trong sandbox của macOS: chặn mạng, chỉ được ghi trong thư mục test, không đọc được thư mục đề và bài làm (khuyến nghị)" };
        _txtTempRoot = new TextBox { Width = 420, Watermark = "Mặc định: thư mục tạm của hệ thống / AutoJudge" };
        _mechanismLabel = Ui.Hint("");

        var form = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"), Margin = new Thickness(4) };
        int row = 0;
        void Row(string label, Control control, string? note = null)
        {
            form.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var l = Ui.Text(label);
            Grid.SetRow(l, row);
            Grid.SetRow(control, row);
            Grid.SetColumn(control, 1);
            control.Margin = new Thickness(4, 3);
            control.HorizontalAlignment = HorizontalAlignment.Left;
            form.Children.Add(l);
            form.Children.Add(control);
            if (note is not null)
            {
                var n = Ui.Hint(note);
                Grid.SetRow(n, row);
                Grid.SetColumn(n, 2);
                form.Children.Add(n);
            }
            row++;
        }
        void Wide(Control control)
        {
            form.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(control, row++);
            Grid.SetColumn(control, 1);
            Grid.SetColumnSpan(control, 2);
            control.Margin = new Thickness(4, 3);
            form.Children.Add(control);
        }
        Row("Số luồng chấm song song:", _numThreads, $"Mặc định = số nhân CPU / 2 ({Math.Max(1, Environment.ProcessorCount / 2)}). Chạy song song có thể làm đo thời gian kém chính xác.");
        Wide(_chkSequential);
        Row("Thời gian biên dịch tối đa (giây):", _numCompileTimeout);
        Row("Giới hạn kích thước output (MB):", _numOutputLimit);
        Row("Wall-clock = hệ số × time limit:", _numWall, "Chống chương trình ngủ / chờ input (khuyến nghị 2–3).");
        Row("Thời gian tối đa checker (giây):", _numCheckerTimeout);
        var tempRow = new StackPanel { Orientation = Orientation.Horizontal };
        tempRow.Children.Add(_txtTempRoot);
        tempRow.Children.Add(Ui.Button("...", async () =>
        {
            if (await Dialogs.PickFolder(this, "Chọn thư mục tạm", _settings.EffectiveTempRoot) is { } d) _txtTempRoot.Text = d;
        }));
        Row("Thư mục tạm:", tempRow);
        Wide(_chkKeepTemp);
        Wide(_chkSandbox);
        Wide(_mechanismLabel);
        LoadGeneralSettings();

        var saveBar = Ui.Toolbar(
            Ui.Button("Lưu cài đặt", async () =>
            {
                if (await SaveSettings()) Log($"Đã lưu cài đặt: {SettingsRepository.DefaultPath}", LogGood);
            }),
            Ui.Hint($"Cài đặt lưu tại {SettingsRepository.DefaultPath} (tự lưu khi thoát)"));

        var stack = new StackPanel { Margin = new Thickness(6), Spacing = 2 };
        stack.Children.Add(Ui.Text("Ngôn ngữ & compiler", bold: true));
        stack.Children.Add(langButtons);
        stack.Children.Add(help);
        stack.Children.Add(_langGrid);
        stack.Children.Add(new Border { Height = 12 });
        stack.Children.Add(Ui.Text("Cấu hình chấm", bold: true));
        stack.Children.Add(form);
        stack.Children.Add(saveBar);
        _settingsPanel = stack;
        return new ScrollViewer { Content = stack, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }

    private void BindLanguages()
    {
        _langItems = new ObservableCollection<LanguageConfig>(_settings.Languages);
        _langItems.CollectionChanged += (_, _) => _settings.Languages = _langItems.ToList();
        _langGrid.ItemsSource = _langItems;
    }

    private void RefreshMechanismLabel() =>
        _mechanismLabel.Text = $"Cơ chế chạy bài hiện tại: {ProcessRunner.Mechanism}";

    private void LoadGeneralSettings()
    {
        _numThreads.Value = Math.Clamp(_settings.MaxParallelism, 1, 64);
        _chkSequential.IsChecked = _settings.SequentialForTiming;
        _chkKeepTemp.IsChecked = _settings.KeepTempDirectories;
        _chkSandbox.IsChecked = _settings.UseSandbox;
        _chkSandbox.IsVisible = OperatingSystem.IsMacOS();
        _numCompileTimeout.Value = Math.Clamp(_settings.CompileTimeoutMs / 1000, 1, 600);
        _numOutputLimit.Value = Math.Clamp(_settings.OutputLimitMb, 1, 4096);
        _numCheckerTimeout.Value = Math.Clamp(_settings.CheckerTimeoutMs / 1000, 1, 600);
        _numWall.Value = (decimal)Math.Clamp(_settings.WallClockMultiplier, 1, 10);
        _txtTempRoot.Text = _settings.TempRoot;
    }

    /// <summary>Đọc giá trị trên giao diện vào cấu hình (gọi trước khi chấm / lưu).</summary>
    private void ApplyGeneralSettings()
    {
        _langGrid.CommitEdit();
        _settings.Languages = _langItems.ToList();
        _settings.MaxParallelism = (int)(_numThreads.Value ?? 1);
        _settings.SequentialForTiming = _chkSequential.IsChecked == true;
        _settings.KeepTempDirectories = _chkKeepTemp.IsChecked == true;
        _settings.UseSandbox = _chkSandbox.IsChecked == true;
        _settings.CompileTimeoutMs = (int)(_numCompileTimeout.Value ?? 10) * 1000;
        _settings.OutputLimitMb = (int)(_numOutputLimit.Value ?? 64);
        _settings.CheckerTimeoutMs = (int)(_numCheckerTimeout.Value ?? 10) * 1000;
        _settings.WallClockMultiplier = (double)(_numWall.Value ?? 2.5m);
        _settings.TempRoot = _txtTempRoot.Text?.Trim() ?? "";
    }

    private async Task<bool> SaveSettings()
    {
        try
        {
            ApplyGeneralSettings();
            SettingsRepository.Save(_settings);
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error("Lưu cài đặt thất bại", ex);
            await Dialogs.Error(this, "Không lưu được cài đặt:\n" + ex.Message);
            return false;
        }
    }

    private void SaveSettingsQuietly()
    {
        try
        {
            ApplyGeneralSettings();
            SettingsRepository.Save(_settings);
        }
        catch (Exception ex)
        {
            AppLog.Error("Lưu cài đặt khi thoát thất bại", ex);
        }
    }

    private async Task BrowseCompiler()
    {
        if (_langGrid.SelectedItem is not LanguageConfig lang)
        {
            await Dialogs.Info(this, "Hãy chọn một dòng ngôn ngữ trước.");
            return;
        }
        var files = await Dialogs.PickFiles(this, $"Chọn compiler cho {lang.DisplayName}", false);
        if (files.Length == 0) return;
        lang.CompilerPath = files[0];
        var index = _langItems.IndexOf(lang);
        _langItems[index] = lang.Clone(); // thay phần tử để DataGrid vẽ lại dòng
    }

    /// <summary>Chạy "compiler --version" để kiểm tra cấu hình.</summary>
    private async Task CheckCompilersAsync(bool selectedOnly)
    {
        ApplyGeneralSettings();
        var langs = selectedOnly
            ? (_langGrid.SelectedItem is LanguageConfig l ? [l] : new List<LanguageConfig>())
            : _settings.Languages.ToList();
        if (langs.Count == 0)
        {
            await Dialogs.Info(this, "Hãy chọn một dòng ngôn ngữ.");
            return;
        }
        foreach (var lang in langs)
        {
            var resolved = ExecutableResolver.Resolve(lang.CompilerPath);
            Log($"Kiểm tra {lang.DisplayName}: {lang.CompilerPath} {lang.VersionArgs}" + (resolved is null ? "" : $"  →  {resolved}"), LogInfo);
            try
            {
                var r = await CompilerFactory.Create(lang, ProcessRunner.Instance).CheckVersionAsync(CancellationToken.None);
                if (r.Status == RunStatus.FailedToStart)
                {
                    Log($"  ✗ {r.ErrorMessage}", LogError);
                    continue;
                }
                var lines = (r.StdoutText + "\n" + r.StderrText).Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                var first = lines.FirstOrDefault() ?? "(không có output)";
                Log(r.ExitCode == 0 ? $"  ✓ {first}" : $"  ✗ exit code {r.ExitCode}: {first}", r.ExitCode == 0 ? LogGood : LogError);
            }
            catch (Exception ex)
            {
                Log($"  ✗ {ex.Message}", LogError);
            }
        }
    }
}

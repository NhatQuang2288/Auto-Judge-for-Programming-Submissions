using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using AutoJudge.Core.Checking;
using AutoJudge.Core.IO;
using AutoJudge.Core.Models;

namespace AutoJudge.Desktop;

/// <summary>Thêm / sửa cấu hình một bài: giới hạn, kiểu nhập xuất, checker, điểm từng test. Trả về true nếu bấm Đồng ý.</summary>
internal sealed class ProblemEditWindow : Window
{
    private readonly Problem _problem;
    private readonly Contest _contest;
    private List<EditableTestRow> _rows = [];

    private readonly TextBox _code = new() { Width = 180 };
    private readonly TextBox _name = new() { Width = 360 };
    private readonly TextBox _testsDir = new() { Width = 420 };
    private readonly NumericUpDown _time = new() { Minimum = 1, Maximum = 600_000, Increment = 100, FormatString = "0", Width = 150 };
    private readonly NumericUpDown _memory = new() { Minimum = 1, Maximum = 65_536, Increment = 64, FormatString = "0", Width = 150 };
    private readonly RadioButton _stdio = new() { Content = "stdin / stdout", GroupName = "io" };
    private readonly RadioButton _fileIo = new() { Content = "Đọc/ghi file:", GroupName = "io" };
    private readonly TextBox _inFile = new() { Width = 130 };
    private readonly TextBox _outFile = new() { Width = 130 };
    private readonly ComboBox _checker = new() { Width = 240 };
    private readonly CheckBox _ignoreCase = new() { Content = "Không phân biệt hoa thường" };
    private readonly TextBox _epsilon = new() { Width = 120 };
    private readonly TextBox _customChecker = new() { Width = 380 };
    private readonly ComboBox _scoring = new() { Width = 240 };
    private readonly NumericUpDown _total = new() { Minimum = 0, Maximum = 100_000, Increment = 1, FormatString = "0.##", Width = 150 };
    private readonly DataGrid _grid;
    private readonly TextBlock _error = new() { Foreground = Avalonia.Media.Brushes.IndianRed, TextWrapping = Avalonia.Media.TextWrapping.Wrap };

    public ProblemEditWindow(Problem problem, Contest contest)
    {
        _problem = problem;
        _contest = contest;
        Title = $"Cấu hình bài {problem.Code}";
        Width = 860;
        Height = 780;
        MinWidth = 720;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _checker.ItemsSource = Enum.GetValues<CheckerKind>().Select(CheckerFactory.DisplayName).ToList();
        _scoring.ItemsSource = new[] { "Chia đều tổng điểm", "Điểm riêng từng test" };

        _grid = Ui.Grid(
            Ui.Column("Test", nameof(EditableTestRow.Name), 120),
            Ui.Column("Input", nameof(EditableTestRow.Input)),
            Ui.Column("Điểm", nameof(EditableTestRow.Score), 90, readOnly: false),
            Ui.Column("TL riêng (ms)", nameof(EditableTestRow.TimeLimit), 120, readOnly: false),
            Ui.Column("ML riêng (MB)", nameof(EditableTestRow.MemoryLimit), 120, readOnly: false));
        _grid.IsReadOnly = false;

        var form = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(12, 8) };
        int row = 0;
        void Row(string label, Control c)
        {
            form.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var l = Ui.Text(label);
            Grid.SetRow(l, row);
            Grid.SetRow(c, row);
            Grid.SetColumn(c, 1);
            c.Margin = new Thickness(4, 3);
            c.HorizontalAlignment = HorizontalAlignment.Left;
            form.Children.Add(l);
            form.Children.Add(c);
            row++;
        }
        static StackPanel Flow(params Control[] cs)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            foreach (var c in cs) { c.VerticalAlignment = VerticalAlignment.Center; p.Children.Add(c); }
            return p;
        }

        Row("Mã bài (= tên file bài làm):", _code);
        Row("Tên bài:", _name);
        Row("Thư mục test:", Flow(_testsDir,
            Ui.Button("...", async () => { if (await Dialogs.PickFolder(this, "Chọn thư mục test", _testsDir.Text) is { } d) { _testsDir.Text = d; Rescan(); } }),
            Ui.Button("Quét", Rescan)));
        Row("Giới hạn thời gian (ms):", _time);
        Row("Giới hạn bộ nhớ (MB):", _memory);
        Row("Nhập / xuất:", Flow(_stdio, _fileIo, Ui.Text("input"), _inFile, Ui.Text("output"), _outFile));
        Row("So sánh output:", Flow(_checker, _ignoreCase));
        Row("Sai số epsilon:", Flow(_epsilon, Ui.Hint("đúng nếu sai số tuyệt đối HOẶC tương đối ≤ epsilon")));
        Row("Checker tùy chỉnh:", Flow(_customChecker, Ui.Button("...", async () =>
        {
            var f = await Dialogs.PickFiles(this, "Chọn checker", false);
            if (f.Length > 0) _customChecker.Text = f[0];
        })));
        Row("", Ui.Hint("checker <input> <output thí sinh> <đáp án>: exit code 0 = đúng, hoặc in điểm 0..1 ở dòng đầu stdout."));
        Row("Cách tính điểm:", Flow(_scoring, Ui.Text("Tổng điểm"), _total));

        var ok = new Button { Content = "Đồng ý", IsDefault = true, MinWidth = 90 };
        var cancel = new Button { Content = "Hủy", IsCancel = true, MinWidth = 90 };
        ok.Click += (_, _) => { if (Save()) Close(true); };
        cancel.Click += (_, _) => Close(false);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 6, Margin = new Thickness(12) };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);

        var bottom = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        bottom.Children.Add(new Border { Padding = new Thickness(12, 0), Child = _error, VerticalAlignment = VerticalAlignment.Center });

        var root = new DockPanel();
        DockPanel.SetDock(form, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(form);
        root.Children.Add(bottom);
        root.Children.Add(new Border { Margin = new Thickness(12, 0), Child = Ui.Titled("Các test (sửa điểm / giới hạn riêng: double-click ô)", _grid) });
        Content = root;

        LoadValues();
        _stdio.IsCheckedChanged += (_, _) => UpdateEnabled();
        _checker.SelectionChanged += (_, _) => UpdateEnabled();
        _scoring.SelectionChanged += (_, _) => { UpdateEnabled(); FillGrid(); };
        _total.ValueChanged += (_, _) => { if (!PerTest) FillGrid(); };
        _code.TextChanged += (_, _) =>
        {
            _inFile.Watermark = (_code.Text ?? "").Trim().ToUpperInvariant() + ".INP";
            _outFile.Watermark = (_code.Text ?? "").Trim().ToUpperInvariant() + ".OUT";
        };
        UpdateEnabled();
    }

    private bool PerTest => _scoring.SelectedIndex == 1;
    private CheckerKind CurrentChecker => (CheckerKind)Math.Max(0, _checker.SelectedIndex);

    private void LoadValues()
    {
        var p = _problem;
        _code.Text = p.Code;
        _name.Text = p.Name;
        _testsDir.Text = p.TestsDirectory;
        _time.Value = Math.Clamp(p.TimeLimitMs, 1, 600_000);
        _memory.Value = Math.Clamp(p.MemoryLimitMb, 1, 65_536);
        _stdio.IsChecked = p.IoMode == IoMode.Stdio;
        _fileIo.IsChecked = p.IoMode == IoMode.File;
        _inFile.Text = p.InputFileName;
        _outFile.Text = p.OutputFileName;
        _inFile.Watermark = p.Code + ".INP";
        _outFile.Watermark = p.Code + ".OUT";
        _checker.SelectedIndex = (int)p.Checker;
        _ignoreCase.IsChecked = p.IgnoreCase;
        _epsilon.Text = p.FloatEpsilon.ToString("G", CultureInfo.InvariantCulture);
        _customChecker.Text = p.CustomCheckerPath;
        _scoring.SelectedIndex = p.ScoringMode == ScoringMode.Equal ? 0 : 1;
        _total.Value = (decimal)Math.Clamp(p.TotalScore, 0, 100_000);
        _rows = p.Tests.Select(t => new EditableTestRow
        {
            Test = new TestCase { Name = t.Name, InputPath = t.InputPath, OutputPath = t.OutputPath, Score = t.Score, TimeLimitMs = t.TimeLimitMs, MemoryLimitMb = t.MemoryLimitMb },
        }).ToList();
        FillGrid();
    }

    /// <summary>Đổ dữ liệu vào bảng test; khi chia đều thì cột điểm chỉ để xem.</summary>
    private void FillGrid()
    {
        _grid.CommitEdit();
        double equal = (double)(_total.Value ?? 0) / Math.Max(1, _rows.Count);
        foreach (var r in _rows)
        {
            r.Score = (PerTest ? r.Test.Score : equal).ToString("0.###", CultureInfo.InvariantCulture);
            r.TimeLimit = r.Test.TimeLimitMs?.ToString() ?? "";
            r.MemoryLimit = r.Test.MemoryLimitMb?.ToString() ?? "";
        }
        _grid.Columns[2].IsReadOnly = !PerTest;
        _grid.ItemsSource = null;
        _grid.ItemsSource = _rows;
    }

    private void UpdateEnabled()
    {
        _inFile.IsEnabled = _outFile.IsEnabled = _fileIo.IsChecked == true;
        var k = CurrentChecker;
        _ignoreCase.IsEnabled = k is CheckerKind.IgnoreTrailingWhitespace or CheckerKind.Tokens;
        _epsilon.IsEnabled = k == CheckerKind.Float;
        _customChecker.IsEnabled = k == CheckerKind.Custom;
        _total.IsEnabled = !PerTest;
    }

    private void Rescan()
    {
        var dir = (_testsDir.Text ?? "").Trim();
        if (!Directory.Exists(dir)) { _error.Text = "Thư mục test không tồn tại."; return; }
        var old = _rows.ToDictionary(r => r.Name, StringComparer.OrdinalIgnoreCase);
        _rows = TestLoader.ScanTests(dir, (_code.Text ?? "").Trim()).Select(t =>
        {
            if (old.TryGetValue(t.Name, out var o)) { t.Score = o.Test.Score; t.TimeLimitMs = o.Test.TimeLimitMs; t.MemoryLimitMb = o.Test.MemoryLimitMb; }
            return new EditableTestRow { Test = t };
        }).ToList();
        _error.Text = _rows.Count == 0 ? "Không tìm thấy test nào trong thư mục." : "";
        FillGrid();
    }

    /// <summary>Kiểm tra và ghi vào bài. Trả về false (và báo lỗi) nếu dữ liệu chưa hợp lệ.</summary>
    private bool Save()
    {
        _grid.CommitEdit();
        _error.Text = "";
        var code = (_code.Text ?? "").Trim().ToUpperInvariant();
        if (code.Length == 0 || code.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || code.Contains(' ') || code.Contains('/'))
            return Fail("Mã bài không hợp lệ (không để trống, không chứa khoảng trắng hoặc ký tự đặc biệt).");
        var other = _contest.FindProblem(code);
        if (other is not null && other != _problem) return Fail($"Đã có bài mã {code}.");
        if (!double.TryParse((_epsilon.Text ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var eps) || eps < 0)
            return Fail("Epsilon không hợp lệ (vd 1e-6 hoặc 0.000001).");
        if (CurrentChecker == CheckerKind.Custom && !File.Exists((_customChecker.Text ?? "").Trim()))
            return Fail("Hãy chọn file checker tùy chỉnh.");

        foreach (var r in _rows)
        {
            if (PerTest)
            {
                if (!double.TryParse(r.Score.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) || s < 0)
                    return Fail($"Điểm của {r.Name} không hợp lệ.");
                r.Test.Score = s;
            }
            r.Test.TimeLimitMs = int.TryParse(r.TimeLimit.Trim(), out var tl) && tl > 0 ? tl : null;
            r.Test.MemoryLimitMb = int.TryParse(r.MemoryLimit.Trim(), out var ml) && ml > 0 ? ml : null;
        }

        var p = _problem;
        p.Code = code;
        p.Name = (_name.Text ?? "").Trim();
        p.TestsDirectory = (_testsDir.Text ?? "").Trim();
        p.TimeLimitMs = (int)(_time.Value ?? 1000);
        p.MemoryLimitMb = (int)(_memory.Value ?? 256);
        p.IoMode = _stdio.IsChecked == true ? IoMode.Stdio : IoMode.File;
        p.InputFileName = (_inFile.Text ?? "").Trim();
        p.OutputFileName = (_outFile.Text ?? "").Trim();
        p.Checker = CurrentChecker;
        p.IgnoreCase = _ignoreCase.IsChecked == true;
        p.FloatEpsilon = eps;
        p.CustomCheckerPath = (_customChecker.Text ?? "").Trim();
        p.ScoringMode = PerTest ? ScoringMode.PerTest : ScoringMode.Equal;
        p.Tests = _rows.Select(r => r.Test).ToList();
        p.TotalScore = PerTest ? p.Tests.Sum(t => t.Score) : (double)(_total.Value ?? 0);
        return true;
    }

    private bool Fail(string message)
    {
        _error.Text = message;
        return false;
    }
}

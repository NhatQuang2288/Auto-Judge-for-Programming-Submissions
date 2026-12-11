using Avalonia.Controls;
using Avalonia.Media;
using AutoJudge.Core.Checking;
using AutoJudge.Core.IO;
using AutoJudge.Core.Logging;
using AutoJudge.Core.Models;

namespace AutoJudge.Desktop;

/// <summary>Tab "Đề bài": danh sách bài, nạp bộ test, xem trước test.</summary>
public sealed partial class MainWindow
{
    private Control _problemsPanel = null!;
    private DataGrid _problemGrid = null!;
    private DataGrid _testGrid = null!;
    private TextBox _inputPreview = null!;
    private TextBox _answerPreview = null!;

    private const int PreviewBytes = 64 * 1024;

    private Control BuildProblemsTab()
    {
        _problemGrid = Ui.Grid(
            Ui.Column("Mã bài", nameof(ProblemRow.Code), 90),
            Ui.Column("Tên bài", nameof(ProblemRow.Name), 160),
            Ui.Column("TL (ms)", nameof(ProblemRow.TimeLimit), 90),
            Ui.Column("ML (MB)", nameof(ProblemRow.MemoryLimit), 90),
            Ui.Column("Nhập / xuất", nameof(ProblemRow.Io), 170),
            Ui.Column("So sánh", nameof(ProblemRow.Checker), 210),
            Ui.Column("Số test", nameof(ProblemRow.TestCount), 85),
            Ui.Column("Điểm", nameof(ProblemRow.MaxScore), 75));
        _problemGrid.SelectionChanged += (_, _) => ShowTestsOfSelectedProblem();
        _problemGrid.DoubleTapped += async (_, _) => await App.Guard(EditProblem);

        _testGrid = Ui.Grid(
            Ui.Column("Test", nameof(TestRow.Name), 100),
            Ui.Column("Input", nameof(TestRow.Input)),
            Ui.Column("Đáp án", nameof(TestRow.Output)),
            Ui.Column("Điểm", nameof(TestRow.Score), 70),
            Ui.Column("TL riêng", nameof(TestRow.TimeLimit), 90));
        _testGrid.SelectionChanged += (_, _) => ShowSelectedTestPreview();

        _inputPreview = Ui.ReadOnlyText();
        _answerPreview = Ui.ReadOnlyText();
        var previews = Ui.Split(Ui.Titled("Input", _inputPreview), Ui.Titled("Đáp án", _answerPreview));
        var right = Ui.Split(_testGrid, previews, vertical: true);
        var split = Ui.Split(_problemGrid, right, sizes: "5*,4*");

        var importMenu = new MenuFlyout();
        importMenu.Items.Add(MenuItem("Từ thư mục (cấu trúc Themis hoặc file phẳng)...", () => ImportTestsFromFolder()));
        importMenu.Items.Add(MenuItem("Từ nhiều file (1.in, 1.out, ...)...", () => ImportTestsFromFiles()));
        importMenu.Items.Add(MenuItem("Từ file .zip...", () => ImportTestsFromZip()));
        var btnImport = new Button { Content = "Nạp bộ test ▾", Flyout = importMenu };
        ToolTip.SetTip(btnImport, "Nạp bộ test cho bài đang chọn");

        var toolbar = Ui.Toolbar(
            Ui.Button("Thêm bài", AddProblem),
            Ui.Button("Sửa", EditProblem),
            Ui.Button("Xóa", DeleteProblem),
            Ui.Gap(),
            Ui.Button("Nạp thư mục đề (Tasks)...", () => LoadTasksRoot(),
                "Chọn thư mục chứa nhiều bài: Tasks/SUM/Test01/SUM.INP ... (đọc cả Settings.cfg của Themis)"),
            btnImport,
            Ui.Button("Quét lại test", RescanSelectedProblem),
            Ui.Hint("Có thể kéo-thả thư mục đề / file test vào tab này"));

        _problemsPanel = Ui.TopThenFill(toolbar, split);
        return _problemsPanel;
    }

    private static MenuItem MenuItem(string header, Func<Task> action)
    {
        var m = new MenuItem { Header = header };
        m.Click += async (_, _) => await App.Guard(action);
        return m;
    }

    private Problem? SelectedProblem => (_problemGrid.SelectedItem as ProblemRow)?.Problem;

    private void RefreshProblems(Problem? select = null)
    {
        select ??= SelectedProblem;
        var rows = _contest.Problems.Select(p => new ProblemRow(
            p,
            p.Code,
            p.Name,
            p.TimeLimitMs,
            p.MemoryLimitMb,
            p.IoMode == IoMode.Stdio ? "stdin / stdout" : $"{p.EffectiveInputFileName} / {p.EffectiveOutputFileName}",
            CheckerFactory.DisplayName(p.Checker) + (p.IgnoreCase && p.Checker is CheckerKind.Tokens or CheckerKind.IgnoreTrailingWhitespace ? " (không phân biệt hoa thường)" : ""),
            p.Tests.Count,
            Ui.Score(p.MaxScore))).ToList();
        _problemGrid.ItemsSource = rows;
        _problemGrid.SelectedItem = rows.FirstOrDefault(r => r.Problem == select) ?? rows.FirstOrDefault();
        _problemsTab.Header = $"Đề bài ({rows.Count})";
        ShowTestsOfSelectedProblem();
    }

    private void ShowTestsOfSelectedProblem()
    {
        var p = SelectedProblem;
        _testGrid.ItemsSource = p is null
            ? []
            : p.Tests.Select((t, i) => new TestRow(t, t.Name, Path.GetFileName(t.InputPath), Path.GetFileName(t.OutputPath),
                Ui.Score(p.TestMaxScore(i)), t.TimeLimitMs?.ToString() ?? "")).ToList();
        _inputPreview.Text = _answerPreview.Text = "";
    }

    private void ShowSelectedTestPreview()
    {
        if (_testGrid.SelectedItem is not TestRow row) return;
        _inputPreview.Text = Preview(row.Test.InputPath);
        _answerPreview.Text = Preview(row.Test.OutputPath);
    }

    internal static string Preview(string path)
    {
        try
        {
            var text = TextFile.ReadPreview(path, PreviewBytes, out bool truncated);
            return truncated ? text + $"\n\n… (đã cắt bớt, chỉ hiện {PreviewBytes / 1024} KB đầu)" : text;
        }
        catch (Exception ex)
        {
            return "Không đọc được file: " + ex.Message;
        }
    }

    // ===================== Thêm / sửa / xóa bài =====================

    private async Task AddProblem()
    {
        int n = _contest.Problems.Count + 1;
        while (_contest.FindProblem("BAI" + n) is not null) n++;
        var p = new Problem { Code = "BAI" + n, Name = "Bài " + n };
        if (!await new ProblemEditWindow(p, _contest).ShowDialog<bool>(this)) return;
        _contest.Problems.Add(p);
        MarkDirty();
        RefreshAll();
        RefreshProblems(p);
    }

    private async Task EditProblem()
    {
        var p = SelectedProblem;
        if (p is null) return;
        var oldCode = p.Code;
        if (!await new ProblemEditWindow(p, _contest).ShowDialog<bool>(this)) return;
        if (!string.Equals(oldCode, p.Code, StringComparison.OrdinalIgnoreCase))
        {
            // Đổi mã bài: cập nhật các bài làm / kết quả đang trỏ tới mã cũ.
            foreach (var s in _contest.Submissions.Where(s => string.Equals(s.ProblemCode, oldCode, StringComparison.OrdinalIgnoreCase))) s.ProblemCode = p.Code;
            foreach (var r in _contest.Results.Where(r => string.Equals(r.ProblemCode, oldCode, StringComparison.OrdinalIgnoreCase))) r.ProblemCode = p.Code;
        }
        MarkDirty();
        RefreshAll();
    }

    private async Task DeleteProblem()
    {
        var p = SelectedProblem;
        if (p is null || !await Dialogs.Confirm(this, $"Xóa bài {p.Code} và các kết quả chấm của bài này?\n(File test trên đĩa không bị xóa.)")) return;
        _contest.Problems.Remove(p);
        _contest.Results.RemoveAll(r => string.Equals(r.ProblemCode, p.Code, StringComparison.OrdinalIgnoreCase));
        MarkDirty();
        RefreshAll();
    }

    // ===================== Nạp bộ test =====================

    internal async Task LoadTasksRoot(string? dir = null)
    {
        dir ??= await Dialogs.PickFolder(this, "Chọn thư mục đề (chứa các thư mục bài, vd Tasks/SUM/Test01/...)", _contest.TasksDirectory);
        if (dir is null) return;
        var problems = TestLoader.LoadTasksRoot(dir);
        if (problems.Count == 0)
        {
            await Dialogs.Info(this, "Không tìm thấy bài nào có test trong thư mục này.\nCấu trúc mong đợi: <thư mục>/<MÃ BÀI>/<Test>/<MÃ BÀI>.INP, .OUT");
            return;
        }
        foreach (var p in problems)
        {
            var existing = _contest.FindProblem(p.Code);
            if (existing is not null) _contest.Problems[_contest.Problems.IndexOf(existing)] = p;
            else _contest.Problems.Add(p);
            bool hasCfg = File.Exists(Path.Combine(p.TestsDirectory, "Settings.cfg"));
            Log($"Nạp bài {p.Code}: {p.Tests.Count} test, TL {p.TimeLimitMs} ms, ML {p.MemoryLimitMb} MB, " +
                $"{(p.IoMode == IoMode.Stdio ? "stdin/stdout" : p.EffectiveInputFileName + "/" + p.EffectiveOutputFileName)}" +
                (hasCfg ? " (đọc từ Settings.cfg của Themis)" : ""), LogGood);
        }
        if (string.IsNullOrEmpty(_contest.TasksDirectory)) _contest.TasksDirectory = dir;
        MarkDirty();
        RefreshAll();
    }

    private async Task<Problem?> RequireSelectedProblem()
    {
        var p = SelectedProblem;
        if (p is null) await Dialogs.Info(this, "Hãy chọn (hoặc thêm) một bài trước khi nạp bộ test.");
        return p;
    }

    private async Task ImportTestsFromFolder(string? dir = null)
    {
        var p = await RequireSelectedProblem();
        if (p is null) return;
        dir ??= await Dialogs.PickFolder(this, $"Chọn thư mục test của bài {p.Code}", p.TestsDirectory);
        if (dir is null) return;
        var tests = TestLoader.ScanTests(dir, p.Code);
        if (tests.Count == 0)
        {
            await Dialogs.Info(this, "Không tìm thấy cặp input/output nào trong thư mục.");
            return;
        }
        p.TestsDirectory = dir;
        p.Tests = tests;
        var cfg = Path.Combine(dir, "Settings.cfg");
        if (File.Exists(cfg))
        {
            try
            {
                ThemisSettingsReader.Apply(cfg, p);
                Log($"Đã áp dụng Settings.cfg của Themis cho bài {p.Code}.");
            }
            catch (Exception ex)
            {
                Log($"Không đọc được Settings.cfg: {ex.Message}", LogWarn);
            }
        }
        Log($"Bài {p.Code}: nạp {tests.Count} test từ {dir}", LogGood);
        MarkDirty();
        RefreshProblems(p);
    }

    private async Task ImportTestsFromFiles(string[]? files = null)
    {
        var p = await RequireSelectedProblem();
        if (p is null) return;
        files ??= await Dialogs.PickFiles(this, $"Chọn các file test của bài {p.Code} (input + output)", true,
            ("File test", ["*.in", "*.inp", "*.out", "*.ans", "*.ok", "*.txt", "*.INP", "*.OUT"]));
        if (files.Length == 0) return;
        var dest = await PrepareImportDirectory(p);
        if (dest is null) return;
        RunImport(p, dest, () => TestLoader.ImportFlatFiles(files, dest, p.Code));
    }

    private async Task ImportTestsFromZip(string? zip = null)
    {
        var p = await RequireSelectedProblem();
        if (p is null) return;
        if (zip is null)
        {
            var picked = await Dialogs.PickFiles(this, $"Chọn file zip bộ test của bài {p.Code}", false, ("Zip", ["*.zip"]));
            if (picked.Length == 0) return;
            zip = picked[0];
        }
        var dest = await PrepareImportDirectory(p);
        if (dest is null) return;
        RunImport(p, dest, () => TestLoader.ImportZip(zip, dest, p.Code));
    }

    private void RunImport(Problem p, string dest, Func<PairingResult> import)
    {
        var r = import();
        p.TestsDirectory = dest;
        p.Tests = TestLoader.ScanTests(dest, p.Code);
        Log($"Bài {p.Code}: ghép được {r.Pairs.Count} cặp test, lưu vào {dest}", LogGood);
        if (r.Unmatched.Count > 0)
            Log($"  Không ghép được {r.Unmatched.Count} file: {string.Join(", ", r.Unmatched.Take(15).Select(Path.GetFileName))}{(r.Unmatched.Count > 15 ? ", ..." : "")}", LogWarn);
        MarkDirty();
        RefreshProblems(p);
    }

    /// <summary>Thư mục lưu test khi nạp dạng phẳng / zip: &lt;TasksDirectory&gt;/&lt;MÃ BÀI&gt;.</summary>
    private async Task<string?> PrepareImportDirectory(Problem p)
    {
        if (string.IsNullOrWhiteSpace(_contest.TasksDirectory) || !Directory.Exists(_contest.TasksDirectory))
        {
            var root = await Dialogs.PickFolder(this, "Chọn thư mục gốc để lưu bộ test (Tasks) – app sẽ tạo <thư mục>/<MÃ BÀI>/TestNN/");
            if (root is null) return null;
            _contest.TasksDirectory = root;
        }
        var dest = Path.Combine(_contest.TasksDirectory, p.Code);
        if (Directory.Exists(dest) && Directory.EnumerateFileSystemEntries(dest).Any())
        {
            var answer = await Dialogs.YesNoCancel(this,
                $"Thư mục {dest} đã có dữ liệu.\n\nThay thế: xóa test cũ và dùng bộ mới\nNối thêm: thêm vào sau các test hiện có",
                "Thay thế", "Nối thêm");
            if (answer == Choice.Cancel) return null;
            if (answer == Choice.Yes) Directory.Delete(dest, recursive: true);
        }
        Directory.CreateDirectory(dest);
        return dest;
    }

    private async Task RescanSelectedProblem()
    {
        var p = SelectedProblem;
        if (p is null) return;
        if (!Directory.Exists(p.TestsDirectory))
        {
            await Dialogs.Info(this, "Bài chưa có thư mục test (hoặc thư mục không còn tồn tại).");
            return;
        }
        var old = p.Tests.ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);
        p.Tests = TestLoader.ScanTests(p.TestsDirectory, p.Code);
        foreach (var t in p.Tests)
        {
            if (!old.TryGetValue(t.Name, out var o)) continue;
            t.Score = o.Score;
            t.TimeLimitMs = o.TimeLimitMs;
            t.MemoryLimitMb = o.MemoryLimitMb;
        }
        Log($"Bài {p.Code}: quét lại được {p.Tests.Count} test.");
        MarkDirty();
        RefreshProblems(p);
    }

    /// <summary>Kéo-thả vào tab Đề bài: thư mục → nạp đề / test, file .zip hoặc file test → nạp cho bài đang chọn.</summary>
    private async Task DropOnProblems(string[] paths)
    {
        if (paths.Length == 1 && Directory.Exists(paths[0]))
        {
            var asTasks = TestLoader.LoadTasksRoot(paths[0]);
            if (SelectedProblem is null || asTasks.Count > 1 || TestLoader.ScanTests(paths[0], SelectedProblem.Code).Count == 0)
                await LoadTasksRoot(paths[0]);
            else
                await ImportTestsFromFolder(paths[0]);
        }
        else if (paths.Length == 1 && Path.GetExtension(paths[0]).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            await ImportTestsFromZip(paths[0]);
        }
        else
        {
            var files = paths.Where(File.Exists).ToArray();
            if (files.Length > 0) await ImportTestsFromFiles(files);
        }
    }
}

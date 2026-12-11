using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using AutoJudge.Core.Grading;
using AutoJudge.Core.IO;
using AutoJudge.Core.Logging;
using AutoJudge.Core.Models;

namespace AutoJudge.Desktop;

/// <summary>Tab "Bài làm": cây thí sinh → file bài, kéo-thả, chấm / hủy.</summary>
public sealed partial class MainWindow
{
    private TreeView _tree = null!;
    private List<SubmissionNode> _treeRoots = [];
    private TextBox _sourcePreview = null!;
    private TextBlock _sourceLabel = null!;
    private Button _btnCancel = null!;
    private readonly List<Button> _submissionEditButtons = [];

    private Control BuildSubmissionsTab()
    {
        _tree = new TreeView
        {
            ItemTemplate = new FuncTreeDataTemplate<SubmissionNode>((_, _) => BuildNodeView(), n => n.Children),
        };
        _tree.Styles.Add(new Style(x => x.OfType<TreeViewItem>())
        {
            Setters = { new Setter(TreeViewItem.IsExpandedProperty, true) },
        });
        _tree.SelectionChanged += (_, _) => ShowSelectedSource();
        _tree.DoubleTapped += async (_, _) =>
        {
            if (_tree.SelectedItem is SubmissionNode { Submission: { } s } && _contest.FindResult(s.Contestant, s.ProblemCode) is { } r)
                await App.Guard(() => ShowResultDetail(r));
        };

        _sourcePreview = Ui.ReadOnlyText();
        _sourceLabel = Ui.Hint("Chọn một file để xem mã nguồn");
        var right = Ui.TopThenFill(_sourceLabel, _sourcePreview);

        var addFolder = Ui.Button("Thêm thư mục bài làm...", () => AddSubmissionFolder(),
            "Thư mục gốc chứa nhiều thí sinh (Submissions/ThiSinh01/SUM.cpp) hoặc thư mục của một thí sinh");
        var addFiles = Ui.Button("Thêm file...", AddSubmissionFiles);
        var remove = Ui.Button("Xóa mục chọn", RemoveSelectedSubmissions);
        var clear = Ui.Button("Xóa tất cả", ClearSubmissions);
        var gradeAll = Ui.Button("▶ Chấm tất cả", () => GradeAsync(_contest.Submissions.ToList()));
        var gradeSel = Ui.Button("▶ Chấm mục đã chọn", () => GradeAsync(SelectedSubmissions()),
            "Chấm các mục được tick; nếu không tick mục nào thì chấm mục đang chọn");
        gradeAll.Classes.Add("accent");
        gradeAll.FontWeight = gradeSel.FontWeight = FontWeight.SemiBold;
        _btnCancel = Ui.Button("■ Hủy", CancelGrading);
        _btnCancel.IsEnabled = false;
        _submissionEditButtons.AddRange([addFolder, addFiles, remove, clear, gradeAll, gradeSel]);

        var toolbar = Ui.Toolbar(addFolder, addFiles, remove, clear, Ui.Gap(), gradeAll, gradeSel, _btnCancel,
            Ui.Hint("Kéo-thả file hoặc thư mục bài làm vào cửa sổ"));
        return Ui.TopThenFill(toolbar, Ui.Split(_tree, right, sizes: "2*,3*"));
    }

    private static Control BuildNodeView()
    {
        var check = new CheckBox
        {
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 0,
            Margin = new Thickness(0, 0, 4, 0),
            [!ToggleButtonIsChecked] = new Binding(nameof(SubmissionNode.IsChecked)) { Mode = BindingMode.TwoWay },
        };
        var text = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            [!TextBlock.TextProperty] = new Binding(nameof(SubmissionNode.Text)),
            [!TextBlock.ForegroundProperty] = Ui.ForegroundBinding(nameof(SubmissionNode.Foreground)),
        };
        var border = new Border
        {
            Padding = new Thickness(6, 1),
            CornerRadius = new CornerRadius(3),
            Child = text,
            [!Border.BackgroundProperty] = new Binding(nameof(SubmissionNode.Background)),
            [!ToolTip.TipProperty] = new Binding(nameof(SubmissionNode.ToolTip)),
        };
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(check);
        panel.Children.Add(border);
        return panel;
    }

    private static readonly AvaloniaProperty ToggleButtonIsChecked = Avalonia.Controls.Primitives.ToggleButton.IsCheckedProperty;

    private void RefreshSubmissions()
    {
        var selectedKey = (_tree.SelectedItem as SubmissionNode)?.Submission?.Key;
        var checkedKeys = AllFileNodes().Where(n => n.IsChecked).Select(n => n.Submission!.Key).ToHashSet();
        var roots = new List<SubmissionNode>();
        SubmissionNode? toSelect = null;

        foreach (var group in _contest.Submissions
                     .GroupBy(s => s.Contestant, StringComparer.OrdinalIgnoreCase)
                     .OrderBy(g => g.Key, NaturalStringComparer.Instance))
        {
            double total = group.Sum(s => _contest.FindResult(s.Contestant, s.ProblemCode)?.Score ?? 0);
            var node = new SubmissionNode
            {
                Text = $"{group.Key}  ({group.Count()} bài{(total > 0 ? $", {Ui.Score(total)} điểm" : "")})",
                ContestantName = group.Key,
            };
            foreach (var s in group.OrderBy(s => s.ProblemCode, NaturalStringComparer.Instance))
            {
                var lang = _settings.FindLanguage(s.LanguageId)?.DisplayName ?? s.LanguageId;
                var problem = _contest.FindProblem(s.ProblemCode);
                var result = _contest.FindResult(s.Contestant, s.ProblemCode);
                var text = $"{Path.GetFileName(s.SourcePath)}  [{lang}]";
                if (!string.Equals(Path.GetFileNameWithoutExtension(s.SourcePath), s.ProblemCode, StringComparison.OrdinalIgnoreCase))
                    text += $" → {s.ProblemCode}";
                if (problem is null) text += "  ⚠ không có bài tương ứng";
                else if (result is not null) text += $"  —  {result.Verdict}  {Ui.Score(result.Score)}/{Ui.Score(result.MaxScore)}";

                var child = new SubmissionNode
                {
                    Text = text,
                    Submission = s,
                    ContestantName = s.Contestant,
                    ToolTip = s.SourcePath,
                    Background = result is not null && problem is not null ? Ui.VerdictBrush(result.Verdict) : null,
                    Foreground = problem is null ? Brushes.IndianRed : result is not null ? Ui.OnVerdict : null,
                };
                child.IsChecked = checkedKeys.Contains(s.Key);
                node.Children.Add(child);
                if (s.Key == selectedKey) toSelect = child;
            }
            roots.Add(node);
        }
        _treeRoots = roots;
        _tree.ItemsSource = roots;
        if (toSelect is not null) _tree.SelectedItem = toSelect;
        _submissionsTab.Header = $"Bài làm ({_contest.Submissions.Count})";
    }

    private IEnumerable<SubmissionNode> AllFileNodes() => _treeRoots.SelectMany(r => r.Children).Where(n => n.Submission is not null);

    private void ShowSelectedSource()
    {
        if (_tree.SelectedItem is not SubmissionNode node || node.Submission is not { } s)
        {
            _sourceLabel.Text = _tree.SelectedItem is SubmissionNode g ? $"Thí sinh {g.ContestantName}" : "";
            _sourcePreview.Text = "";
            return;
        }
        _sourceLabel.Text = s.SourcePath;
        _sourcePreview.Text = Preview(s.SourcePath);
    }

    // ===================== Thêm / xóa bài làm =====================

    private async Task AddSubmissionFolder()
    {
        var dir = await Dialogs.PickFolder(this, "Chọn thư mục bài làm (Submissions/ThiSinh01/SUM.cpp ...)", _contest.SubmissionsDirectory);
        if (dir is not null) await AddSubmissionPaths([dir]);
    }

    private async Task AddSubmissionFiles()
    {
        var patterns = _settings.Languages.SelectMany(l => l.ExtensionList).Distinct().Select(e => "*" + e).ToArray();
        var files = await Dialogs.PickFiles(this, "Chọn file bài làm", true, ("Mã nguồn", patterns));
        if (files.Length > 0) await AddSubmissionPaths(files);
    }

    /// <summary>Thêm bài làm từ các đường dẫn (file lẻ hoặc thư mục).</summary>
    internal async Task AddSubmissionPaths(IEnumerable<string> paths)
    {
        int added = 0;
        Submission? last = null;
        foreach (var path in paths)
        {
            bool isDir = Directory.Exists(path);
            var found = SubmissionScanner.Scan(path, _settings);
            if (found.Count == 0)
            {
                Log($"Không tìm thấy bài làm hợp lệ trong: {path}", LogWarn);
                continue;
            }
            foreach (var s in found)
            {
                // File lẻ có tên không trùng mã bài nào → hỏi chấm như bài nào (chỉ một bài thì tự gán).
                if (!isDir && _contest.FindProblem(s.ProblemCode) is null && _contest.Problems.Count > 0)
                {
                    var p = _contest.Problems.Count == 1
                        ? _contest.Problems[0]
                        : await Dialogs.PickProblem(this, Path.GetFileName(s.SourcePath), _contest.Problems);
                    if (p is null) continue;
                    s.ProblemCode = p.Code;
                }
                _contest.UpsertSubmission(s);
                last = s;
                added++;
            }
            if (isDir && string.IsNullOrEmpty(_contest.SubmissionsDirectory)) _contest.SubmissionsDirectory = path;
        }
        if (added == 0) return;

        Log($"Đã thêm {added} bài làm.", LogGood);
        var unknown = _contest.Submissions.Where(s => _contest.FindProblem(s.ProblemCode) is null).Select(s => s.ProblemCode).Distinct().ToList();
        if (unknown.Count > 0)
            Log($"Cảnh báo: có bài làm cho mã bài chưa có trong danh sách đề: {string.Join(", ", unknown)}", LogWarn);
        MarkDirty();
        RefreshSubmissions();
        RefreshResults();
        _tabs.SelectedItem = _submissionsTab;
        if (added == 1 && last is not null)
        {
            var node = AllFileNodes().FirstOrDefault(n => n.Submission!.Key == last.Key);
            if (node is not null)
            {
                node.IsChecked = true;
                _tree.SelectedItem = node;
            }
        }
    }

    /// <summary>Các bài làm được tick; nếu không tick gì thì lấy mục đang chọn.</summary>
    private List<Submission> SelectedSubmissions()
    {
        var list = AllFileNodes().Where(n => n.IsChecked).Select(n => n.Submission!).ToList();
        if (list.Count > 0) return list;
        return _tree.SelectedItem switch
        {
            SubmissionNode { Submission: { } one } => [one],
            SubmissionNode group => group.Children.Select(c => c.Submission).OfType<Submission>().ToList(),
            _ => list,
        };
    }

    private async Task RemoveSelectedSubmissions()
    {
        var list = SelectedSubmissions();
        if (list.Count == 0 || !await Dialogs.Confirm(this, $"Xóa {list.Count} bài làm khỏi danh sách (kèm kết quả)?\n(File trên đĩa không bị xóa.)")) return;
        foreach (var s in list)
        {
            _contest.Submissions.Remove(s);
            _contest.Results.RemoveAll(r => r.Key == s.Key);
        }
        MarkDirty();
        RefreshSubmissions();
        RefreshResults();
    }

    private async Task ClearSubmissions()
    {
        if (_contest.Submissions.Count == 0 || !await Dialogs.Confirm(this, "Xóa toàn bộ bài làm và kết quả khỏi kỳ thi?")) return;
        _contest.Submissions.Clear();
        _contest.Results.Clear();
        MarkDirty();
        RefreshSubmissions();
        RefreshResults();
    }

    // ===================== Chấm bài =====================

    internal async Task GradeAsync(IReadOnlyList<Submission> submissions)
    {
        if (IsGrading) return;
        if (submissions.Count == 0)
        {
            await Dialogs.Info(this, "Chưa có bài làm nào để chấm. Hãy thêm thư mục / file bài làm (có thể kéo-thả).");
            return;
        }

        var jobs = new List<GradingJob>();
        foreach (var s in submissions)
        {
            var p = _contest.FindProblem(s.ProblemCode);
            if (p is null) Log($"Bỏ qua {s.Contestant}/{Path.GetFileName(s.SourcePath)}: không có bài {s.ProblemCode}.", LogWarn);
            else jobs.Add(new GradingJob(s, p));
        }
        if (jobs.Count == 0) return;

        _gradingCts = new CancellationTokenSource();
        SetBusy(true);
        _progress.Value = 0;
        _progressText.Text = "0%";
        var started = DateTime.Now;
        var progress = new Progress<GradingProgress>(OnGradingProgress);
        // Lấy giá trị mới nhất trên tab Cài đặt (tab bị khóa trong lúc chấm nên cấu hình không đổi giữa chừng).
        ApplyGeneralSettings();
        // Sandbox cấm bài làm đọc thư mục bài làm gốc của kỳ thi (bài của thí sinh khác).
        var protectedDirs = _contest.Submissions.Select(s => Path.GetDirectoryName(s.SourcePath)).OfType<string>()
            .Append(_contest.SubmissionsDirectory).Distinct().ToList();
        var service = new GradingService(_settings, protectedDirectories: protectedDirs);

        try
        {
            await Task.Run(() => service.GradeAllAsync(jobs, progress, _gradingCts.Token));
            Log($"Hoàn tất chấm {jobs.Count} bài làm trong {(DateTime.Now - started).TotalSeconds:0.0} giây.", LogGood);
            _tabs.SelectedItem = _resultsTab;
        }
        catch (OperationCanceledException)
        {
            Log("Đã hủy chấm. Các bài đã chấm xong vẫn được giữ kết quả.", LogWarn);
        }
        catch (Exception ex)
        {
            AppLog.Error("Lỗi khi chấm", ex);
            Log("Lỗi khi chấm: " + ex.Message, LogError);
        }
        finally
        {
            _gradingCts.Dispose();
            _gradingCts = null;
            SetBusy(false);
            _progressText.Text = "";
            _progress.Value = 0;
            RefreshSubmissions();
            RefreshResults();
        }
    }

    private void OnGradingProgress(GradingProgress p)
    {
        Log(p.Message, BrushOf(p.Kind, p.Result?.Verdict ?? p.TestVerdict));

        if (p.Kind == GradingEventKind.SubmissionDone && p.Result is not null)
        {
            _contest.UpsertResult(p.Result);
            MarkDirty();
            RefreshResults();
        }
        if (!IsGrading) return;

        if (p.TotalUnits > 0)
        {
            int value = (int)(1000L * p.CompletedUnits / p.TotalUnits);
            _progress.Value = Math.Clamp(value, 0, 1000);
            _progressText.Text = $"{value / 10}%";
        }
        if (p.Contestant.Length > 0)
            _statusText.Text = $"Đang chấm {p.Contestant} / {p.ProblemCode}" + (p.TestName is null ? "" : $" / {p.TestName}");
    }

    private void CancelGrading()
    {
        if (_gradingCts is null) return;
        _gradingCts.Cancel();
        _statusText.Text = "Đang hủy...";
        Log("Đang hủy chấm...", LogWarn);
    }
}

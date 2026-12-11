using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using AutoJudge.Core.Export;
using AutoJudge.Core.IO;
using AutoJudge.Core.Models;

namespace AutoJudge.Desktop;

/// <summary>
/// Chi tiết một bài làm: bảng từng test (verdict, thời gian, bộ nhớ, điểm) và so sánh output thí sinh
/// với đáp án – tô sáng các dòng khác, cuộn tới dòng khác đầu tiên; file lớn được cắt bớt.
/// </summary>
internal sealed class ResultDetailWindow : Window
{
    private const int AnswerPreviewBytes = 64 * 1024;
    private const int MaxHighlightedLines = 500;
    private static readonly IBrush DiffBrush = new SolidColorBrush(Color.FromArgb(110, 255, 214, 90));
    private static readonly IBrush FirstDiffBrush = new SolidColorBrush(Color.FromArgb(170, 255, 140, 90));

    private readonly SubmissionResult _result;
    private readonly Problem? _problem;
    private readonly DataGrid _grid;
    private readonly ListBox _output = MakeLineList();
    private readonly ListBox _answer = MakeLineList();
    private readonly TextBox _input = Ui.ReadOnlyText();
    private readonly TextBox _compile = Ui.ReadOnlyText();
    private readonly Border _testMessage = new() { Padding = new Thickness(8, 4) };
    private readonly TextBlock _testMessageText = new() { TextWrapping = TextWrapping.Wrap, Foreground = Ui.OnVerdict, FontWeight = FontWeight.SemiBold };
    private readonly TabControl _tabs = new();
    private readonly TabItem _compileTab;

    public ResultDetailWindow(SubmissionResult result, Problem? problem, JudgeSettings settings)
    {
        _result = result;
        _problem = problem;
        Title = $"Chi tiết – {result.Contestant} / {result.ProblemCode}";
        Width = 1150;
        Height = 800;
        MinWidth = 800;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var lang = settings.FindLanguage(result.LanguageId)?.DisplayName ?? result.LanguageId;
        var header = new Border
        {
            Background = Ui.VerdictBrush(result.Verdict),
            Padding = new Thickness(12, 8),
            Child = new SelectableTextBlock
            {
                Foreground = Ui.OnVerdict,
                Text = $"Thí sinh: {result.Contestant}     Bài: {result.ProblemCode}     Ngôn ngữ: {lang}\n" +
                       $"Kết quả: {result.Verdict} ({VerdictStyle.Describe(result.Verdict)})     Điểm: {Ui.Score(result.Score)} / {Ui.Score(result.MaxScore)}     " +
                       $"Chấm lúc: {result.GradedAt:dd/MM/yyyy HH:mm:ss}\nFile: {result.SourcePath}",
            },
        };

        var verdictColumn = new DataGridTemplateColumn
        {
            Header = "Kết quả",
            Width = new DataGridLength(90),
            CellTemplate = new FuncDataTemplate<TestResultRow>((_, _) => new Border
            {
                Margin = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                [!Border.BackgroundProperty] = new Binding(nameof(TestResultRow.VerdictBrush)),
                Child = new TextBlock
                {
                    Foreground = Ui.OnVerdict,
                    FontWeight = FontWeight.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    [!TextBlock.TextProperty] = new Binding(nameof(TestResultRow.Verdict)),
                },
            }),
        };
        _grid = Ui.Grid(
            Ui.Column("Test", nameof(TestResultRow.Name), 110),
            verdictColumn,
            Ui.Column("Thời gian (ms)", nameof(TestResultRow.Time), 130),
            Ui.Column("Bộ nhớ (MB)", nameof(TestResultRow.Memory), 120),
            Ui.Column("Điểm", nameof(TestResultRow.Score), 100),
            Ui.Column("Ghi chú", nameof(TestResultRow.Message)));
        _grid.ItemsSource = result.Tests.Select(t => new TestResultRow(t, t.TestName, t.Verdict.ToString(), Ui.VerdictBrush(t.Verdict),
            t.TimeMs, t.MemoryMb.ToString("0.0"), $"{Ui.Score(t.Score)} / {Ui.Score(t.MaxScore)}", t.Message)).ToList();
        _grid.SelectionChanged += (_, _) => ShowTest();

        _testMessage.Child = _testMessageText;
        var compare = Ui.Split(Ui.Titled("Output của thí sinh", _output), Ui.Titled("Đáp án", _answer));
        _compile.Text = string.IsNullOrWhiteSpace(result.CompileMessage) ? "(không có thông báo)" : result.CompileMessage;
        _tabs.Items.Add(new TabItem { Header = "So sánh output", Content = Ui.TopThenFill(_testMessage, compare) });
        _tabs.Items.Add(new TabItem { Header = "Input", Content = _input });
        _compileTab = new TabItem { Header = "Thông báo biên dịch", Content = _compile };
        _tabs.Items.Add(_compileTab);

        var close = new Button { Content = "Đóng", IsCancel = true, IsDefault = true, MinWidth = 90, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(10) };
        close.Click += (_, _) => Close();

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(close);
        root.Children.Add(Ui.Split(_grid, _tabs, vertical: true, sizes: "2*,3*"));
        Content = root;

        Opened += (_, _) =>
        {
            if (result.Verdict == Verdict.CE || result.Tests.Count == 0)
            {
                _tabs.SelectedItem = _compileTab;
                _testMessageText.Text = result.Message;
            }
            else
            {
                // Chọn sẵn test sai đầu tiên.
                var rows = (IList<TestResultRow>)_grid.ItemsSource!;
                _grid.SelectedItem = rows.FirstOrDefault(r => r.Result.Verdict != Verdict.AC) ?? rows[0];
            }
        };
    }

    private static ListBox MakeLineList() => new()
    {
        ItemTemplate = new FuncDataTemplate<DiffLine>((_, _) => new Border
        {
            [!Border.BackgroundProperty] = new Binding(nameof(DiffLine.Background)),
            Child = new TextBlock
            {
                FontFamily = Ui.Mono,
                FontSize = 12,
                [!TextBlock.TextProperty] = new Binding(nameof(DiffLine.Text)),
            },
        }),
        Styles =
        {
            new Style(x => x.OfType<ListBoxItem>())
            {
                Setters =
                {
                    new Avalonia.Styling.Setter(ListBoxItem.PaddingProperty, new Thickness(0)),
                    new Avalonia.Styling.Setter(ListBoxItem.MinHeightProperty, 0d),
                },
            },
        },
    };

    private void ShowTest()
    {
        if (_grid.SelectedItem is not TestResultRow row) return;
        var t = row.Result;
        var test = _problem?.Tests.FirstOrDefault(x => string.Equals(x.Name, t.TestName, StringComparison.OrdinalIgnoreCase));

        _testMessage.Background = Ui.VerdictBrush(t.Verdict);
        _testMessageText.Text = $"{t.TestName}: {t.Verdict} – {t.Message}  (CPU {t.TimeMs} ms, thời gian thực {t.WallTimeMs} ms)";

        string answer, input = "";
        bool answerTruncated = false;
        if (test is not null)
        {
            try
            {
                answer = TextFile.ReadPreview(test.OutputPath, AnswerPreviewBytes, out answerTruncated);
                input = TextFile.ReadPreview(test.InputPath, AnswerPreviewBytes, out bool inputTruncated);
                if (inputTruncated) input += "\n… (đã cắt bớt)";
            }
            catch (Exception ex)
            {
                answer = "Không đọc được đáp án: " + ex.Message;
            }
        }
        else
        {
            answer = "(Không tìm thấy test trong cấu hình bài hiện tại)";
        }
        _input.Text = input;

        var output = t.OutputPreview;
        if (string.IsNullOrEmpty(output) && t.Verdict is Verdict.TLE or Verdict.MLE or Verdict.RE or Verdict.OLE or Verdict.IE)
            output = $"(không so sánh output vì {t.Verdict})";
        FillCompare(output, t.OutputTruncated, answer, answerTruncated, t.FirstDiffLine);
    }

    /// <summary>Hiển thị hai cột và tô sáng các dòng khác nhau (bỏ khoảng trắng cuối dòng khi so).</summary>
    private void FillCompare(string output, bool outputTruncated, string answer, bool answerTruncated, int? firstDiffFromChecker)
    {
        var outLines = output.Split('\n');
        var ansLines = answer.Split('\n');
        if (outputTruncated && outLines.Length > 1) outLines = outLines[..^1]; // dòng cuối có thể bị cắt dở
        if (answerTruncated && ansLines.Length > 1) ansLines = ansLines[..^1];

        int? firstDiff = null;
        var diff = new HashSet<int>();
        int n = Math.Max(outLines.Length, ansLines.Length);
        for (int i = 0; i < n && diff.Count < MaxHighlightedLines; i++)
        {
            var a = i < outLines.Length ? outLines[i].TrimEnd() : null;
            var b = i < ansLines.Length ? ansLines[i].TrimEnd() : null;
            if (a == b) continue;
            // Phần thừa / thiếu ở cuối do bị cắt bớt thì không tính.
            if ((a is null && outputTruncated) || (b is null && answerTruncated)) continue;
            diff.Add(i);
            firstDiff ??= i;
        }

        var outItems = Lines(outLines, diff, firstDiff, outputTruncated);
        var ansItems = Lines(ansLines, diff, firstDiff, answerTruncated);
        _output.ItemsSource = outItems;
        _answer.ItemsSource = ansItems;

        int? target = firstDiffFromChecker is int l && l - 1 < Math.Min(outLines.Length, ansLines.Length) ? l - 1 : firstDiff;
        if (target is int line)
        {
            if (line < outItems.Count) _output.ScrollIntoView(outItems[line]);
            if (line < ansItems.Count) _answer.ScrollIntoView(ansItems[line]);
        }
        if (firstDiffFromChecker is int cl && (cl - 1 >= outLines.Length || cl - 1 >= ansLines.Length) && (outputTruncated || answerTruncated))
            _testMessageText.Text += $"  (dòng khác thứ {cl} nằm ngoài phần xem trước)";
    }

    private static List<DiffLine> Lines(string[] lines, HashSet<int> diff, int? firstDiff, bool truncated)
    {
        var list = lines.Select((text, i) => new DiffLine($"{i + 1,5} │ {text.TrimEnd('\r')}",
            !diff.Contains(i) ? Brushes.Transparent : i == firstDiff ? FirstDiffBrush : DiffBrush)).ToList();
        if (truncated) list.Add(new DiffLine("      … (file lớn – đã cắt bớt)", Brushes.Transparent));
        return list;
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using AutoJudge.Core.Export;
using AutoJudge.Core.Grading;
using AutoJudge.Core.Models;

namespace AutoJudge.Desktop;

/// <summary>Tab "Kết quả": bảng điểm thí sinh × bài, tô màu theo verdict.</summary>
public sealed partial class MainWindow
{
    private DataGrid _scoreGrid = null!;

    private Control BuildResultsTab()
    {
        _scoreGrid = Ui.Grid();
        _scoreGrid.SelectionMode = DataGridSelectionMode.Single;

        var legend = new WrapPanel { Margin = new Thickness(4) };
        foreach (var v in new[] { Verdict.AC, Verdict.PC, Verdict.WA, Verdict.TLE, Verdict.MLE, Verdict.RE, Verdict.CE, Verdict.OLE, Verdict.IE })
            legend.Children.Add(new Border
            {
                Background = Ui.VerdictBrush(v),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(6, 2),
                Margin = new Thickness(3),
                Child = new TextBlock { Text = $"{v}: {VerdictStyle.Describe(v)}", Foreground = Ui.OnVerdict, FontSize = 12 },
            });

        var toolbar = Ui.Toolbar(
            Ui.Button("Xuất Excel...", ExportExcel),
            Ui.Button("Xuất CSV...", ExportCsv),
            Ui.Button("Xóa kết quả", async () =>
            {
                if (_contest.Results.Count == 0 || IsGrading || !await Dialogs.Confirm(this, "Xóa toàn bộ kết quả chấm?")) return;
                _contest.Results.Clear();
                MarkDirty();
                RefreshResults();
                RefreshSubmissions();
            }),
            Ui.Hint("Double-click một ô để xem chi tiết từng test"));

        var d = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(legend, Dock.Bottom);
        d.Children.Add(toolbar);
        d.Children.Add(legend);
        d.Children.Add(_scoreGrid);
        return d;
    }

    private void RefreshResults()
    {
        _scoreGrid.Columns.Clear();
        _scoreGrid.Columns.Add(Ui.Column("Hạng", nameof(ScoreRow.Rank), 75));
        _scoreGrid.Columns.Add(Ui.Column("Thí sinh", nameof(ScoreRow.Contestant), 200));
        for (int i = 0; i < _contest.Problems.Count; i++)
        {
            var p = _contest.Problems[i];
            _scoreGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = $"{p.Code} ({Ui.Score(p.MaxScore)})",
                Width = new DataGridLength(110),
                CellTemplate = ScoreCellTemplate(i),
            });
        }
        _scoreGrid.Columns.Add(Ui.Column("Tổng", nameof(ScoreRow.Total), 90));

        var rows = Scoreboard.Build(_contest).Select(row => new ScoreRow
        {
            Rank = row.Rank,
            Contestant = row.Contestant,
            Total = Ui.Score(row.Total),
            Cells = _contest.Problems.Select(p => MakeCell(row, p)).ToArray(),
        }).ToList();
        _scoreGrid.ItemsSource = rows;
        _resultsTab.Header = $"Kết quả ({_contest.Results.Count})";
    }

    private ScoreCell MakeCell(ScoreboardRow row, Problem p)
    {
        if (row.Cells[p.Code] is not { } r)
        {
            bool submitted = _contest.Submissions.Any(s =>
                string.Equals(s.Contestant, row.Contestant, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(s.ProblemCode, p.Code, StringComparison.OrdinalIgnoreCase));
            return new ScoreCell { Text = submitted ? "chưa chấm" : "", Foreground = Brushes.Gray };
        }
        return new ScoreCell
        {
            Result = r,
            Text = r.Verdict is Verdict.CE or Verdict.IE ? r.Verdict.ToString() : Ui.Score(r.Score),
            Background = Ui.VerdictBrush(r.Verdict),
            Foreground = Ui.OnVerdict,
            ToolTip = $"{r.Verdict} – {VerdictStyle.Describe(r.Verdict)}\n{r.Message}\nChấm lúc {r.GradedAt:dd/MM HH:mm:ss}",
        };
    }

    /// <summary>Ô bảng điểm gắn binding theo chỉ số bài (an toàn khi DataGrid tái sử dụng dòng).</summary>
    private IDataTemplate ScoreCellTemplate(int index) => new FuncDataTemplate<ScoreRow>((_, _) =>
    {
        var prefix = $"{nameof(ScoreRow.Cells)}[{index}].";
        var border = new Border
        {
            Margin = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Child = new TextBlock
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = FontWeight.SemiBold,
                [!TextBlock.TextProperty] = new Binding(prefix + nameof(ScoreCell.Text)),
                [!TextBlock.ForegroundProperty] = Ui.ForegroundBinding(prefix + nameof(ScoreCell.Foreground)),
            },
            [!Border.BackgroundProperty] = new Binding(prefix + nameof(ScoreCell.Background)),
            [!ToolTip.TipProperty] = new Binding(prefix + nameof(ScoreCell.ToolTip)),
        };
        border.DoubleTapped += async (_, _) =>
        {
            if (border.DataContext is ScoreRow row && index < row.Cells.Length && row.Cells[index].Result is { } r)
                await App.Guard(() => ShowResultDetail(r));
        };
        return border;
    });

    private Task ShowResultDetail(SubmissionResult r) =>
        new ResultDetailWindow(r, _contest.FindProblem(r.ProblemCode), _settings).ShowDialog(this);
}

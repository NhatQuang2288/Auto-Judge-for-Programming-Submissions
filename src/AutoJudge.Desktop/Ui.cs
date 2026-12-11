using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using AutoJudge.Core.Export;
using AutoJudge.Core.Models;

namespace AutoJudge.Desktop;

/// <summary>Tiện ích dựng giao diện Avalonia bằng code.</summary>
internal static class Ui
{
    public static readonly FontFamily Mono = new("Menlo, SF Mono, Consolas, monospace");

    private static readonly Dictionary<Verdict, IBrush> VerdictBrushes =
        Enum.GetValues<Verdict>().ToDictionary(v => v, v => (IBrush)new SolidColorBrush(Color.Parse(VerdictStyle.BackgroundHex(v))));

    public static IBrush VerdictBrush(Verdict v) => VerdictBrushes[v];

    /// <summary>Chữ trên nền màu verdict luôn màu đen (đọc được cả ở giao diện tối).</summary>
    public static readonly IBrush OnVerdict = Brushes.Black;

    public static string Score(double v) => v.ToString("0.##", CultureInfo.CurrentCulture);

    public static Button Button(string text, Action onClick, string? tip = null)
    {
        var b = new Button { Content = text };
        b.Click += (_, _) => onClick();
        if (tip is not null) ToolTip.SetTip(b, tip);
        return b;
    }

    public static Button Button(string text, Func<Task> onClick, string? tip = null)
    {
        var b = new Button { Content = text };
        b.Click += async (_, _) => await App.Guard(onClick);
        if (tip is not null) ToolTip.SetTip(b, tip);
        return b;
    }

    public static WrapPanel Toolbar(params Control[] items)
    {
        var p = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4) };
        foreach (var i in items) p.Children.Add(i);
        return p;
    }

    public static Control Gap(double width = 12) => new Border { Width = width };

    public static TextBlock Text(string text, bool bold = false, IBrush? foreground = null)
    {
        var t = new TextBlock
        {
            Text = text,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 2),
            FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
            TextWrapping = TextWrapping.Wrap,
        };
        // Chỉ gán khi có màu: gán null sẽ làm chữ vô hình thay vì dùng màu của theme.
        if (foreground is not null) t.Foreground = foreground;
        return t;
    }

    /// <summary>Binding màu chữ: giá trị null → dùng màu mặc định của theme (sáng/tối).</summary>
    public static Binding ForegroundBinding(string path) => new(path) { TargetNullValue = DefaultForeground };

    /// <summary>Màu chữ mặc định của theme hiện tại (sáng / tối).</summary>
    public static IBrush DefaultForeground =>
        Application.Current is { } app &&
        app.TryGetResource("SystemControlForegroundBaseHighBrush", app.ActualThemeVariant, out var r) && r is IBrush b
            ? b
            : Brushes.Black;

    public static TextBlock Hint(string text) => Text(text, foreground: Brushes.Gray);

    public static TextBox ReadOnlyText() => new()
    {
        IsReadOnly = true,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.NoWrap,
        FontFamily = Mono,
        FontSize = 12,
        [ScrollViewer.HorizontalScrollBarVisibilityProperty] = ScrollBarVisibility.Auto,
        [ScrollViewer.VerticalScrollBarVisibilityProperty] = ScrollBarVisibility.Auto,
    };

    /// <summary>Cột chữ của DataGrid gắn với thuộc tính của dòng.</summary>
    public static DataGridTextColumn Column(string header, string path, double width = 0, bool readOnly = true) => new()
    {
        Header = header,
        Binding = new Binding(path),
        IsReadOnly = readOnly,
        Width = width > 0 ? new DataGridLength(width) : new DataGridLength(1, DataGridLengthUnitType.Star),
    };

    public static DataGrid Grid(params DataGridColumn[] columns)
    {
        var g = new DataGrid
        {
            AutoGenerateColumns = false,
            IsReadOnly = true,
            CanUserSortColumns = false,
            CanUserReorderColumns = false,
            SelectionMode = DataGridSelectionMode.Single,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        foreach (var c in columns) g.Columns.Add(c);
        return g;
    }

    /// <summary>Hai control xếp cạnh nhau (hoặc trên/dưới) có thanh kéo ở giữa.</summary>
    public static Grid Split(Control first, Control second, bool vertical = false, string sizes = "*,*")
    {
        var parts = sizes.Split(',');
        var g = new Grid();
        if (vertical) g.RowDefinitions = new RowDefinitions($"{parts[0]},5,{parts[1]}");
        else g.ColumnDefinitions = new ColumnDefinitions($"{parts[0]},5,{parts[1]}");
        var splitter = new GridSplitter { Background = Brushes.Transparent, ResizeDirection = vertical ? GridResizeDirection.Rows : GridResizeDirection.Columns };
        g.Children.Add(first);
        g.Children.Add(splitter);
        g.Children.Add(second);
        if (vertical) { Avalonia.Controls.Grid.SetRow(splitter, 1); Avalonia.Controls.Grid.SetRow(second, 2); }
        else { Avalonia.Controls.Grid.SetColumn(splitter, 1); Avalonia.Controls.Grid.SetColumn(second, 2); }
        return g;
    }

    /// <summary>Khung có tiêu đề nhỏ phía trên.</summary>
    public static Control Titled(string title, Control content)
    {
        var d = new DockPanel();
        var t = Text(title, bold: true);
        DockPanel.SetDock(t, Dock.Top);
        d.Children.Add(t);
        d.Children.Add(content);
        return d;
    }

    /// <summary>DockPanel: các control đầu gắn Top theo thứ tự, control cuối lấp đầy.</summary>
    public static DockPanel TopThenFill(params Control[] controls)
    {
        var d = new DockPanel();
        for (int i = 0; i < controls.Length; i++)
        {
            if (i < controls.Length - 1) DockPanel.SetDock(controls[i], Dock.Top);
            d.Children.Add(controls[i]);
        }
        return d;
    }
}

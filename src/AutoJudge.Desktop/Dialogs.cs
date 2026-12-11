using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using AutoJudge.Core.Models;

namespace AutoJudge.Desktop;

public enum Choice { Yes, No, Cancel }

/// <summary>Hộp thoại dùng chung (Avalonia không có MessageBox sẵn) và chọn file/thư mục.</summary>
internal static class Dialogs
{
    private static Window MakeWindow(string title, Control content, double width = 460) => new()
    {
        Title = title,
        Content = new Border { Padding = new Thickness(16), Child = content },
        Width = width,
        SizeToContent = SizeToContent.Height,
        CanResize = false,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        ShowInTaskbar = false,
    };

    private static StackPanel ButtonRow(params Button[] buttons)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 6, Margin = new Thickness(0, 14, 0, 0) };
        foreach (var b in buttons) p.Children.Add(b);
        return p;
    }

    private static Task<T> Show<T>(Window owner, string title, string message, params (string Text, T Value, bool IsDefault, bool IsCancel)[] buttons)
    {
        var tcs = new TaskCompletionSource<T>();
        var body = new StackPanel();
        body.Children.Add(new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 420 });
        Window w = null!;
        var row = ButtonRow(buttons.Select(b =>
        {
            var btn = new Button { Content = b.Text, IsDefault = b.IsDefault, IsCancel = b.IsCancel, MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
            btn.Click += (_, _) => { tcs.TrySetResult(b.Value); w.Close(); };
            return btn;
        }).ToArray());
        body.Children.Add(row);
        w = MakeWindow(title, body);
        var cancelValue = buttons.FirstOrDefault(b => b.IsCancel).Value;
        w.Closed += (_, _) => tcs.TrySetResult(cancelValue);
        w.ShowDialog(owner);
        return tcs.Task;
    }

    public static Task Info(Window owner, string message) =>
        Show(owner, "NQJudge", message, ("OK", true, true, true));

    public static Task Error(Window owner, string message) =>
        Show(owner, "NQJudge – Lỗi", message, ("OK", true, true, true));

    public static Task<bool> Confirm(Window owner, string message) =>
        Show(owner, "NQJudge", message, ("Có", true, true, false), ("Không", false, false, true));

    public static Task<Choice> YesNoCancel(Window owner, string message, string yes = "Có", string no = "Không") =>
        Show(owner, "NQJudge", message, (yes, Choice.Yes, true, false), (no, Choice.No, false, false), ("Hủy", Choice.Cancel, false, true));

    /// <summary>Hỏi một chuỗi; null nếu người dùng hủy.</summary>
    public static async Task<string?> Prompt(Window owner, string title, string label, string value = "")
    {
        var box = new TextBox { Text = value };
        string? result = null;
        var ok = new Button { Content = "Đồng ý", IsDefault = true, MinWidth = 80 };
        var cancel = new Button { Content = "Hủy", IsCancel = true, MinWidth = 80 };
        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(new TextBlock { Text = label });
        body.Children.Add(box);
        body.Children.Add(ButtonRow(ok, cancel));
        var w = MakeWindow(title, body, 400);
        ok.Click += (_, _) => { result = box.Text?.Trim(); w.Close(); };
        cancel.Click += (_, _) => w.Close();
        w.Opened += (_, _) => { box.Focus(); box.SelectAll(); };
        await w.ShowDialog(owner);
        return result;
    }

    /// <summary>Chọn bài cho file bài làm có tên không trùng mã bài nào.</summary>
    public static async Task<Problem?> PickProblem(Window owner, string fileName, IReadOnlyList<Problem> problems)
    {
        var combo = new ComboBox { ItemsSource = problems, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        Problem? result = null;
        var ok = new Button { Content = "Đồng ý", IsDefault = true, MinWidth = 80 };
        var skip = new Button { Content = "Bỏ qua file", IsCancel = true };
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBlock { Text = $"File \"{fileName}\" không trùng mã bài nào. Chấm như bài:", TextWrapping = TextWrapping.Wrap });
        body.Children.Add(combo);
        body.Children.Add(ButtonRow(ok, skip));
        var w = MakeWindow("Chọn bài", body, 420);
        ok.Click += (_, _) => { result = combo.SelectedItem as Problem; w.Close(); };
        skip.Click += (_, _) => w.Close();
        await w.ShowDialog(owner);
        return result;
    }

    // ===================== Chọn file / thư mục =====================

    private static async Task<IStorageFolder?> StartFolder(TopLevel top, string? path) =>
        !string.IsNullOrWhiteSpace(path) && Directory.Exists(path) ? await top.StorageProvider.TryGetFolderFromPathAsync(path) : null;

    public static async Task<string?> PickFolder(TopLevel top, string title, string? start = null)
    {
        var result = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = await StartFolder(top, start),
        });
        return result.Count > 0 ? result[0].TryGetLocalPath() : null;
    }

    public static async Task<string[]> PickFiles(TopLevel top, string title, bool multiple, params (string Name, string[] Patterns)[] types)
    {
        var result = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = multiple,
            FileTypeFilter = types.Select(t => new FilePickerFileType(t.Name) { Patterns = t.Patterns }).Append(FilePickerFileTypes.All).ToList(),
        });
        return result.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray();
    }

    public static async Task<string?> SaveFile(TopLevel top, string title, string suggestedName, string typeName, string extension)
    {
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = extension,
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType(typeName) { Patterns = ["*." + extension] }],
        });
        return file?.TryGetLocalPath();
    }
}

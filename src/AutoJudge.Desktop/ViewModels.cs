using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using AutoJudge.Core.Models;

namespace AutoJudge.Desktop;

/// <summary>Lớp cơ sở có thông báo thay đổi thuộc tính.</summary>
public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }
}

/// <summary>Dòng trong danh sách bài.</summary>
public sealed record ProblemRow(Problem Problem, string Code, string Name, int TimeLimit, int MemoryLimit, string Io, string Checker, int TestCount, string MaxScore);

/// <summary>Dòng trong danh sách test của bài.</summary>
public sealed record TestRow(TestCase Test, string Name, string Input, string Output, string Score, string TimeLimit);

/// <summary>Một dòng nhật ký chấm.</summary>
public sealed record LogLine(string Text, IBrush Brush);

/// <summary>Nút trong cây bài làm: thí sinh (có con) hoặc một file bài làm.</summary>
public sealed class SubmissionNode : Observable
{
    private bool _isChecked;

    public required string Text { get; init; }
    public Submission? Submission { get; init; }
    public string ContestantName { get; init; } = "";
    public IBrush? Background { get; init; }
    public IBrush? Foreground { get; init; }
    public string ToolTip { get; init; } = "";
    public List<SubmissionNode> Children { get; } = [];

    /// <summary>Tick thí sinh → tick tất cả file của thí sinh đó.</summary>
    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (!Set(ref _isChecked, value)) return;
            foreach (var c in Children) c.IsChecked = value;
        }
    }
}

/// <summary>Một ô trong bảng điểm.</summary>
public sealed class ScoreCell
{
    public SubmissionResult? Result { get; init; }
    public string Text { get; init; } = "";
    public IBrush Background { get; init; } = Brushes.Transparent;
    public IBrush? Foreground { get; init; }
    public string ToolTip { get; init; } = "";
}

/// <summary>Một dòng bảng điểm (ô theo thứ tự bài).</summary>
public sealed class ScoreRow
{
    public int Rank { get; init; }
    public string Contestant { get; init; } = "";
    public ScoreCell[] Cells { get; init; } = [];
    public string Total { get; init; } = "";
}

/// <summary>Một dòng trong bảng test của form chi tiết.</summary>
public sealed record TestResultRow(TestResult Result, string Name, string Verdict, IBrush VerdictBrush, long Time, string Memory, string Score, string Message);

/// <summary>Một dòng trong khung so sánh output.</summary>
public sealed record DiffLine(string Text, IBrush Background);

/// <summary>Dòng chỉnh điểm/giới hạn từng test trong form sửa bài.</summary>
public sealed class EditableTestRow : Observable
{
    private string _score = "";
    private string _timeLimit = "";
    private string _memoryLimit = "";

    public required TestCase Test { get; init; }
    public string Name => Test.Name;
    public string Input => Path.GetFileName(Test.InputPath);
    public string Score { get => _score; set => Set(ref _score, value); }
    public string TimeLimit { get => _timeLimit; set => Set(ref _timeLimit, value); }
    public string MemoryLimit { get => _memoryLimit; set => Set(ref _memoryLimit, value); }
}

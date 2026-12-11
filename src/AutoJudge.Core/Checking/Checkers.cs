using System.Globalization;
using AutoJudge.Core.IO;

namespace AutoJudge.Core.Checking;

/// <summary>Đầu vào cho checker: đường dẫn input, output thí sinh, đáp án.</summary>
public sealed record CheckerInput(string InputPath, string OutputPath, string AnswerPath);

/// <summary>Kết quả so sánh: tỉ lệ điểm 0..1 và thông báo.</summary>
public sealed record CheckResult(double Fraction, string Message, int? FirstDiffLine = null)
{
    public static CheckResult Accepted(string message = "Đúng") => new(1, message);
    public static CheckResult Wrong(string message, int? line = null) => new(0, message, line);
}

/// <summary>So sánh output của thí sinh với đáp án.</summary>
public interface IChecker
{
    Task<CheckResult> CheckAsync(CheckerInput input, CancellationToken ct);
}

/// <summary>Lớp cơ sở cho checker so sánh văn bản trong bộ nhớ.</summary>
public abstract class TextChecker : IChecker
{
    public Task<CheckResult> CheckAsync(CheckerInput input, CancellationToken ct)
    {
        if (!File.Exists(input.OutputPath))
            return Task.FromResult(CheckResult.Wrong("Không có output"));
        return Task.FromResult(Compare(TextFile.ReadNormalized(input.OutputPath), TextFile.ReadNormalized(input.AnswerPath)));
    }

    /// <summary>So sánh hai chuỗi đã chuẩn hóa xuống dòng (LF).</summary>
    public abstract CheckResult Compare(string output, string answer);

    protected static string Clip(string s, int max = 80) =>
        s.Length <= max ? s : s[..max] + "…";
}

/// <summary>(a) So sánh chính xác từng byte (không chuẩn hóa gì).</summary>
public sealed class ExactChecker : IChecker
{
    public async Task<CheckResult> CheckAsync(CheckerInput input, CancellationToken ct)
    {
        if (!File.Exists(input.OutputPath)) return CheckResult.Wrong("Không có output");
        var a = await File.ReadAllBytesAsync(input.OutputPath, ct).ConfigureAwait(false);
        var b = await File.ReadAllBytesAsync(input.AnswerPath, ct).ConfigureAwait(false);
        return CompareBytes(a, b);
    }

    public static CheckResult CompareBytes(ReadOnlySpan<byte> output, ReadOnlySpan<byte> answer)
    {
        int n = output.CommonPrefixLength(answer);
        if (n == output.Length && n == answer.Length) return CheckResult.Accepted();

        int line = 1;
        foreach (var bt in answer[..Math.Min(n, answer.Length)]) if (bt == (byte)'\n') line++;
        if (n == output.Length) return CheckResult.Wrong($"Output ngắn hơn đáp án (khác từ byte {n})", line);
        if (n == answer.Length) return CheckResult.Wrong($"Output dài hơn đáp án (thừa từ byte {n})", line);
        return CheckResult.Wrong($"Khác tại byte {n}: mong đợi 0x{answer[n]:X2}, nhận 0x{output[n]:X2}", line);
    }
}

/// <summary>(b) So sánh theo dòng, bỏ khoảng trắng thừa cuối dòng và dòng trống cuối file.</summary>
public sealed class LineChecker(bool ignoreCase = false) : TextChecker
{
    public override CheckResult Compare(string output, string answer)
    {
        var a = SplitLines(output);
        var b = SplitLines(answer);
        var cmp = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        int n = Math.Min(a.Count, b.Count);
        for (int i = 0; i < n; i++)
        {
            if (!string.Equals(a[i], b[i], cmp))
                return CheckResult.Wrong($"Dòng {i + 1} khác: mong đợi \"{Clip(b[i])}\", nhận \"{Clip(a[i])}\"", i + 1);
        }
        if (a.Count < b.Count) return CheckResult.Wrong($"Thiếu dòng: output có {a.Count} dòng, đáp án có {b.Count} dòng", a.Count + 1);
        if (a.Count > b.Count) return CheckResult.Wrong($"Thừa dòng: output có {a.Count} dòng, đáp án có {b.Count} dòng", b.Count + 1);
        return CheckResult.Accepted();
    }

    /// <summary>Tách dòng, cắt khoảng trắng cuối mỗi dòng, bỏ các dòng trống ở cuối.</summary>
    internal static List<string> SplitLines(string s)
    {
        var lines = s.Split('\n').Select(l => l.TrimEnd(' ', '\t', '\r', '\f', '\v', '\0')).ToList();
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }
}

/// <summary>(c) So sánh theo token (tách bằng khoảng trắng bất kỳ, kể cả xuống dòng).</summary>
public sealed class TokenChecker(bool ignoreCase = false) : TextChecker
{
    public override CheckResult Compare(string output, string answer)
    {
        var cmp = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return CompareTokens(output, answer, (x, y) => string.Equals(x, y, cmp));
    }

    /// <summary>Duyệt song song token của hai chuỗi, kèm số dòng của token trong đáp án.</summary>
    internal static CheckResult CompareTokens(string output, string answer, Func<string, string, bool> equal, Func<string, string, string>? describe = null)
    {
        using var a = Tokenize(output).GetEnumerator();
        using var b = Tokenize(answer).GetEnumerator();
        int index = 0;
        while (true)
        {
            bool hasA = a.MoveNext(), hasB = b.MoveNext();
            index++;
            if (!hasA && !hasB) return CheckResult.Accepted();
            if (!hasA) return CheckResult.Wrong($"Output thiếu: hết dữ liệu ở token thứ {index}, mong đợi \"{Clip(b.Current.Text)}\"", b.Current.Line);
            if (!hasB) return CheckResult.Wrong($"Output thừa: token thứ {index} \"{Clip(a.Current.Text)}\"", a.Current.Line);
            if (!equal(a.Current.Text, b.Current.Text))
            {
                var detail = describe?.Invoke(a.Current.Text, b.Current.Text) ?? "";
                return CheckResult.Wrong($"Token thứ {index} (dòng {b.Current.Line}) khác: mong đợi \"{Clip(b.Current.Text)}\", nhận \"{Clip(a.Current.Text)}\"{detail}", b.Current.Line);
            }
        }
    }

    internal static IEnumerable<(string Text, int Line)> Tokenize(string s)
    {
        int line = 1, i = 0;
        while (i < s.Length)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i]))
            {
                if (s[i] == '\n') line++;
                i++;
            }
            if (i >= s.Length) yield break;
            int start = i;
            while (i < s.Length && !char.IsWhiteSpace(s[i])) i++;
            yield return (s[start..i], line);
        }
    }
}

/// <summary>
/// (d) So sánh token; token là số thì chấp nhận nếu sai số tuyệt đối ≤ eps HOẶC sai số tương đối ≤ eps.
/// Token không phải số thì so sánh chính xác.
/// </summary>
public sealed class FloatChecker(double epsilon) : TextChecker
{
    public double Epsilon { get; } = epsilon;

    public override CheckResult Compare(string output, string answer) =>
        TokenChecker.CompareTokens(output, answer, Equal, (x, y) =>
            TryParse(x, out var a) && TryParse(y, out var b) ? $" (sai số {Math.Abs(a - b):G6} > {Epsilon:G6})" : "");

    private bool Equal(string x, string y)
    {
        if (x == y) return true;
        if (!TryParse(x, out var a) || !TryParse(y, out var b)) return false;
        if (double.IsNaN(a) || double.IsNaN(b)) return double.IsNaN(a) && double.IsNaN(b);
        if (double.IsInfinity(a) || double.IsInfinity(b)) return a == b;
        double diff = Math.Abs(a - b);
        return diff <= Epsilon + 1e-15 || diff <= Epsilon * Math.Abs(b);
    }

    private static bool TryParse(string s, out double v) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
}

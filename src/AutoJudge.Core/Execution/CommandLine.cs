using System.Text;

namespace AutoJudge.Core.Execution;

/// <summary>Xử lý template lệnh: tách tham số, thay placeholder, ghép command line kiểu Windows.</summary>
public static class CommandLine
{
    /// <summary>
    /// Tách template thành danh sách tham số. Dấu nháy kép nhóm phần có khoảng trắng và bị loại bỏ,
    /// vd <c>-o"{exe}" "{src}"</c> → [<c>-o{exe}</c>, <c>{src}</c>].
    /// </summary>
    public static List<string> SplitTemplate(string template)
    {
        var args = new List<string>();
        var sb = new StringBuilder();
        bool inQuotes = false, hasToken = false;
        foreach (var ch in template)
        {
            if (ch == '"') { inQuotes = !inQuotes; hasToken = true; continue; }
            if (char.IsWhiteSpace(ch) && !inQuotes)
            {
                if (hasToken) { args.Add(sb.ToString()); sb.Clear(); hasToken = false; }
                continue;
            }
            sb.Append(ch);
            hasToken = true;
        }
        if (hasToken) args.Add(sb.ToString());
        return args;
    }

    /// <summary>Thay các placeholder {key} trong chuỗi (không phân biệt hoa thường).</summary>
    public static string Expand(string text, IReadOnlyDictionary<string, string> variables)
    {
        if (!text.Contains('{')) return text;
        var sb = new StringBuilder(text);
        foreach (var (key, value) in variables)
            sb.Replace("{" + key + "}", value);
        return sb.ToString();
    }

    /// <summary>Tách template rồi thay placeholder cho từng tham số (an toàn với đường dẫn có khoảng trắng).</summary>
    public static List<string> ExpandTemplate(string template, IReadOnlyDictionary<string, string> variables) =>
        SplitTemplate(template).Select(a => Expand(a, variables)).ToList();

    /// <summary>Ghép danh sách tham số thành command line theo quy tắc CommandLineToArgvW của Windows.</summary>
    public static string Join(IEnumerable<string> args)
    {
        var sb = new StringBuilder();
        foreach (var arg in args)
        {
            if (sb.Length > 0) sb.Append(' ');
            AppendQuoted(sb, arg);
        }
        return sb.ToString();
    }

    private static void AppendQuoted(StringBuilder sb, string arg)
    {
        if (arg.Length > 0 && !arg.Any(c => char.IsWhiteSpace(c) || c == '"'))
        {
            sb.Append(arg);
            return;
        }
        sb.Append('"');
        for (int i = 0; i < arg.Length; i++)
        {
            int backslashes = 0;
            while (i < arg.Length && arg[i] == '\\') { backslashes++; i++; }

            if (i == arg.Length)
            {
                // Dấu \ ở cuối phải nhân đôi vì ngay sau là dấu nháy đóng.
                sb.Append('\\', backslashes * 2);
                break;
            }
            if (arg[i] == '"')
            {
                sb.Append('\\', backslashes * 2 + 1).Append('"');
            }
            else
            {
                sb.Append('\\', backslashes).Append(arg[i]);
            }
        }
        sb.Append('"');
    }
}

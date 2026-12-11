using System.Text;

namespace AutoJudge.Core.IO;

/// <summary>Tiện ích đọc file văn bản: UTF-8 có/không BOM, chuẩn hóa xuống dòng, đọc phần đầu file lớn.</summary>
public static class TextFile
{
    private static readonly UTF8Encoding Utf8NoThrow = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    /// <summary>Giải mã UTF-8, bỏ BOM nếu có.</summary>
    public static string Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            bytes = bytes[3..];
        return Utf8NoThrow.GetString(bytes);
    }

    /// <summary>Đọc toàn bộ file dạng UTF-8 và chuẩn hóa CRLF/CR thành LF.</summary>
    public static string ReadNormalized(string path) => NormalizeNewLines(Decode(File.ReadAllBytes(path)));

    public static string NormalizeNewLines(string s) =>
        s.Contains('\r') ? s.Replace("\r\n", "\n").Replace('\r', '\n') : s;

    /// <summary>Đọc tối đa <paramref name="maxBytes"/> byte đầu file để xem trước.</summary>
    public static string ReadPreview(string path, int maxBytes, out bool truncated)
    {
        truncated = false;
        if (!File.Exists(path)) return "";
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var len = (int)Math.Min(fs.Length, maxBytes);
        truncated = fs.Length > maxBytes;
        var buf = new byte[len];
        fs.ReadExactly(buf);
        return NormalizeNewLines(Decode(buf));
    }
}

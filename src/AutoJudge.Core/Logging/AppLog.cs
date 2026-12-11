namespace AutoJudge.Core.Logging;

/// <summary>Ghi log ra file %LOCALAPPDATA%/NQJudge/logs/yyyy-MM-dd.log (an toàn đa luồng, không bao giờ ném lỗi).</summary>
public static class AppLog
{
    private static readonly Lock Gate = new();

    public static string LogDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NQJudge", "logs");

    public static string CurrentLogFile => Path.Combine(LogDirectory, DateTime.Now.ToString("yyyy-MM-dd") + ".log");

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message}{Environment.NewLine}{ex}");

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(LogDirectory);
                File.AppendAllText(CurrentLogFile, $"{DateTime.Now:HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Ghi log thất bại thì bỏ qua – không để ảnh hưởng việc chấm.
        }
    }
}

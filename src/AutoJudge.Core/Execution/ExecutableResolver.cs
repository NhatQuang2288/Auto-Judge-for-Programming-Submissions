namespace AutoJudge.Core.Execution;

/// <summary>Tìm đường dẫn đầy đủ của chương trình (theo PATH và PATHEXT trên Windows).</summary>
public static class ExecutableResolver
{
    public static string? Resolve(string fileName, IEnumerable<string>? extraDirectories = null)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        fileName = fileName.Trim().Trim('"');

        var extensions = OperatingSystem.IsWindows()
            ? new[] { "" }.Concat((Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD")
                .Split(';', StringSplitOptions.RemoveEmptyEntries)).ToArray()
            : [""];

        if (Path.IsPathRooted(fileName) || fileName.Contains(Path.DirectorySeparatorChar) || fileName.Contains('/'))
            return TryWithExtensions(Path.GetFullPath(fileName), extensions);

        var dirs = (extraDirectories ?? []).Concat(
            (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
        foreach (var dir in dirs)
        {
            try
            {
                if (TryWithExtensions(Path.Combine(dir.Trim().Trim('"'), fileName), extensions) is { } found)
                    return found;
            }
            catch (ArgumentException)
            {
                // Bỏ qua mục PATH không hợp lệ.
            }
        }
        return null;
    }

    private static string? TryWithExtensions(string basePath, string[] extensions)
    {
        foreach (var ext in extensions)
        {
            var candidate = basePath + ext;
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}

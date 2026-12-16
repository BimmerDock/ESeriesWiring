namespace ESeriesWiring.Services;

/// <summary>
/// A small file log: one file per day in %LOCALAPPDATA%\ESeriesWiring\Logs. Files older than <see cref="MaxAge"/> are
/// removed at every start, so the logs never fill the disk.
/// </summary>
public static class Log
{
    /// <summary>How long a day's log is kept.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);

    static readonly object Gate = new();

    public static string Folder { get; } = Path.Combine(AppInfo.DataFolder, "Logs");

    public static string CurrentFile { get; } = Path.Combine(Folder, $"ESeriesWiring_{DateTime.Now:yyyy-MM-dd}.log");

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex == null ? message : $"{message}{Environment.NewLine}{ex}");

    public static void Start()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            RemoveOld(new DirectoryInfo(Folder), DateTime.Now - MaxAge);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        Info($"ESeries Wiring {AppInfo.VersionText} started ({Environment.OSVersion}, {(Environment.Is64BitProcess ? "64" : "32")}-bit process)");
    }

    /// <summary>Removes the day files older than the limit (by the day in their name).</summary>
    internal static int RemoveOld(DirectoryInfo folder, DateTime limit)
    {
        int removed = 0;
        foreach (var file in folder.GetFiles("ESeriesWiring_*.log"))
        {
            var day = file.Name["ESeriesWiring_".Length..^".log".Length];
            if (!DateTime.TryParseExact(day, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var date) || date >= limit.Date)
                continue;
            try
            {
                file.Delete();
                removed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        return removed;
    }

    static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(CurrentFile, $"{DateTime.Now:HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}");
            }
        }
        catch (IOException)
        {
            // Logging must never break the app
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

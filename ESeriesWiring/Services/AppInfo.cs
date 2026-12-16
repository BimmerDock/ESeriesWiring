namespace ESeriesWiring.Services;

public static class AppInfo
{
    public const string Publisher = "BimmerDock";
    public const string WebsiteUrl = "https://bimmerdock.com";
    public const string RepositoryUrl = "https://github.com/BimmerDock/ESeriesWiring";
    public const string LatestReleaseApiUrl = "https://api.github.com/repos/BimmerDock/ESeriesWiring/releases/latest";

    public static Version Version { get; } = Normalize(typeof(AppInfo).Assembly.GetName().Version ?? new Version(0, 0, 0));

    public static string VersionText => Version.ToString(3);

    /// <summary>Major.Minor.Build only, so that 1.2.0 and 1.2.0.0 compare as equal.</summary>
    public static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    /// <summary>Per-user data of the app: settings, logs. %LOCALAPPDATA%\ESeriesWiring</summary>
    public static string DataFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ESeriesWiring");
}

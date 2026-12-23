using ESeriesWiring.Core.Library;
using ESeriesWiring.Localization;
using Microsoft.Data.Sqlite;

namespace ESeriesWiring.Services;

/// <summary>The library that is open in the app.</summary>
public static class LibraryService
{
    /// <summary>Shared by all users of the PC, next to the data of the other BimmerDock apps.</summary>
    public static string DefaultPath { get; internal set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "BimmerDock", "Wiring", "wds" + LibraryFile.Extension);

    public static string CurrentPath => AppSettings.Current.LibraryPath ?? DefaultPath;

    public static WiringLibrary? Library { get; private set; }

    /// <summary>Why the library could not be opened; null when it is open or there is none yet.</summary>
    public static string? Error { get; private set; }

    public static event Action? Changed;

    /// <summary>Opens the library of the settings, if there is one.</summary>
    public static void OpenCurrent()
    {
        Library = null;
        Error = null;
        if (File.Exists(CurrentPath))
        {
            try
            {
                Library = WiringLibrary.Open(CurrentPath);
                Library.Prepare();
                Log.Info($"Library opened: {string.Join(", ", Library.Editions.Select(e => (e.IsIsta ? "ISTA " : e.IsManuals ? "PDF " : "v") + e.Version))}, {Library.Models.Count} models");
            }
            catch (Exception ex) when (ex is LibraryFormatException or SqliteException or IOException or UnauthorizedAccessException)
            {
                Log.Error($"Library {CurrentPath} cannot be opened", ex);
                Error = ex is LibraryFormatException format ? Loc.T(format.IsNewer ? "Library.Error.Newer" : "Library.Error.Format") : Loc.T("Library.Error.Open", ex.Message);
            }
        }
        else if (AppSettings.Current.LibraryPath != null)
        {
            Error = Loc.T("Library.Error.Missing", CurrentPath);
        }
        MarkService.Load(Library?.FilePath);
        Changed?.Invoke();
    }

    /// <summary>Opens the library at its usual place, after it was put there.</summary>
    public static void OpenDefault()
    {
        AppSettings.Current.LibraryPath = null;
        AppSettings.Save();
        OpenCurrent();
    }
}

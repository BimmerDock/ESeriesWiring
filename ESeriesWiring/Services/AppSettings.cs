using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using ESeriesWiring.Core.Vehicles;
using ESeriesWiring.Localization;

namespace ESeriesWiring.Services;

public enum ThemeChoice
{
    System,
    Light,
    Dark,
}

/// <summary>Saved size and position of the main window (device independent pixels).</summary>
public sealed class WindowPlacementData
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }
}

/// <summary>What the user told about a car, remembered per model.</summary>
public sealed class CarFilterData
{
    /// <summary>One of several bodies of the model (E91), or null for all.</summary>
    public string? Chassis { get; set; }

    public string? Engine { get; set; }

    /// <summary>yyyy-MM</summary>
    public string? BuildMonth { get; set; }

    public Steering Steering { get; set; }

    /// <summary>The type (PG21) that a chassis number told.</summary>
    public string? Type { get; set; }

    /// <summary>The codes of the optional equipment, or null when the user has not told.</summary>
    public List<string>? Equipment { get; set; }

    /// <summary>Show what is for equipment this type was never sold with too.</summary>
    public bool ShowUnavailable { get; set; }
}

/// <summary>
/// User preferences, stored as JSON in %LOCALAPPDATA%\ESeriesWiring\settings.json.
/// A missing or damaged file simply gives the defaults.
/// </summary>
public sealed class AppSettings
{
    static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string FilePath { get; } = Path.Combine(AppInfo.DataFolder, "settings.json");

    public static AppSettings Current { get; private set; } = new();

    public AppLanguage? Language { get; set; }

    public ThemeChoice Theme { get; set; } = ThemeChoice.System;

    public WindowPlacementData? Window { get; set; }

    public bool NavigationExpanded { get; set; } = true;

    /// <summary>The library file; null: the default place.</summary>
    public string? LibraryPath { get; set; }

    /// <summary>Model codes (e46), the last one first.</summary>
    public List<string> RecentCars { get; set; } = [];

    public Dictionary<string, CarFilterData> CarFilters { get; set; } = [];

    /// <summary>Show the colours of the wires below their labels.</summary>
    public bool WireColours { get; set; } = true;

    /// <summary>Draw the wires in their own colours when the app starts.</summary>
    public bool PaintWires { get; set; } = true;

    /// <summary>White paper in the dark theme too.</summary>
    public bool LightDiagrams { get; set; }

    /// <summary>The saved language, or Hungarian on a Hungarian Windows and English everywhere else.</summary>
    [JsonIgnore]
    public AppLanguage EffectiveLanguage =>
        Language ?? (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "hu" ? AppLanguage.Hungarian : AppLanguage.English);

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath))
                Current = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Warn($"Settings could not be read, using defaults: {ex.Message}");
            Current = new AppSettings();
        }
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(AppInfo.DataFolder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Current, JsonOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Settings could not be saved: {ex.Message}");
        }
    }
}

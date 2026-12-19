namespace ESeriesWiring.Core.Vehicles;

/// <summary>A chassis number as the user types it: all 17 characters, or only the last seven.</summary>
public static class Vin
{
    public const int Length = 17, ShortLength = 7;

    /// <summary>The number without spaces and in capitals; null when the text cannot be one.</summary>
    public static string? Parse(string text)
    {
        // A chassis number never has these three letters, since they look like digits
        string vin = string.Concat(text.Where(c => !char.IsWhiteSpace(c) && c != '-')).ToUpperInvariant().Replace('O', '0').Replace('Q', '0').Replace('I', '1');
        // The last five are always digits: "battery" is no chassis number
        return vin.Length is Length or ShortLength && vin.All(char.IsAsciiLetterOrDigit) && vin[^5..].All(char.IsAsciiDigit) ? vin : null;
    }
}

/// <summary>The car a chassis number belongs to.</summary>
/// <param name="Type">BMW's code of the type (PG21).</param>
/// <param name="Chassis">E90</param>
/// <param name="Engine">N47; empty when the app does not know the engine.</param>
/// <param name="Name">What it was sold as (318d).</param>
/// <param name="BuildMonth">The first day of the month.</param>
/// <param name="IsAutomatic">Null when it is not known.</param>
public sealed record VinCar(string Type, string Chassis, string Engine, Steering Steering, string Name, DateOnly BuildMonth, bool? IsAutomatic);

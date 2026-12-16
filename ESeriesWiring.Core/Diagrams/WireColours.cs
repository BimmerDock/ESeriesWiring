namespace ESeriesWiring.Core.Diagrams;

/// <summary>A wire colour of BMW diagrams; the codes are the German abbreviations.</summary>
public sealed record WireColour(string Code, string Hex);

/// <summary>Reads wire labels such as "BR" or "WS/RT/GE": the first colour is the wire, the others are its stripes.</summary>
public static class WireColours
{
    public static IReadOnlyList<WireColour> All { get; } =
    [
        new("BL", "#1F6FD6"), new("BR", "#8A5430"), new("GE", "#F2C511"), new("GN", "#2E9E44"), new("GR", "#8E959C"), new("OR", "#F0801E"),
        new("RS", "#F08DB5"), new("RT", "#D92B2B"), new("SW", "#1C1C1C"), new("VI", "#8445B5"), new("WS", "#FFFFFF"), new("TR", "#D9E4EA"),
    ];

    /// <summary>Null when the text is not a wire label.</summary>
    public static IReadOnlyList<WireColour>? Parse(string text)
    {
        text = text.Trim();
        if (text.Length is < 2 or > 11 || text.Length % 3 != 2)
            return null;
        var result = new List<WireColour>();
        foreach (string code in text.Split('/'))
        {
            // A few diagrams have violet with its English letters
            if (All.FirstOrDefault(c => c.Code == (code == "VT" ? "VI" : code)) is not { } colour)
                return null;
            result.Add(colour);
        }
        return result;
    }
}

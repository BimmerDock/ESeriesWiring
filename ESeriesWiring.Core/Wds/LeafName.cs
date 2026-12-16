using System.Text.RegularExpressions;

namespace ESeriesWiring.Core.Wds;

/// <summary>
/// The name of a document split into what it is and for which cars it is meant:
/// "Fuel pump (N52 engine) (as of 2005_09)" → "Fuel pump" and "N52 engine · as of 09/2005".
/// </summary>
public sealed partial record LeafName(string Name, string Condition)
{
    public static LeafName Split(string text)
    {
        // Brackets at the very end, with everything between them; those inside the name stay where they are
        int end = text.Length, depth = 0;
        for (int i = text.Length - 1; i >= 0; i--)
        {
            if (text[i] == ')')
                depth++;
            else if (text[i] == '(' && depth > 0 && --depth == 0)
                end = i;
            else if (depth == 0 && text[i] != ' ')
                break;
        }
        // Unbalanced, or nothing but brackets: leave it alone
        if (depth != 0 || string.IsNullOrWhiteSpace(text[..end]))
            return new LeafName(text, "");
        string condition = string.Join(" · ", Vehicles.LeafCondition.Groups(text[end..]).Select(g => g.Trim()));
        return new LeafName(text[..end].TrimEnd(), Date().Replace(condition, m => $"{int.Parse(m.Groups[2].Value):00}/{m.Groups[1].Value}"));
    }

    [GeneratedRegex(@"\b((?:19|20)\d\d)_(\d{1,2})\b")]
    private static partial Regex Date();
}

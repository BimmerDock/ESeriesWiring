using System.Text.RegularExpressions;
using BimmerDock.Ista;

namespace ESeriesWiring.Core.Vehicles;

/// <summary>
/// The conditions WDS writes in brackets at the end of a document's name, for example
/// "(N52 engine or N53 engine) (left-hand drive as of 2005_09 up to 2007_09)".
/// Only what is certain counts: equipment, body and similar words are left open ("perhaps"), so a document is never hidden
/// just because its condition was not understood.
/// </summary>
public static partial class LeafCondition
{
    /// <summary>False only when the conditions in the name clearly exclude the car.</summary>
    public static bool Applies(string name, VehicleFilter filter) =>
        filter.IsEmpty || Groups(name).All(g => new Parser(g, filter).Evaluate() != false);

    /// <summary>The engines (M57, N52…) that the conditions in a name mention.</summary>
    public static IEnumerable<string> EnginesIn(string name) =>
        Groups(name).SelectMany(g => Word().Matches(g)).Select(m => Engines.FamilyOf(m.Value)).OfType<string>().Distinct();

    /// <summary>The texts of the outermost brackets.</summary>
    internal static IEnumerable<string> Groups(string name)
    {
        int depth = 0, start = 0;
        for (int i = 0; i < name.Length; i++)
        {
            if (name[i] == '(' && depth++ == 0)
                start = i + 1;
            else if (name[i] == ')' && depth > 0 && --depth == 0)
                yield return name[start..i];
        }
    }

    /// <summary>
    /// or: alternatives; with, and, without: all must hold; a comma separates alternatives too (the more permissive
    /// reading). Dates stand behind the expression they belong to.
    /// </summary>
    sealed class Parser
    {
        readonly List<string> tokens;
        readonly VehicleFilter filter;
        int position;

        public Parser(string text, VehicleFilter filter)
        {
            this.filter = filter;
            tokens = Token().Split(text).Select(t => t.Trim()).Where(t => t.Length > 0).ToList();
        }

        public bool? Evaluate()
        {
            bool? result = Alternatives();
            // A stray bracket: nothing can be said for certain
            return position < tokens.Count ? null : result;
        }

        bool? Alternatives()
        {
            bool? result = All();
            while (Take("or") || Take(","))
                result = Or(result, All());
            return result;
        }

        bool? All()
        {
            bool? result = true;
            bool any = false;
            while (position < tokens.Count && tokens[position] is not ("or" or "," or ")"))
            {
                if (Take("with") || Take("and"))
                    continue;
                result = And(result, Take("without") ? Not(Operand()) : Operand());
                any = true;
            }
            return any ? result : null;
        }

        bool? Operand()
        {
            if (position >= tokens.Count || tokens[position] is "or" or "," or ")")
                return null;
            if (!Take("("))
                return Atom(tokens[position++]);
            bool? inner = Alternatives();
            Take(")");
            return inner;
        }

        bool Take(string token)
        {
            if (position >= tokens.Count || !tokens[position].Equals(token, StringComparison.OrdinalIgnoreCase))
                return false;
            position++;
            return true;
        }

        bool? Atom(string text)
        {
            if (DateBound().Match(text) is { Success: true } date)
            {
                if (filter.BuildMonth is not { } built)
                    return null;
                int month = int.Parse(date.Groups[2].Value) * 12 + int.Parse(date.Groups[3].Value);
                int car = built.Year * 12 + built.Month;
                // The month of a change can be either side of it
                return date.Groups[1].Value.StartsWith("up", StringComparison.OrdinalIgnoreCase) ? car <= month : car >= month;
            }

            if (Engines.FamilyOf(text) is { } engine)
            {
                if (filter.Engine == null)
                    return null;
                if (filter.Engine != engine)
                    return false;
                // "M62 sedan", "M57/TU2 engine": the engine fits, the rest is not known
                return text.Equals(engine + " engine", StringComparison.OrdinalIgnoreCase) ? true : null;
            }

            if (filter.Engine != null && text.Equals("Diesel engine", StringComparison.OrdinalIgnoreCase))
                return Engines.IsDiesel(filter.Engine);
            if (filter.Engine != null && text.Equals("Petrol engine", StringComparison.OrdinalIgnoreCase))
                return !Engines.IsDiesel(filter.Engine);

            if (SteeringSide().Match(text) is { Success: true } side)
            {
                if (filter.Steering == Steering.Unknown)
                    return null;
                bool left = side.Groups[1].Value.StartsWith("l", StringComparison.OrdinalIgnoreCase);
                if (left != (filter.Steering == Steering.Left))
                    return false;
                return side.Length == text.Length ? true : null;
            }

            var chassis = SeriesName().IsMatch(text) ? Chassis().Matches(text).Select(m => m.Value).ToArray() : [];
            if (chassis.Length > 0 && filter.Chassis.Count > 0)
            {
                int fitting = filter.Chassis.Count(chassis.Contains);
                return fitting == 0 ? false : fitting == filter.Chassis.Count ? true : null;
            }
            return null;
        }

        static bool? Or(bool? a, bool? b) => a == true || b == true ? true : a == null || b == null ? null : false;

        static bool? And(bool? a, bool? b) => a == false || b == false ? false : a == null || b == null ? null : true;

        static bool? Not(bool? a) => !a;
    }

    /// <summary>Splits at the connecting words and brackets and before every date; the separators are kept.</summary>
    [GeneratedRegex(@"(\(|\)|,(?=\s)|(?<![\w-])(?:or|and|with|without)(?![\w-])|(?:as of|from|up to)\s+\d{4}_\d{1,2})", RegexOptions.IgnoreCase)]
    private static partial Regex Token();

    [GeneratedRegex(@"^(as of|from|up to)\s+(\d{4})_(\d{1,2})$", RegexOptions.IgnoreCase)]
    private static partial Regex DateBound();

    [GeneratedRegex(@"\b(left|right|L|R)(?:-hand drive|HD)\b|(?<=_)(L|R)HD\b", RegexOptions.IgnoreCase)]
    private static partial Regex SteeringSide();

    /// <summary>"3 Series_E90/E91/E92/E93", "Z-Reihe_Z4-E89"</summary>
    [GeneratedRegex(@"^\w+[ -](?:Series|Reihe)_", RegexOptions.IgnoreCase)]
    private static partial Regex SeriesName();

    [GeneratedRegex(@"\b[EF]\d\d\b")]
    private static partial Regex Chassis();

    [GeneratedRegex(@"(?<![\w/])[MNSW]\d\d[^\s(),]*")]
    private static partial Regex Word();
}

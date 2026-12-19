namespace ESeriesWiring.Core.Vehicles;

public enum NeedKind
{
    /// <summary>Optional equipment, by BMW's code for it: 522.</summary>
    Option,

    /// <summary>One of several control units for the same purpose: cicr.</summary>
    ControlUnit,

    /// <summary>Something ISTA asks the mechanic about.</summary>
    Other,
}

/// <summary>
/// What a car must have (or must not have) for a document, beyond what its type and month of production tell: the
/// part of a rule of ISTA that only the car itself can answer.
/// </summary>
public abstract class Need
{
    /// <param name="without">The car must not have it.</param>
    public sealed class One(NeedKind kind, string code, bool without) : Need
    {
        public NeedKind Kind { get; } = kind;

        public string Code { get; } = code;

        public bool Without { get; } = without;

        protected override string Write() => $"{(Without ? "!" : "")}{Letters[(int)Kind]}{Code}";
    }

    public sealed class All(IReadOnlyList<Need> parts) : Need
    {
        public IReadOnlyList<Need> Parts { get; } = parts;

        protected override string Write() => $"&({string.Join(',', Parts)})";
    }

    public sealed class Any(IReadOnlyList<Need> parts) : Need
    {
        public IReadOnlyList<Need> Parts { get; } = parts;

        protected override string Write() => $"|({string.Join(',', Parts)})";
    }

    const string Letters = "SCE";

    string? text;

    Need()
    {
    }

    /// <summary>Nothing: every car will do.</summary>
    public static Need None { get; } = new All([]);

    /// <summary>No car can have it.</summary>
    public static Need Impossible { get; } = new Any([]);

    /// <summary>A code as it can be written: the names of ISTA may contain anything.</summary>
    public static string Clean(string code) => string.Concat(code.Trim().Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '.' or '+' or '*' ? c : '_'));

    public static Need AllOf(IEnumerable<Need> needs) => Join(needs, all: true);

    public static Need AnyOf(IEnumerable<Need> needs) => Join(needs, all: false);

    static Need Join(IEnumerable<Need> needs, bool all)
    {
        Need neutral = all ? None : Impossible, decisive = all ? Impossible : None;
        var parts = new SortedDictionary<string, Need>(StringComparer.Ordinal);
        foreach (var part in needs.SelectMany(n => PartsOf(n, all) ?? [n]))
        {
            if (part == decisive)
                return decisive;
            if (part != neutral)
                parts.TryAdd(part.ToString(), part);
        }
        // "With it and without it"
        if (parts.Values.OfType<One>().Any(o => !o.Without && parts.ContainsKey("!" + o)))
            return decisive;
        // "A, or A and B" is A
        var left = parts.Values.Where(p => PartsOf(p, !all) is not { } inner || !inner.Any(i => parts.ContainsKey(i.ToString()))).ToList();
        return left.Count switch { 0 => neutral, 1 => left[0], _ => all ? new All(left) : new Any(left) };
    }

    static IReadOnlyList<Need>? PartsOf(Need need, bool all) => need switch
    {
        All a when all && a != None => a.Parts,
        Any a when !all && a != Impossible => a.Parts,
        _ => null,
    };

    /// <summary>Everything that is asked for.</summary>
    public IEnumerable<One> Flatten() => this switch
    {
        One one => [one],
        All all => all.Parts.SelectMany(p => p.Flatten()),
        Any any => any.Parts.SelectMany(p => p.Flatten()),
        _ => [],
    };

    /// <summary>True, false or (null) not to be told.</summary>
    /// <param name="has">Whether the car has a thing; null when that is not known.</param>
    public bool? Evaluate(Func<One, bool?> has)
    {
        switch (this)
        {
            case One one:
                return has(one) is { } there ? there != one.Without : null;
            case All all:
            {
                var answers = all.Parts.Select(p => p.Evaluate(has)).ToList();
                return answers.Contains(false) ? false : answers.Contains(null) ? null : true;
            }
            case Any any:
            {
                var answers = any.Parts.Select(p => p.Evaluate(has)).ToList();
                return answers.Contains(true) ? true : answers.Contains(null) ? null : false;
            }
            default:
                return null;
        }
    }

    /// <summary>"&amp;(!S522,|(Ccicmr,Ccicr))"; equal needs have equal texts.</summary>
    public sealed override string ToString() => text ??= Write();

    protected abstract string Write();

    /// <exception cref="FormatException"/>
    public static Need Parse(string text)
    {
        int position = 0;
        var need = Read();
        return position == text.Length ? need : throw new FormatException(text);

        Need Read()
        {
            char first = position < text.Length ? text[position] : throw new FormatException(text);
            if (first is '&' or '|')
            {
                position += 2;
                var parts = new List<Need>();
                while (position < text.Length && text[position] != ')')
                {
                    parts.Add(Read());
                    if (position < text.Length && text[position] == ',')
                        position++;
                }
                position++;
                return first == '&' ? AllOf(parts) : AnyOf(parts);
            }
            bool without = first == '!';
            if (without)
                position++;
            int end = text.AsSpan(position).IndexOfAny(',', ')') is >= 0 and var at ? position + at : text.Length;
            int kind = end - position > 1 ? Letters.IndexOf(text[position]) : -1;
            if (kind < 0)
                throw new FormatException(text);
            var one = new One((NeedKind)kind, text[(position + 1)..end], without);
            position = end;
            return one;
        }
    }
}

/// <summary>The optional equipment of a car as codes.</summary>
public static class OptionCodes
{
    /// <summary>"205 522 609", and the ways other programs write them: "S205A", "$522", "0609". Words are no codes.</summary>
    public static IReadOnlyList<string> Parse(string text)
    {
        string words = string.Concat(text.ToUpperInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : ' '));
        return words.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(word => word switch
        {
            { Length: 3 } => word,
            { Length: 4 } when word[0] is '0' or 'S' => word[1..],
            { Length: 5 } when word[0] == 'S' && word[4] == 'A' => word[1..4],
            _ => "",
        }).Where(code => code.Any(char.IsAsciiDigit)).Distinct().ToList();
    }
}

/// <summary>What a type could be ordered with at all.</summary>
/// <param name="From">The month the list starts with (yyyyMM); nothing is known of earlier cars.</param>
public sealed record TypeOptions(int From, IReadOnlySet<string> Codes);

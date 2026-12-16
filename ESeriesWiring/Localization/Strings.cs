namespace ESeriesWiring.Localization;

/// <summary>
/// All UI texts, English and Hungarian side by side so that no translation can be forgotten.
/// Each area of the app has its own file (Strings.*.cs); a unit test checks that every key is unique and complete.
/// </summary>
static partial class Strings
{
    static Dictionary<string, (string En, string Hu)>? table;

    // Built on first use: the static arrays live in several partial files, whose initialization order is not defined
    public static IReadOnlyDictionary<string, (string En, string Hu)> Table => table ??= Build();

    public static IEnumerable<(string Key, string En, string Hu)> All =>
        new[] { Shell, Cars, Workspace, Legend, Help, Library, Settings, About }.SelectMany(entries => entries);

    static Dictionary<string, (string En, string Hu)> Build()
    {
        var result = new Dictionary<string, (string En, string Hu)>(StringComparer.Ordinal);
        foreach (var (key, en, hu) in All)
        {
            // A duplicate key throws here, so it shows up at the first start
            result.Add(key, (en, hu));
            System.Diagnostics.Debug.Assert(en.Length > 0 && hu.Length > 0, $"Missing translation for {key}");
        }
        return result;
    }
}

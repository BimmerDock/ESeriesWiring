using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using ESeriesWiring.Localization;

namespace ESeriesWiring.Tests;

public partial class StringsTests
{
    [Fact]
    public void Every_key_is_unique_and_translated()
    {
        var all = Strings.All.ToList();
        Assert.Equal(all.Count, all.Select(e => e.Key).Distinct().Count());
        Assert.All(all, e =>
        {
            Assert.False(string.IsNullOrWhiteSpace(e.En), e.Key);
            Assert.False(string.IsNullOrWhiteSpace(e.Hu), e.Key);
            // The same placeholders in both languages
            Assert.Equal(Placeholders(e.En), Placeholders(e.Hu));
        });
    }

    [Fact]
    public void Every_key_used_in_the_app_exists()
    {
        string app = Path.Combine(SourceFolder(), "..", "ESeriesWiring");
        var used = new SortedSet<string>();
        foreach (string file in Directory.EnumerateFiles(app, "*.*", SearchOption.AllDirectories)
                     .Where(f => (f.EndsWith(".xaml") || f.EndsWith(".cs")) && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
        {
            // The texts themselves (and the examples in Loc's comments) are not uses
            if (file.Contains($"{Path.DirectorySeparatorChar}Localization{Path.DirectorySeparatorChar}"))
                continue;
            string text = File.ReadAllText(file);
            foreach (Match m in XamlKey().Matches(text))
                used.Add(m.Groups[1].Value);
            foreach (Match m in CodeKey().Matches(text))
            {
                // "Wire." + code: put together below
                if (!m.Groups[1].Value.EndsWith('.'))
                    used.Add(m.Groups[1].Value);
            }
        }
        // Keys put together in code
        used.UnionWith(Enum.GetNames<Core.Wds.DocKind>().Select(k => "Kind." + k));
        used.UnionWith(Enum.GetNames<Core.Library.BuildPhase>().Select(p => "Import.Phase." + p));
        used.UnionWith(Enumerable.Range(1, 8).Select(n => $"Legend.symbol0{n}"));
        used.UnionWith(ViewModels.HelpViewModel.Contents.SelectMany(s => s.Items).Select(i => i.Key + ".Text"));
        used.UnionWith(Core.Diagrams.WireColours.All.Select(c => "Wire." + c.Code));

        Assert.NotEmpty(used);
        Assert.Equal([], used.Where(k => !Strings.Table.ContainsKey(k)).ToArray());
        // And no leftovers the other way round
        Assert.Equal([], Strings.Table.Keys.Where(k => !used.Contains(k) && !k.StartsWith("Series.")).ToArray());
    }

    static string[] Placeholders(string text) => Regex.Matches(text, @"\{\d+\}").Select(m => m.Value).Distinct().Order().ToArray();

    static string SourceFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    [GeneratedRegex(@"\{l:T ([\w.]+)\}")]
    private static partial Regex XamlKey();

    // Every string literal shaped like a key of one of the areas
    [GeneratedRegex(@"""((?:App|Nav|Shell|Common|Update|Error|Kind|Wire|Cars?|Series|Workspace|Edition|Tree|Filter|Search|Tab|Tool|Print|Legend|Help|Doc|Component|Follow|Library|Import|Ista|Manuals|Sheets|Video|Mark|Side|Open|Save|Pins|Settings|About)\.[\w.]+)""")]
    private static partial Regex CodeKey();
}

using ESeriesWiring.Core.Wds;

namespace ESeriesWiring.Core.Ista;

/// <summary>
/// Puts what only ISTA has into the tree of WDS. The folders of WDS stay as they are; where a folder of ISTA belongs is
/// told by its component code, its name, or by the documents that both have.
/// </summary>
static class IstaMerger
{
    /// <param name="wds">Is changed.</param>
    /// <param name="fitOf">The fit of a document, 0 when ISTA does not have it or says nothing.</param>
    public static WdsNode Merge(WdsNode wds, WdsNode ista, Func<string, int> fitOf)
    {
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in wds.Descendants().Where(n => n.IsDocument))
        {
            known.Add(node.DocKey!);
            node.Fit = fitOf(node.DocKey!);
        }
        foreach (var top in ista.Children)
        {
            var target = wds.Children.FirstOrDefault(c => !c.IsDocument && SameName(c, top));
            if (target == null)
            {
                if (Reduce(top, known) is { } whole)
                    wds.Children.Add(whole);
                continue;
            }
            new Placing(target, known).Place(top, target);
        }
        return wds;
    }

    sealed class Placing
    {
        readonly HashSet<string> known;
        readonly Dictionary<string, List<WdsNode>> foldersOf = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, WdsNode> components = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<WdsNode, WdsNode> parents = [];
        readonly Dictionary<WdsNode, WdsNode?> elected = [];

        public Placing(WdsNode top, HashSet<string> known)
        {
            this.known = known;
            Index(top);
        }

        void Index(WdsNode folder)
        {
            foreach (var node in folder.Children)
            {
                if (node.IsDocument)
                {
                    if (!foldersOf.TryGetValue(node.DocKey!, out var list))
                        foldersOf[node.DocKey!] = list = [];
                    list.Add(folder);
                    continue;
                }
                parents[node] = folder;
                if (node.Code != null)
                    components.TryAdd(node.Code, node);
                Index(node);
            }
        }

        public void Place(WdsNode source, WdsNode target)
        {
            foreach (var child in source.Children)
            {
                if (child.IsDocument)
                {
                    if (!known.Contains(child.DocKey!) && target.Children.All(c => c.DocKey != child.DocKey))
                        target.Children.Add(Copy(child));
                    continue;
                }
                bool isSignal = child.Code != null && child.Children.Count == 0;
                if (isSignal ? components.ContainsKey(child.Code!) : !child.Descendants().Any(n => n.IsDocument && !known.Contains(n.DocKey!)
                    || n.Code != null && n.Children.Count == 0 && !components.ContainsKey(n.Code)))
                    continue;
                var folder = child.Code != null ? components.GetValueOrDefault(child.Code)
                    : target.Children.FirstOrDefault(c => !c.IsDocument && SameName(c, child)) ?? Elect(child);
                if (folder == null)
                {
                    folder = Copy(child);
                    target.Children.Add(folder);
                    parents[folder] = target;
                    if (child.Code != null)
                        components[child.Code] = folder;
                }
                Place(child, folder);
            }
        }

        /// <summary>The folder of WDS that has most of the same documents; null when there is no clear one.</summary>
        WdsNode? Elect(WdsNode folder)
        {
            if (elected.TryGetValue(folder, out var known))
                return known;
            elected[folder] = null;
            var votes = new Dictionary<WdsNode, double>();
            double total = 0;
            foreach (var child in folder.Children)
            {
                if (child.IsDocument)
                {
                    if (foldersOf.TryGetValue(child.DocKey!, out var places))
                        Vote(places);
                }
                else if ((child.Code != null ? components.GetValueOrDefault(child.Code) : Elect(child)) is { } same && parents.TryGetValue(same, out var parent))
                {
                    Vote([parent]);
                }
            }
            if (votes.Count == 0)
                return null;
            var best = votes.MaxBy(v => v.Value);
            return elected[folder] = best.Value >= total * 0.4 ? best.Key : null;

            void Vote(List<WdsNode> places)
            {
                total++;
                foreach (var place in places.Distinct())
                    votes[place] = votes.GetValueOrDefault(place) + 1;
            }
        }
    }

    /// <summary>A copy with only what is not known yet.</summary>
    static WdsNode? Reduce(WdsNode folder, HashSet<string> known)
    {
        var copy = Copy(folder);
        foreach (var child in folder.Children)
        {
            if ((!child.IsDocument ? Reduce(child, known) : known.Contains(child.DocKey!) ? null : Copy(child)) is { } kept)
                copy.Children.Add(kept);
        }
        return copy.Children.Count == 0 ? null : copy;
    }

    static WdsNode Copy(WdsNode node) => new() { Name = node.Name, Code = node.Code, DocKey = node.DocKey, Kind = node.Kind, Edition = node.Edition, Fit = node.Fit };

    /// <summary>"Connector from X0" and "Connectors from X0...", "A_Control units, modules" and "A: Control Units, Modules"</summary>
    static bool SameName(WdsNode a, WdsNode b) => Simple(a.Name) is { Length: > 0 } name && name == Simple(b.Name);

    static string Simple(string name) =>
        new string(LeafName.Split(name).Name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant().Replace("connectors", "connector");
}

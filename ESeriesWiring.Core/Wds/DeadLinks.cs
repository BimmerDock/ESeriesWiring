namespace ESeriesWiring.Core.Wds;

/// <summary>An entry of the tree whose file is not in the WDS, with the folder it was in.</summary>
public sealed record DeadLink(string Folder, string DocKey);

/// <summary>Takes care of the entries of a tree that lead nowhere: in the WDS itself they only open an error page.</summary>
public static class DeadLinks
{
    /// <summary>
    /// Slips of the pen in the original. v15 links the seat module of the E60 to "FB-61002-K07", while the entries next to
    /// it have the right name of the same page.
    /// </summary>
    static readonly Dictionary<string, string> Misspelled = new(StringComparer.OrdinalIgnoreCase)
    {
        ["FB-61002-K07"] = "FB-610002-K07",
    };

    /// <summary>Corrects what is only misspelled and takes out the rest, with the folders that are empty without it.</summary>
    /// <param name="files">The documents that are there.</param>
    /// <returns>What was taken out.</returns>
    public static IReadOnlyList<DeadLink> Repair(WdsNode root, IReadOnlySet<string> files)
    {
        var names = root.Descendants().Where(n => n.IsDocument && files.Contains(n.DocKey!))
            .DistinctBy(n => n.DocKey, StringComparer.OrdinalIgnoreCase).ToDictionary(n => n.DocKey!, n => n.Name, StringComparer.OrdinalIgnoreCase);
        var removed = new List<DeadLink>();
        Visit(root);
        return removed.Distinct().ToList();

        void Visit(WdsNode folder)
        {
            for (int i = folder.Children.Count - 1; i >= 0; i--)
            {
                var child = folder.Children[i];
                if (!child.IsDocument)
                {
                    int before = removed.Count;
                    Visit(child);
                    if (child.Children.Count == 0 && removed.Count > before)
                        folder.Children.RemoveAt(i);
                }
                else if (!files.Contains(child.DocKey!))
                {
                    if (Misspelled.TryGetValue(child.DocKey!, out string? right) && files.Contains(right))
                    {
                        // Its name is often the file name too
                        string name = child.Name == child.DocKey ? names.GetValueOrDefault(right, child.Name) : child.Name;
                        folder.Children[i] = new WdsNode { Name = name, DocKey = right, Kind = child.Kind };
                    }
                    else
                    {
                        removed.Add(new DeadLink(folder.Name, child.DocKey!));
                        folder.Children.RemoveAt(i);
                    }
                }
            }
        }
    }
}

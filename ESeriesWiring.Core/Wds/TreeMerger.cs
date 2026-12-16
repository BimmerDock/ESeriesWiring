namespace ESeriesWiring.Core.Wds;

/// <summary>
/// Joins the trees of two editions: the newer one as it is, plus the documents that only the older one has, at the place
/// where they were.
/// </summary>
public static class TreeMerger
{
    public static WdsNode Merge(WdsNode newer, int newerEdition, WdsNode older, int olderEdition)
    {
        var result = Copy(newer, newerEdition);
        var known = result.Descendants().Where(n => n.IsDocument).Select(n => n.DocKey!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        AddMissing(older, result);
        return result;

        // Returns nothing for folders in which the newer edition already has everything
        void AddMissing(WdsNode source, WdsNode target)
        {
            foreach (var child in source.Children)
            {
                if (child.IsDocument)
                {
                    if (!known.Contains(child.DocKey!))
                        target.Children.Add(Copy(child, olderEdition));
                }
                else if (child.Descendants().Any(n => n.IsDocument && !known.Contains(n.DocKey!)))
                {
                    var folder = Match(child, target);
                    if (folder == null)
                    {
                        folder = new WdsNode { Name = child.Name, Code = child.Code, Edition = olderEdition };
                        target.Children.Add(folder);
                    }
                    AddMissing(child, folder);
                }
            }
        }
    }

    static WdsNode? Match(WdsNode folder, WdsNode parent)
    {
        var folders = parent.Children.Where(c => !c.IsDocument).ToList();
        return folders.FirstOrDefault(c => c.Name == folder.Name)
            ?? folders.FirstOrDefault(c => c.Code != null && c.Code == folder.Code)
            ?? folders.FirstOrDefault(c => c.Name.Equals(folder.Name, StringComparison.OrdinalIgnoreCase));
    }

    static WdsNode Copy(WdsNode node, int edition)
    {
        var copy = new WdsNode { Name = node.Name, Code = node.Code, DocKey = node.DocKey, Kind = node.Kind, Edition = edition };
        copy.Children.AddRange(node.Children.Select(c => Copy(c, edition)));
        return copy;
    }
}

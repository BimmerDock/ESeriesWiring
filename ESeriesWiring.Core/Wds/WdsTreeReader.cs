using System.IO.Compression;
using System.Xml;

namespace ESeriesWiring.Core.Wds;

/// <summary>Reads the navigation tree of a model: tree\files.zip with a single XML file in it.</summary>
public static class WdsTreeReader
{
    public static WdsNode ReadZip(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException($"No tree in {path}");
        using var stream = entry.Open();
        return Read(stream);
    }

    public static WdsNode Read(Stream stream)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreWhitespace = true };
        using var xml = XmlReader.Create(stream, settings);
        WdsNode? root = null;
        var open = new Stack<WdsNode>();
        while (xml.Read())
        {
            bool isFolder = xml.Name is "root" or "folder";
            if (xml.NodeType == XmlNodeType.EndElement && isFolder)
            {
                open.Pop();
            }
            else if (xml.NodeType == XmlNodeType.Element && isFolder)
            {
                string name = Clean(xml.GetAttribute("name"));
                var node = new WdsNode { Name = name, Code = xml.Name == "root" ? null : CodeOf(name, xml.GetAttribute("id")) };
                if (open.TryPeek(out var parent))
                    parent.Children.Add(node);
                root ??= node;
                if (!xml.IsEmptyElement)
                    open.Push(node);
            }
            else if (xml.NodeType == XmlNodeType.Element && xml.Name == "leaf"
                && open.TryPeek(out var folder) && DocKeyOf(xml.GetAttribute("link")) is { } key)
            {
                folder.Children.Add(new WdsNode
                {
                    Name = Clean(xml.GetAttribute("name")),
                    DocKey = key,
                    Kind = DocKinds.FromIcon(xml.GetAttribute("image")),
                });
            }
        }
        return root ?? throw new InvalidDataException("The tree has no root");
    }

    /// <summary>
    /// "../svg/sp/SP0000014320.htm" (v12), "../svg/sp/wrapper.htm?file=SP0000050074.htm" (v15) or "../zinfo/X.htm":
    /// the file name without extension.
    /// </summary>
    public static string? DocKeyOf(string? link)
    {
        if (string.IsNullOrEmpty(link))
            return null;
        int start = link.LastIndexOfAny(['/', '=']) + 1;
        int end = link.LastIndexOf('.');
        return end > start ? link[start..end] : null;
    }

    /// <summary>
    /// The F01 tree gives every connector of a module the id of the module ("A51" for "A51*1B Adapter…"), while the
    /// diagrams refer to the full code: then the code at the start of the name is the right one.
    /// </summary>
    internal static string? CodeOf(string name, string? id)
    {
        if (string.IsNullOrEmpty(id))
            return null;
        int space = name.IndexOf(' ');
        string first = space < 0 ? name : name[..space];
        return first.StartsWith(id + "*", StringComparison.Ordinal) ? first : id;
    }

    static string Clean(string? text) => string.Join(' ', (text ?? "").Replace("\"\"", "\"").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}

using System.Net;
using System.Text.RegularExpressions;

namespace ESeriesWiring.Core.Documents;

/// <summary>An element or (with <see cref="Tag"/> null) a piece of text.</summary>
sealed partial class HtmlNode
{
    public string? Tag { get; private init; }

    public string Text { get; private init; } = "";

    public Dictionary<string, string> Attributes { get; private init; } = [];

    public List<HtmlNode> Children { get; } = [];

    public string? Attribute(string name) => Attributes.GetValueOrDefault(name);

    static readonly HashSet<string> Empty = ["br", "img", "col", "meta", "link", "hr", "input"];

    /// <summary>
    /// A small reader for the pages of WDS. They are XHTML, but a few end in the middle, so an XML reader would refuse
    /// them: here the open elements are simply closed and <paramref name="truncated"/> is set.
    /// </summary>
    public static HtmlNode Parse(string html, out bool truncated)
    {
        var root = new HtmlNode { Tag = "" };
        var open = new Stack<HtmlNode>([root]);
        int position = 0;
        truncated = false;
        while (position < html.Length)
        {
            int start = html.IndexOf('<', position);
            if (start < 0)
                start = html.Length;
            if (start > position)
                open.Peek().Children.Add(new HtmlNode { Text = WebUtility.HtmlDecode(html[position..start]) });
            if (start == html.Length)
                break;
            if (string.CompareOrdinal(html, start, "<!--", 0, 4) == 0)
            {
                int end = html.IndexOf("-->", start, StringComparison.Ordinal);
                position = end < 0 ? html.Length : end + 3;
                continue;
            }
            int close = html.IndexOf('>', start);
            if (close < 0)
            {
                truncated = true;
                break;
            }
            position = close + 1;
            string tag = html[(start + 1)..close];
            if (tag.StartsWith('!') || tag.StartsWith('?'))
                continue;
            if (tag.StartsWith('/'))
            {
                Close(open, tag[1..].Trim().ToLowerInvariant());
                continue;
            }
            var node = new HtmlNode { Tag = TagName().Match(tag).Value.ToLowerInvariant(), Attributes = ReadAttributes(tag) };
            open.Peek().Children.Add(node);
            if (!tag.EndsWith('/') && !Empty.Contains(node.Tag))
                open.Push(node);
        }
        // Only a missing </html> costs nothing: a dozen pages of the E39 end like that
        truncated |= open.Any(n => n.Tag is "body" or "div" or "table");
        return root;
    }

    /// <summary>An end tag without a start is ignored; one further up closes everything in between.</summary>
    static void Close(Stack<HtmlNode> open, string name)
    {
        if (name.Length == 0 || open.All(n => n.Tag != name))
            return;
        while (open.Pop().Tag != name)
        {
        }
    }

    static Dictionary<string, string> ReadAttributes(string tag)
    {
        var result = new Dictionary<string, string>();
        foreach (Match m in AttributePattern().Matches(tag))
            result.TryAdd(m.Groups[1].Value.ToLowerInvariant(), WebUtility.HtmlDecode(m.Groups[2].Value));
        return result;
    }

    public HtmlNode? Find(string tag) =>
        Tag == tag ? this : Children.Select(c => c.Find(tag)).FirstOrDefault(n => n != null);

    [GeneratedRegex(@"^[\w:-]+")]
    private static partial Regex TagName();

    [GeneratedRegex(@"([\w:-]+)\s*=\s*""([^""]*)""")]
    private static partial Regex AttributePattern();
}

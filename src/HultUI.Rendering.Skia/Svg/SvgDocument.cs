using System.IO.Compression;
using System.Xml;

namespace HultUI.Rendering.Skia.Svg;

/// <summary>An element of an SVG file, or a piece of text between two.</summary>
internal sealed class SvgNode(string name, SvgNode? parent)
{
    private static readonly Dictionary<string, string> None = [];

    /// <summary>The element's name without a prefix; <see cref="TextName"/> for text.</summary>
    public readonly string Name = name;
    public readonly SvgNode? Parent = parent;
    public readonly List<SvgNode> Children = [];
    public Dictionary<string, string> Attributes = None;
    /// <summary>What a style sheet and the style attribute say: they win over the attribute of the same name.</summary>
    public Dictionary<string, string>? Css;
    public string Text = "";

    public const string TextName = "#text";
    public bool IsText => ReferenceEquals(Name, TextName);

    /// <summary>An attribute as written, such as <c>id</c> or <c>href</c>.</summary>
    public string? Attribute(string name) => Attributes.GetValueOrDefault(name);

    /// <summary>A property that may be an attribute or come from a style sheet, such as <c>fill</c> or <c>width</c>.</summary>
    public string? this[string name] => Css?.GetValueOrDefault(name) ?? Attributes.GetValueOrDefault(name);

    /// <summary>What the element refers to, without the <c>#</c>; null for none, or for something in another file.</summary>
    public string? Reference => Attribute("href") is { } href && href.AsSpan().Trim() is ['#', .. var id] ? id.ToString() : null;

    public bool IsUnder(SvgNode other)
    {
        for (var n = this; n is not null; n = n.Parent)
            if (n == other) return true;
        return false;
    }
}

/// <summary>
/// An SVG file read into memory: its elements with what its style sheets say of each, and where each
/// <c>id</c> is. Nothing outside the file is read: no linked picture, style sheet or font, and no external
/// entity, so showing a file from a stranger tells nobody that it was shown.
/// </summary>
internal sealed class SvgDocument
{
    /// <summary>Elements inside elements, at most: they are drawn by recursion.</summary>
    private const int MaxDepth = 400;
    private const int MaxUnpackedBytes = 256 * 1024 * 1024;

    private const string SvgNamespace = "http://www.w3.org/2000/svg";
    private const string XLinkNamespace = "http://www.w3.org/1999/xlink";

    public SvgNode Root { get; }
    /// <summary>Whether something in it blends with what is under it.</summary>
    public bool Blends { get; private set; }
    /// <summary>Whether it has text, which needs fonts.</summary>
    public bool HasText { get; private set; }
    /// <summary>Whether it may have a pattern.</summary>
    public bool HasPattern { get; private set; }
    private readonly Dictionary<string, SvgNode> _ids = new(StringComparer.Ordinal);

    private SvgDocument(SvgNode root, SvgStyleSheet sheet)
    {
        Root = root;
        Index(root, sheet);
    }

    public SvgNode? ById(string? id) => id is null ? null : _ids.GetValueOrDefault(id);

    /// <summary>Whether <paramref name="file"/> looks like SVG, packed or not: an XML file whose first element is
    /// <c>svg</c>.</summary>
    public static bool Looks(ReadOnlySpan<byte> file)
    {
        if (file is [0x1F, 0x8B, ..])
        {
            // A packed picture of another kind is none that Skia reads either.
            return true;
        }
        bool wide = file is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..];
        if (!wide)
        {
            if (file is [0xEF, 0xBB, 0xBF, ..]) file = file[3..];
            while (file is [(byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n', ..]) file = file[1..];
            if (file is not [(byte)'<', ..]) return false;
            return file.IndexOf("<svg"u8) >= 0 || file.IndexOf(":svg"u8) >= 0;
        }
        return file[2] == '<' || file[3] == '<';
    }

    /// <exception cref="InvalidOperationException">It is not SVG, or not well-formed.</exception>
    public static SvgDocument Read(ReadOnlySpan<byte> file)
    {
        try
        {
            if (file is [0x1F, 0x8B, ..]) file = Unpack(file);
            // Space before the declaration is a mistake browsers and editors let pass.
            while (file is [(byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n', ..]) file = file[1..];
            return Read(new MemoryStream(file.ToArray()), null);
        }
        catch (InvalidDataException e)
        {
            throw Broken(e);
        }
    }

    /// <summary>As <see cref="Read(ReadOnlySpan{byte})"/>, from text.</summary>
    public static SvgDocument Read(string text) => Read(null, new StringReader(text.TrimStart()));

    private static InvalidOperationException Broken(Exception why) => new("The SVG file cannot be read: " + why.Message, why);

    private static SvgDocument Read(Stream? stream, TextReader? text)
    {
        try
        {
            // Illustrator's files name their namespaces by entities, so the file's own are read. None is fetched.
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Parse,
                XmlResolver = null,
                MaxCharactersFromEntities = 10_000_000,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
            };
            // A prefix used and never declared is an error, but this one is so common that it is let pass.
            var names = new XmlNamespaceManager(new NameTable());
            names.AddNamespace("xlink", XLinkNamespace);
            var context = new XmlParserContext(names.NameTable, names, null, XmlSpace.None);
            using var reader = stream is not null ? XmlReader.Create(stream, settings, context) : XmlReader.Create(text!, settings, context);

            var css = new List<string>();
            var root = ReadTree(reader, css)
                ?? throw new InvalidOperationException("The file holds no SVG picture: its first element is not svg.");
            return new SvgDocument(root, SvgStyleSheet.Parse(css));
        }
        catch (Exception e) when (e is XmlException or InvalidDataException or ArgumentException)
        {
            throw Broken(e);
        }
    }

    private static byte[] Unpack(ReadOnlySpan<byte> packed)
    {
        using var from = new GZipStream(new MemoryStream(packed.ToArray()), CompressionMode.Decompress);
        using var to = new MemoryStream();
        var buffer = new byte[81920];
        for (int n; (n = from.Read(buffer)) > 0;)
        {
            if (to.Length + n > MaxUnpackedBytes) throw new InvalidDataException("it unpacks to more than 256 MB");
            to.Write(buffer, 0, n);
        }
        return to.ToArray();
    }

    private static SvgNode? ReadTree(XmlReader reader, List<string> css)
    {
        SvgNode? root = null, at = null;
        while (reader.Read())
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                    bool known = reader.NamespaceURI is SvgNamespace or "";
                    if (root is null && (!known || reader.LocalName != "svg")) return null;
                    bool empty = reader.IsEmptyElement;
                    if (!known)
                    {
                        // An editor's own notes, or HTML in a foreignObject.
                        if (!empty) SkipElement(reader);
                        break;
                    }
                    if (reader.Depth > MaxDepth) throw new InvalidDataException($"its elements are nested more than {MaxDepth} deep");
                    var node = new SvgNode(reader.LocalName, at);
                    at?.Children.Add(node);
                    root ??= node;
                    ReadAttributes(reader, node);
                    if (!empty) at = node;
                    break;
                case XmlNodeType.EndElement:
                    if (at?.Name == "style") css.Add(string.Concat(at.Children.Select(static c => c.Text)));
                    at = at?.Parent;
                    break;
                case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace:
                    at?.Children.Add(new SvgNode(SvgNode.TextName, at) { Text = reader.Value });
                    break;
            }
        }
        return root;
    }

    private static void SkipElement(XmlReader reader)
    {
        int depth = reader.Depth;
        while (reader.Read() && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth)) { }
    }

    private static void ReadAttributes(XmlReader reader, SvgNode node)
    {
        if (!reader.MoveToFirstAttribute()) return;
        var attributes = new Dictionary<string, string>(reader.AttributeCount, StringComparer.Ordinal);
        do
        {
            switch (reader.NamespaceURI)
            {
                case "":
                    attributes[reader.LocalName] = reader.Value;
                    break;
                case XLinkNamespace when reader.LocalName == "href":
                    attributes.TryAdd("href", reader.Value);   // the plain one wins
                    break;
                case "http://www.w3.org/XML/1998/namespace":
                    attributes["xml:" + reader.LocalName] = reader.Value;
                    break;
            }
        }
        while (reader.MoveToNextAttribute());
        reader.MoveToElement();
        // The plain href wins whichever came first.
        if (reader.GetAttribute("href") is { } href) attributes["href"] = href;
        node.Attributes = attributes;
    }

    private void Index(SvgNode node, SvgStyleSheet sheet)
    {
        if (node.IsText) return;
        if (node.Attribute("id") is { } id) _ids.TryAdd(id, node);
        node.Css = sheet.For(node);
        Blends |= node["mix-blend-mode"] is not null;
        // A picture inside it may have them too.
        HasText |= node.Name is "text" or "image";
        HasPattern |= node.Name is "pattern" or "image";
        foreach (var child in node.Children) Index(child, sheet);
    }
}

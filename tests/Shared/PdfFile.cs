using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace HultUI.Tests.Shared;

/// <summary>
/// A PDF file as Skia writes it, read back far enough to test: its page, its drawing commands, its
/// pictures, its embedded fonts, and its text as a reader copies it. Not a reader of other PDFs.
/// </summary>
internal sealed class PdfFile
{
    private readonly Dictionary<int, (string Dictionary, byte[] Stream)> _objects = [];
    private readonly Dictionary<int, Dictionary<int, string>> _characters = [];

    public PdfFile(byte[] bytes)
    {
        // Latin-1 keeps every byte one character, so an index into the text is one into the bytes.
        string file = Encoding.Latin1.GetString(bytes);
        var start = new Regex(@"(\d+) 0 obj\s");
        for (var m = start.Match(file); m.Success;)
        {
            int from = m.Index + m.Length, end = file.IndexOf("endobj", from, StringComparison.Ordinal);
            string dictionary = file[from..end];
            byte[] data = [];
            int stream = dictionary.IndexOf("stream\n", StringComparison.Ordinal);
            if (stream >= 0)
            {
                dictionary = dictionary[..stream];
                int length = int.Parse(Regex.Match(dictionary, @"/Length (\d+)").Groups[1].Value, CultureInfo.InvariantCulture);
                from += stream + "stream\n".Length;
                data = bytes[from..(from + length)];
                if (dictionary.Contains("/FlateDecode")) data = Inflate(data);
                end = from + length;
            }
            _objects[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)] = (dictionary, data);
            m = start.Match(file, end);
        }
        Info = file;
    }

    private static byte[] Inflate(byte[] data)
    {
        using var zlib = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress);
        var all = new MemoryStream();
        zlib.CopyTo(all);
        return all.ToArray();
    }

    /// <summary>The file as text: what of it is not compressed.</summary>
    public string Info { get; }

    private IEnumerable<string> Pages => _objects.Values.Select(o => o.Dictionary).Where(d => Regex.IsMatch(d, @"/Type /Page\b(?!s)"));

    // In the order they are read in: the order of the tree of pages, which Skia makes of nodes of eight.
    private IEnumerable<string> PagesInOrder()
    {
        string root = _objects.Values.Select(o => o.Dictionary).Single(d => d.Contains("/Type /Pages") && !d.Contains("/Parent"));
        return Under(root);

        IEnumerable<string> Under(string node) => Regex.Match(node, @"/Kids \[([^\]]*)\]").Groups[1].Value is { Length: > 0 } kids
            ? Regex.Matches(kids, @"(\d+) 0 R").SelectMany(m => Under(_objects[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)].Dictionary))
            : [node];
    }

    /// <summary>What is written on each page, as <see cref="Text"/> is on the only one.</summary>
    public List<string> PageTexts => [.. PagesInOrder().Select(page => TextOf(CommandsOf(page)))];

    /// <summary>Each page's own drawing commands.</summary>
    public List<string> PageCommands => [.. PagesInOrder().Select(CommandsOf)];

    private string CommandsOf(string page) =>
        Stream(int.Parse(Regex.Match(page, @"/Contents (\d+) 0 R").Groups[1].Value, CultureInfo.InvariantCulture));

    public int PageCount => Pages.Count();

    /// <summary>The size of the page, or of all the pages where there are more, in points.</summary>
    public (float Width, float Height) PageSize
    {
        get
        {
            var box = Regex.Match(Pages.DistinctBy(p => Regex.Match(p, "/MediaBox .*").Value).Single(), @"/MediaBox \[0 0 ([\d.]+) ([\d.]+)\]");
            return (float.Parse(box.Groups[1].Value, CultureInfo.InvariantCulture),
                float.Parse(box.Groups[2].Value, CultureInfo.InvariantCulture));
        }
    }

    /// <summary>The page's own drawing commands.</summary>
    public string Commands => CommandsOf(Pages.Single());

    /// <summary>The font files in it, as they are when unpacked.</summary>
    public List<byte[]> FontFiles =>
        [.. _objects.Values.Select(o => Regex.Match(o.Dictionary, @"/FontFile2 (\d+) 0 R")).Where(m => m.Success)
            .Select(m => _objects[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)].Stream)];

    /// <summary>The pictures that are not compressed as JPEG, as rows of RGB or grey.</summary>
    public List<byte[]> Pictures =>
        [.. _objects.Values.Where(o => o.Dictionary.Contains("/Subtype /Image") && !o.Dictionary.Contains("/DCTDecode")).Select(o => o.Stream)];

    /// <summary>Everything written on the page, in the order it was drawn, as a reader copies it.</summary>
    public string Text => TextOf(Commands);

    private string Stream(int id) => Encoding.Latin1.GetString(_objects[id].Stream);

    private string TextOf(string commands)
    {
        var text = new StringBuilder();
        // The marked stretches that are open: where each starts, what it is to be copied as, and whether
        // it was drawn back to front.
        var open = new Stack<(int Start, string? Actual, bool Reversed)>();
        int font = 0;
        foreach (Match m in Regex.Matches(commands,
            @"/F(\d+) [\d.]+ Tf|<([0-9A-F]+)> Tj|/ActualText <FEFF([0-9A-F]*)>|/ReversedChars BMC|\bEMC\b|/X(\d+) Do|/ActualText \(((?:\\.|[^\\)])*)\)"))
        {
            if (m.Groups[1].Success) font = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            else if (m.Groups[2].Success) text.Append(Decode(font, m.Groups[2].Value));
            else if (m.Groups[3].Success) open.Push((text.Length, FromHex(m.Groups[3].Value), false));
            else if (m.Groups[4].Success)
            {
                int id = int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
                if (_objects[id].Dictionary.Contains("/Subtype /Form")) text.Append(TextOf(Stream(id)));
            }
            else if (m.Groups[5].Success) open.Push((text.Length, Regex.Replace(m.Groups[5].Value, @"\\(.)", "$1"), false));
            else if (m.Value == "EMC")
            {
                var (start, actual, reversed) = open.Pop();
                string drawn = actual ?? text.ToString(start, text.Length - start);
                text.Length = start;
                text.Append(reversed ? new string([.. drawn.Reverse()]) : drawn);
            }
            else open.Push((text.Length, null, true));
        }
        return text.ToString();
    }

    private string Decode(int font, string codes)
    {
        string dictionary = _objects[font].Dictionary;
        int digits = dictionary.Contains("/Type0") ? 4 : 2;
        if (!_characters.TryGetValue(font, out var characters))
            _characters[font] = characters = CharactersOf(Stream(int.Parse(
                Regex.Match(dictionary, @"/ToUnicode (\d+) 0 R").Groups[1].Value, CultureInfo.InvariantCulture)));
        var text = new StringBuilder();
        for (int i = 0; i < codes.Length; i += digits)
            text.Append(characters.GetValueOrDefault(int.Parse(codes.AsSpan(i, digits), NumberStyles.HexNumber), "\uFFFD"));
        return text.ToString();
    }

    private static Dictionary<int, string> CharactersOf(string map)
    {
        var characters = new Dictionary<int, string>();
        foreach (Match block in Regex.Matches(map, @"beginbfchar(.*?)endbfchar", RegexOptions.Singleline))
            foreach (Match m in Regex.Matches(block.Value, "<([0-9A-F]+)> <([0-9A-F]+)>"))
                characters[Hex(m.Groups[1].Value)] = FromHex(m.Groups[2].Value);
        foreach (Match block in Regex.Matches(map, @"beginbfrange(.*?)endbfrange", RegexOptions.Singleline))
            foreach (Match m in Regex.Matches(block.Value, "<([0-9A-F]+)> <([0-9A-F]+)> <([0-9A-F]+)>"))
                for (int code = Hex(m.Groups[1].Value), n = 0; code + n <= Hex(m.Groups[2].Value); n++)
                    characters[code + n] = ((char)(Hex(m.Groups[3].Value) + n)).ToString();
        return characters;

        static int Hex(string s) => int.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }

    private static string FromHex(string utf16) => Encoding.BigEndianUnicode.GetString(Convert.FromHexString(utf16));
}

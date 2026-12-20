using System.Text;
using System.Text.Json;

namespace Tempo.Core.Reading;

/// <summary>Bytes of JSON as files hold them: a byte-order mark, and number words JSON does not have.</summary>
internal static class JsonText
{
    private static ReadOnlySpan<byte> Bom => [0xEF, 0xBB, 0xBF];

    /// <summary><paramref name="json"/> without a UTF-8 byte-order mark: the serializer refuses one.</summary>
    public static ReadOnlySpan<byte> WithoutBom(ReadOnlySpan<byte> json) => json.StartsWith(Bom) ? json[3..] : json;

    /// <summary>
    /// <c>NaN</c>, <c>Infinity</c> and <c>-Infinity</c> written as bare words, as a JSON writer that
    /// does not know they are not JSON writes them, put in quotes so a reader allowing named
    /// floating-point literals takes them. Strings are left alone. Null when there were none.
    /// </summary>
    public static byte[]? QuoteBareNumberWords(ReadOnlySpan<byte> json)
    {
        StringBuilder? sb = null;
        string text = Encoding.UTF8.GetString(json);
        bool inString = false;
        int copied = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (inString)
            {
                if (c == '\\') i++;
                else if (c == '"') inString = false;
                continue;
            }
            if (c == '"') { inString = true; continue; }
            int length = WordAt(text, i);
            if (length == 0) continue;
            sb ??= new StringBuilder(text.Length + 16);
            sb.Append(text, copied, i - copied).Append('"').Append(text, i, length).Append('"');
            i += length - 1;
            copied = i + 1;
        }
        if (sb is null) return null;
        sb.Append(text, copied, text.Length - copied);
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    private static int WordAt(string text, int i)
    {
        foreach (var word in (ReadOnlySpan<string>)["-Infinity", "Infinity", "NaN"])
        {
            if (string.CompareOrdinal(text, i, word, 0, word.Length) != 0) continue;
            int end = i + word.Length;
            if (end < text.Length && char.IsLetterOrDigit(text[end])) continue;
            return word.Length;
        }
        return 0;
    }

    /// <summary>The names of <paramref name="json"/>'s top-level properties, without reading their
    /// values into anything: what a file is, before it is parsed for real. It stops as soon as
    /// <paramref name="enough"/> says the names so far decide it, so the big array at the end of a
    /// capture is not read twice. Where the JSON breaks, <paramref name="error"/> says how, and the
    /// names are those before it.</summary>
    public static HashSet<string> TopLevelNames(ReadOnlySpan<byte> json, Func<HashSet<string>, bool>? enough, out string? error)
    {
        error = null;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var reader = new Utf8JsonReader(WithoutBom(json), new JsonReaderOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });
        try
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return names;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                names.Add(reader.GetString()!);
                if (enough?.Invoke(names) == true) break;
                if (!reader.Read()) break;
                reader.Skip();
            }
        }
        catch (JsonException e)
        {
            // A broken file says what it is up to where it breaks.
            error = e.Message;
        }
        return names;
    }

    /// <summary>A double that means something: NaN and the infinities are "not measured".</summary>
    public static double? Finite(double? value) => value is { } v && double.IsFinite(v) ? v : null;
}

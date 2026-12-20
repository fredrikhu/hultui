using System.Globalization;
using System.Text;

namespace Tempo.Core.Reading;

/// <summary>
/// Reads a HultUI app's <c>HULTUI_FRAME_TIMES</c> CSV (docs/ENVIRONMENT.md; written by
/// <c>src/HultUI/FrameTimes.cs</c>): the header
/// <c>kind,ms,window,step,event,total,style,layout,render,flush,present,overlay,other,bytes</c>,
/// numbers in the invariant culture, a step quoted when it holds a comma, a quote or a line
/// break. Columns are found by name, so a column added later reads as the rest do.
/// </summary>
public static class FrameTimesReader
{
    internal const string Header = "kind,ms,window,step,event,total";

    /// <summary>Whether a file begins as a frame-times file does.</summary>
    internal static bool Looks(ReadOnlySpan<byte> start)
    {
        start = JsonText.WithoutBom(start);
        return start.StartsWith("kind,ms,window,"u8);
    }

    public static FrameTimeLog ReadFile(string path) => Read(File.ReadAllBytes(path), path, File.GetLastWriteTime(path));

    public static FrameTimeLog Read(ReadOnlySpan<byte> bytes, string source, DateTimeOffset? time = null)
    {
        string name = Path.GetFileName(source);
        string text = Encoding.UTF8.GetString(JsonText.WithoutBom(bytes));
        var records = Records(text);
        if (records.Count == 0 || !string.Join(',', records[0]).StartsWith(Header, StringComparison.Ordinal))
            throw new RunReadException($"{name} is not a frame-times file: its first line is not \"{Header},…\".");
        var columns = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < records[0].Count; i++) columns.TryAdd(records[0][i], i);
        int Col(string c) => columns.GetValueOrDefault(c, -1);
        int kind = Col("kind"), ms = Col("ms"), window = Col("window"), step = Col("step"), evt = Col("event"), total = Col("total");
        int style = Col("style"), layout = Col("layout"), render = Col("render"), flush = Col("flush"),
            present = Col("present"), overlay = Col("overlay"), other = Col("other"), bytesCol = Col("bytes");

        var rows = new List<FrameRow>(records.Count - 1);
        for (int r = 1; r < records.Count; r++)
        {
            var f = records[r];
            if (f.Count == 1 && f[0].Length == 0) continue;   // a blank line
            string Field(int c) => c >= 0 && c < f.Count ? f[c] : "";
            double Number(int c) => double.TryParse(Field(c), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;
            var rowKind = Field(kind) switch
            {
                "F" => FrameRowKind.Frame,
                "I" => FrameRowKind.Input,
                "S" => FrameRowKind.Step,
                var k => throw new RunReadException($"{name} line {(r + 1).ToString(CultureInfo.InvariantCulture)} has kind \"{k}\"; frame-times rows are F, I or S."),
            };
            if (!double.TryParse(Field(ms), NumberStyles.Float, CultureInfo.InvariantCulture, out double at))
                throw new RunReadException($"{name} line {(r + 1).ToString(CultureInfo.InvariantCulture)} has no time (\"{Field(ms)}\").");
            FramePasses? passes = rowKind == FrameRowKind.Frame
                ? new FramePasses(Number(style), Number(layout), Number(render), Number(flush), Number(present), Number(overlay), Number(other))
                : null;
            rows.Add(new FrameRow(rowKind, at, int.TryParse(Field(window), NumberStyles.Integer, CultureInfo.InvariantCulture, out int w) ? w : 1,
                Field(step), Field(evt), Number(total), passes,
                long.TryParse(Field(bytesCol), NumberStyles.Integer, CultureInfo.InvariantCulture, out long b) ? b : 0));
        }
        return new FrameTimeLog { Source = source, Time = time, Rows = rows };
    }

    /// <summary>The file's records, each a list of fields: RFC 4180, as the writer quotes.</summary>
    internal static List<List<string>> Records(string text)
    {
        var records = new List<List<string>>();
        var fields = new List<string>();
        var field = new StringBuilder();
        bool quoted = false, any = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quoted)
            {
                if (c != '"') field.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else quoted = false;
                continue;
            }
            switch (c)
            {
                case '"' when field.Length == 0:
                    quoted = true;
                    any = true;
                    break;
                case ',':
                    fields.Add(field.ToString());
                    field.Clear();
                    any = true;
                    break;
                case '\r':
                    break;
                case '\n':
                    fields.Add(field.ToString());
                    field.Clear();
                    records.Add(fields);
                    fields = [];
                    any = false;
                    break;
                default:
                    field.Append(c);
                    any = true;
                    break;
            }
        }
        if (any || field.Length > 0)
        {
            fields.Add(field.ToString());
            records.Add(fields);
        }
        return records;
    }
}

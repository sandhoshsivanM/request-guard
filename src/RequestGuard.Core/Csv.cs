using System.Text;

namespace RequestGuard.Core;

/// <summary>
/// A small RFC 4180 CSV reader and writer. It exists because the source file has quoted fields
/// that contain commas, quotes and line breaks, which a plain Split(',') would break.
/// </summary>
public static class Csv
{
    /// <summary>Reads records one at a time, so a 160 MB file never has to fit in memory.</summary>
    public static IEnumerable<string[]> Read(TextReader reader)
    {
        var fields = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var anything = false; // true once the current record has any character or separator
        int next;
        while ((next = reader.Read()) >= 0)
        {
            var c = (char)next;
            if (inQuotes)
            {
                if (c != '"') { field.Append(c); continue; }
                if (reader.Peek() == '"') { reader.Read(); field.Append('"'); } // "" is an escaped quote
                else inQuotes = false;
                continue;
            }

            switch (c)
            {
                case '"':
                    inQuotes = true; anything = true;
                    break;
                case ',':
                    fields.Add(field.ToString()); field.Clear(); anything = true;
                    break;
                case '\r':
                    break; // the \n that follows ends the record
                case '\n':
                    if (anything || field.Length > 0)
                    {
                        fields.Add(field.ToString()); field.Clear();
                        yield return fields.ToArray();
                        fields.Clear();
                    }
                    anything = false;
                    break;
                default:
                    field.Append(c);
                    break;
            }
        }

        if (anything || field.Length > 0)
        {
            fields.Add(field.ToString());
            yield return fields.ToArray();
        }
    }

    public static string Escape(string value) =>
        value.AsSpan().IndexOfAny(",\"\r\n") < 0 ? value : "\"" + value.Replace("\"", "\"\"") + "\"";

    public static void WriteRecord(TextWriter writer, params string[] fields)
    {
        for (var i = 0; i < fields.Length; i++)
        {
            if (i > 0) writer.Write(',');
            writer.Write(Escape(fields[i]));
        }
        writer.Write('\n');
    }
}

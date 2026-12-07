using System.Text;

namespace RequestGuard.Core;

/// <summary>Turns the attacker-controlled parts of a request into the text the model and the rules read.</summary>
public static class RequestText
{
    /// <summary>Longer inputs are cut here, so one huge request cannot make scoring slow.</summary>
    public const int MaxLength = 4000;

    /// <summary>
    /// Percent-decodes once ("%27" becomes "'", "+" becomes a space). Bytes are read as Latin-1,
    /// which is what the shop in the dataset used. Malformed escapes are kept as written.
    /// Decoding once is deliberate: a value that is still encoded afterwards ("%253C") is itself a signal.
    /// </summary>
    public static string Decode(string value)
    {
        if (value.AsSpan().IndexOfAny('%', '+') < 0) return value;
        var result = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c == '+') result.Append(' ');
            else if (c == '%' && i + 2 < value.Length && IsHex(value[i + 1]) && IsHex(value[i + 2]))
            {
                result.Append((char)Convert.ToInt32(value.Substring(i + 1, 2), 16));
                i += 2;
            }
            else result.Append(c);
        }
        return result.ToString();
    }

    private static bool IsHex(char c) => c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F';

    /// <summary>Splits "a=1&amp;b=2" into name and value pairs, still encoded. A part without "=" is a name with an empty value.</summary>
    public static IReadOnlyList<(string Name, string Value)> Parameters(string encoded)
    {
        if (encoded.Length == 0) return [];
        var result = new List<(string, string)>();
        foreach (var part in encoded.Split('&'))
        {
            var eq = part.IndexOf('=');
            result.Add(eq < 0 ? (part, "") : (part[..eq], part[(eq + 1)..]));
        }
        return result;
    }

    /// <summary>
    /// The model's input. The HTTP method is left out on purpose: in the training data every PUT is
    /// an attack, which is a fact about how the data was recorded, not about PUT.
    /// </summary>
    public static string ForModel(string path, string query, string body)
    {
        var text = $"{path} ? {Decode(query)} # {Decode(body)}";
        return text.Length <= MaxLength ? text : text[..MaxLength];
    }

    public static string ForModel(RequestSample sample) => ForModel(sample.Path, sample.Query, sample.Body);
}

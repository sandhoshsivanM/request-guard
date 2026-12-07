using System.Text.RegularExpressions;

namespace RequestGuard.Core;

/// <summary>
/// A detector with no machine learning: the kind of signature list a developer writes by hand.
/// It is the honest baseline. The model is only worth shipping if it beats this.
/// </summary>
public static partial class RuleBaseline
{
    public static bool IsAttack(string path, string query, string body) =>
        Signatures().IsMatch(RequestText.ForModel(path, query, body));

    public static bool IsAttack(RequestSample sample) => IsAttack(sample.Path, sample.Query, sample.Body);

    // SQL injection, cross-site scripting, path traversal and file probes, command and header injection.
    // NonBacktracking keeps matching linear in the input length, so a crafted request cannot stall it.
    [GeneratedRegex(
        """
        ('\s*(or|and)\s|--|;\s*(drop|delete|insert|update|select)\s|union\s+select|\bselect\b.+\bfrom\b|\bdrop\s+table\b|\bwaitfor\s+delay\b|\bsleep\s*\()
        |(<\s*script|<\s*iframe|<\s*img|javascript:|\bonerror\s*=|\bonload\s*=|alert\s*\(|document\.cookie)
        |(\.\./|\.\.\\|/etc/passwd|\bboot\.ini\b|win\.ini|\.(bak|old|inc|backup)\b|web-inf)
        |(;\s*(cat|ls|id|wget|curl)\b|\|\s*(cat|ls|id)\b|`|\$\(|\r|\n|set-cookie:)
        |(%[0-9a-f]{2})
        """,
        RegexOptions.IgnoreCase | RegexOptions.IgnorePatternWhitespace | RegexOptions.NonBacktracking)]
    private static partial Regex Signatures();
}

namespace RequestGuard.Core;

/// <summary>
/// One HTTP request sent to the shop application, with the label the dataset authors gave it.
/// Only the parts an attacker controls and that differ between requests are kept: the headers
/// in this dataset are identical on every row, and the session cookie is a random id.
/// </summary>
/// <param name="Method">GET, POST or PUT.</param>
/// <param name="Path">The path without host or query, for example /tienda1/publico/anadir.jsp.</param>
/// <param name="Query">Everything after the "?", still URL-encoded. Empty when there is none.</param>
/// <param name="Body">The form body of a POST or PUT, still URL-encoded. Empty for GET.</param>
/// <param name="IsAttack">True when the dataset labels the request as anomalous.</param>
public sealed record RequestSample(string Method, string Path, string Query, string Body, bool IsAttack);

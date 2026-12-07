using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using RequestGuard.Core;

// Downloads the public "web-attack-detection" file, checks that it is the exact file this project
// was built against, and writes data/requests.csv with only the rows from the CSIC 2010 shop
// application. lessons/01-know-your-data.md explains why the other 90% of the file is left out.

const string SourceUrl = "https://huggingface.co/datasets/YangYang-Research/web-attack-detection/resolve/main/dataset.csv";
const string SourceSha256 = "d31cc6191584a0a5bf1d5495c9c6926a5708443b456b0e2b1dced5cee09daf7d";
const long MaxSourceBytes = 250_000_000; // the real file is 162 MB; refuse anything much larger
const string Host = "http://localhost:8080";

var output = Dataset.FindDefaultPath();
var dataDirectory = Path.GetDirectoryName(output)!;
var source = Path.Combine(dataDirectory, "source", "dataset.csv");
Directory.CreateDirectory(Path.GetDirectoryName(source)!);

if (!File.Exists(source))
{
    Console.WriteLine($"Downloading {SourceUrl} (162 MB) ...");
    using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
    using var response = await http.GetAsync(SourceUrl, HttpCompletionOption.ResponseHeadersRead);
    response.EnsureSuccessStatusCode();
    var partial = source + ".part";
    await using (var file = File.Create(partial))
    await using (var body = await response.Content.ReadAsStreamAsync())
    {
        var buffer = new byte[1 << 16];
        long total = 0;
        int read;
        while ((read = await body.ReadAsync(buffer)) > 0)
        {
            total += read;
            if (total > MaxSourceBytes) throw new InvalidDataException("The download is larger than expected. Stopped.");
            await file.WriteAsync(buffer.AsMemory(0, read));
        }
    }
    File.Move(partial, source, overwrite: true);
}

await using (var check = File.OpenRead(source))
{
    var actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(check));
    if (actual != SourceSha256)
    {
        Console.Error.WriteLine($"The source file is not the one this project expects.\n  expected {SourceSha256}\n  actual   {actual}");
        Console.Error.WriteLine($"Delete '{source}' and run again. If it still differs, the published file has changed.");
        return 1;
    }
}

// A CSIC row is one string: "METHOD, <the same 11 header values>, [content type, Connection: close,
// Content-Length: N, BODY,] http://localhost:8080/PATH?QUERY HTTP/1.1".
var csicRow = new Regex(@"^(GET|POST|PUT), Mozilla/5\.0 \(compatible; Konqueror", RegexOptions.Compiled);
var bodyPart = new Regex(@"Content-Length: \d+, (.*)$", RegexOptions.Compiled | RegexOptions.Singleline);
const string Tail = " HTTP/1.1";

int kept = 0, attacks = 0, skipped = 0;
using (var reader = new StreamReader(source, Encoding.UTF8))
await using (var writer = new StreamWriter(output, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
{
    Csv.WriteRecord(writer, Dataset.Header);
    var first = true;
    foreach (var record in Csv.Read(reader))
    {
        if (first) { first = false; continue; } // Sentence,Label,Idx
        if (record.Length < 2) continue;
        var text = record[0];
        var match = csicRow.Match(text);
        if (!match.Success) continue;

        var urlStart = text.LastIndexOf(", " + Host, StringComparison.Ordinal);
        if (urlStart < 0 || !text.EndsWith(Tail, StringComparison.Ordinal) || record[1] is not ("0" or "1"))
        {
            skipped++;
            continue;
        }

        var url = text[(urlStart + 2 + Host.Length)..^Tail.Length];
        var question = url.IndexOf('?');
        var path = question < 0 ? url : url[..question];
        var query = question < 0 ? "" : url[(question + 1)..];
        var body = bodyPart.Match(text[..urlStart]) is { Success: true } b ? b.Groups[1].Value : "";

        Csv.WriteRecord(writer, match.Groups[1].Value, path, query, body, record[1]);
        kept++;
        if (record[1] == "1") attacks++;
    }
}

Console.WriteLine($"Wrote {output}");
Console.WriteLine($"  {kept:N0} requests: {kept - attacks:N0} normal, {attacks:N0} attack. Skipped {skipped:N0} malformed rows.");
return 0;

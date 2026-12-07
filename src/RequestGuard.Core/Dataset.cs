using System.Text;

namespace RequestGuard.Core;

/// <summary>Loads the prepared dataset (data/requests.csv, written by tools/PrepareData).</summary>
public static class Dataset
{
    public const string FileName = "requests.csv";
    public static readonly string[] Header = ["method", "path", "query", "body", "label"];

    public static IReadOnlyList<RequestSample> Load(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                $"'{path}' does not exist. Create it with: dotnet run --project tools/PrepareData", path);
        }

        using var reader = new StreamReader(path, Encoding.UTF8);
        var rows = new List<RequestSample>();
        var first = true;
        foreach (var record in Csv.Read(reader))
        {
            if (first)
            {
                first = false;
                if (!record.SequenceEqual(Header))
                    throw new InvalidDataException($"Unexpected header in '{path}': {string.Join(",", record)}");
                continue;
            }

            if (record.Length != Header.Length || record[4] is not ("0" or "1"))
                throw new InvalidDataException($"Bad row {rows.Count + 2} in '{path}'.");
            rows.Add(new RequestSample(record[0], record[1], record[2], record[3], record[4] == "1"));
        }
        return rows;
    }

    /// <summary>Finds data/requests.csv by walking up from a start folder (the test or app binaries).</summary>
    public static string FindDefaultPath(string? startDirectory = null)
    {
        for (var dir = new DirectoryInfo(startDirectory ?? AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RequestGuard.slnx")))
                return Path.Combine(dir.FullName, "data", FileName);
        }
        throw new DirectoryNotFoundException("Could not find the repository root (RequestGuard.slnx).");
    }
}

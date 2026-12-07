using RequestGuard.Core;

namespace RequestGuard.Tests;

/// <summary>These pass as soon as tools/PrepareData has been run. They are not your work to fix.</summary>
public class DatasetTests
{
    [Fact]
    public void The_prepared_file_has_the_expected_rows()
    {
        var rows = Dataset.Load(Dataset.FindDefaultPath());

        Assert.Equal(61_065, rows.Count);
        Assert.Equal(25_065, rows.Count(r => r.IsAttack));
        Assert.All(rows, r => Assert.Contains(r.Method, new[] { "GET", "POST", "PUT" }));
        // 231 attack rows have a malformed target such as ".bak" (a probe for backup files).
        // They are real rows from the source, so they stay; only normal traffic must be well formed.
        Assert.All(rows.Where(r => !r.IsAttack), r => Assert.StartsWith("/", r.Path));
        Assert.Equal(231, rows.Count(r => !r.Path.StartsWith('/')));
        Assert.All(rows.Where(r => r.Method == "GET"), r => Assert.Equal("", r.Body));
    }

    [Fact]
    public void Csv_reads_quotes_commas_and_line_breaks_inside_a_field()
    {
        var records = Csv.Read(new StringReader("a,\"b,1\",\"say \"\"hi\"\"\"\r\n\"two\nlines\",,x\n")).ToList();

        Assert.Equal(2, records.Count);
        Assert.Equal(["a", "b,1", "say \"hi\""], records[0]);
        Assert.Equal(["two\nlines", "", "x"], records[1]);
    }

    [Fact]
    public void Csv_writes_what_it_can_read_back()
    {
        string[] fields = ["plain", "with,comma", "with \"quote\"", "two\nlines", ""];
        var writer = new StringWriter();
        Csv.WriteRecord(writer, fields);

        Assert.Equal(fields, Csv.Read(new StringReader(writer.ToString())).Single());
    }
}

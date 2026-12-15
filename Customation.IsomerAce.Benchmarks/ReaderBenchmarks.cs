using BenchmarkDotNet.Attributes;
using Customation.IsomerAce.Data;
using Dapper;
using System.Data.Common;

namespace Customation.IsomerAce.Benchmarks;

/// <summary>
/// Mapper cost alone: 1,000 rows of <see cref="Post"/> from an in-memory reader.
/// </summary>
[MemoryDiagnoser]
public class ReaderBenchmarks
{
    private const int Rows = 1000;

    private readonly PostDataReader _reader = new(Rows);

    [Benchmark(Baseline = true, Description = "Hand-written")]
    public List<Post> HandWritten()
    {
        _reader.Reset();
        DbDataReader reader = _reader;
        List<Post> list = [];

        while (reader.Read())
        {
            Post post = new()
            {
                Id = reader.GetInt32(0),
                CreationDate = reader.GetDateTime(2),
                LastChangeDate = reader.GetDateTime(3),
            };

            if (!reader.IsDBNull(1)) post.Text = reader.GetString(1);
            if (!reader.IsDBNull(4)) post.Counter1 = reader.GetInt32(4);
            if (!reader.IsDBNull(5)) post.Counter2 = reader.GetInt32(5);
            if (!reader.IsDBNull(6)) post.Counter3 = reader.GetInt32(6);
            if (!reader.IsDBNull(7)) post.Counter4 = reader.GetInt32(7);
            if (!reader.IsDBNull(8)) post.Counter5 = reader.GetInt32(8);
            if (!reader.IsDBNull(9)) post.Counter6 = reader.GetInt32(9);
            if (!reader.IsDBNull(10)) post.Counter7 = reader.GetInt32(10);
            if (!reader.IsDBNull(11)) post.Counter8 = reader.GetInt32(11);
            if (!reader.IsDBNull(12)) post.Counter9 = reader.GetInt32(12);

            list.Add(post);
        }

        return list;
    }

    [Benchmark(Description = "Dapper")]
    public List<Post> Dapper()
    {
        _reader.Reset();
        DbDataReader reader = _reader;
        Func<DbDataReader, Post> parse = reader.GetRowParser<Post>();
        List<Post> list = [];

        while (reader.Read())
        {
            list.Add(parse(reader));
        }

        return list;
    }

    [Benchmark(Description = "IsomerAce")]
    public List<Post> IsomerAce()
    {
        _reader.Reset();
        return Mapper<Post>.MapAll(_reader);
    }
}

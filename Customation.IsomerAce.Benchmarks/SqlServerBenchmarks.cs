using BenchmarkDotNet.Attributes;
using Customation.IsomerAce.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using System.Data;

namespace Customation.IsomerAce.Benchmarks;

/// <summary>
/// SQL Server end to end: a query that returns 1,000 rows, and a query for one
/// row by a parameter (the case Dapper's own benchmarks measure). The table is
/// a temporary one on the benchmark's connection. The connection string comes
/// from ISOMERACE_SQLSERVER, and defaults to the local default instance.
/// </summary>
[MemoryDiagnoser]
public class SqlServerBenchmarks
{
    private const string Sql = "select * from #Posts";
    private const string ByIdSql = "select * from #Posts where Id = @Id";

    private SqlConnection _connection = null!;
    private int _id;

    [GlobalSetup]
    public void Setup()
    {
        _connection = new SqlConnection(
            Environment.GetEnvironmentVariable("ISOMERACE_SQLSERVER")
            ?? "Server=.;Database=tempdb;Integrated Security=true;TrustServerCertificate=true");
        _connection.Open();

        DbConnectionExtensions.Execute(_connection, """
            create table #Posts (
                Id int primary key, Text nvarchar(max) not null,
                CreationDate datetime not null, LastChangeDate datetime not null,
                Counter1 int, Counter2 int, Counter3 int, Counter4 int, Counter5 int,
                Counter6 int, Counter7 int, Counter8 int, Counter9 int)
            """);

        DbConnectionExtensions.Execute(_connection,
            "insert into #Posts values (@Id, @Text, @CreationDate, @LastChangeDate, @Counter1, @Counter2, @Counter3, @Counter4, @Counter5, @Counter6, @Counter7, @Counter8, @Counter9)",
            Enumerable.Range(1, 1000).Select(i => new Post
            {
                Id = i,
                Text = new string('x', 200 + i % 64),
                CreationDate = new DateTime(2011, 9, 8).AddMinutes(i),
                LastChangeDate = new DateTime(2011, 9, 8).AddMinutes(i),
                Counter1 = Counter(i, 1), Counter2 = Counter(i, 2), Counter3 = Counter(i, 3),
                Counter4 = Counter(i, 4), Counter5 = Counter(i, 5), Counter6 = Counter(i, 6),
                Counter7 = Counter(i, 7), Counter8 = Counter(i, 8), Counter9 = Counter(i, 9),
            }).ToList());

        static int? Counter(int row, int column) => (row + column) % 3 == 0 ? null : row + column;
    }

    [GlobalCleanup]
    public void Cleanup() => _connection.Dispose();

    private static Post Read(SqlDataReader reader)
    {
        Post post = new()
        {
            Id = reader.GetInt32(0),
            Text = reader.GetString(1),
            CreationDate = reader.GetDateTime(2),
            LastChangeDate = reader.GetDateTime(3),
        };

        if (!reader.IsDBNull(4)) post.Counter1 = reader.GetInt32(4);
        if (!reader.IsDBNull(5)) post.Counter2 = reader.GetInt32(5);
        if (!reader.IsDBNull(6)) post.Counter3 = reader.GetInt32(6);
        if (!reader.IsDBNull(7)) post.Counter4 = reader.GetInt32(7);
        if (!reader.IsDBNull(8)) post.Counter5 = reader.GetInt32(8);
        if (!reader.IsDBNull(9)) post.Counter6 = reader.GetInt32(9);
        if (!reader.IsDBNull(10)) post.Counter7 = reader.GetInt32(10);
        if (!reader.IsDBNull(11)) post.Counter8 = reader.GetInt32(11);
        if (!reader.IsDBNull(12)) post.Counter9 = reader.GetInt32(12);

        return post;
    }

    [Benchmark(Description = "1000 rows: hand-written")]
    public List<Post> HandWritten()
    {
        using SqlCommand command = new(Sql, _connection);
        using SqlDataReader reader = command.ExecuteReader();
        List<Post> list = [];

        while (reader.Read())
        {
            list.Add(Read(reader));
        }

        return list;
    }

    [Benchmark(Description = "1000 rows: Dapper")]
    public List<Post> Dapper() => SqlMapper.Query<Post>(_connection, Sql).AsList();

    [Benchmark(Description = "1000 rows: IsomerAce")]
    public List<Post> IsomerAce() => DbConnectionExtensions.Query<Post>(_connection, Sql);

    [Benchmark(Description = "By id: hand-written")]
    public Post? ByIdHandWritten()
    {
        using SqlCommand command = new(ByIdSql, _connection);
        command.Parameters.Add("@Id", SqlDbType.Int).Value = NextId();
        using SqlDataReader reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    [Benchmark(Description = "By id: Dapper")]
    public Post? ByIdDapper() => SqlMapper.QueryFirstOrDefault<Post>(_connection, ByIdSql, new { Id = NextId() });

    [Benchmark(Description = "By id: IsomerAce")]
    public Post? ByIdIsomerAce() => DbConnectionExtensions.QueryFirstOrDefault<Post>(_connection, ByIdSql, new { Id = NextId() });

    private int NextId() => _id = _id % 1000 + 1;
}

using BenchmarkDotNet.Attributes;
using Customation.IsomerAce.Data;
using Dapper;
using LinqToDB.Data;
using LinqToDB.DataProvider.SQLite;
using LinqToDB;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace Customation.IsomerAce.Benchmarks;

/// <summary>
/// A real provider end to end, on in-memory SQLite: a query that returns
/// 1,000 rows, and a query for one row by a parameter. SQLite hands back long
/// and text, so every column but Text is converted.
/// </summary>
/// <remarks>
/// Every library gets the same open connection and, where it takes SQL, the
/// same SQL. Entity Framework Core takes a LINQ query without change tracking,
/// on one context kept for the whole run.
/// </remarks>
[MemoryDiagnoser]
public class SqliteBenchmarks
{
    private const string Sql = "select * from Posts";
    private const string ByIdSql = "select * from Posts where Id = @Id";

    private SqliteConnection _connection = null!;
    private SqliteCommand _command = null!;
    private PostContext _entityFramework = null!;
    private DataConnection _linqToDb = null!;
    private PetaPoco.Database _petaPoco = null!;
    private int _id;

    private sealed class PostContext(DbContextOptions<PostContext> options) : DbContext(options)
    {
        public DbSet<Post> Posts => Set<Post>();

        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Post>().ToTable("Posts");
    }

    [GlobalSetup]
    public void Setup()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        Run("""
            create table Posts (
                Id integer primary key, Text text not null,
                CreationDate text not null, LastChangeDate text not null,
                Counter1 integer, Counter2 integer, Counter3 integer, Counter4 integer, Counter5 integer,
                Counter6 integer, Counter7 integer, Counter8 integer, Counter9 integer)
            """);

        using SqliteTransaction transaction = _connection.BeginTransaction();
        for (int i = 1; i <= 1000; i++)
        {
            string date = new DateTime(2011, 9, 8).AddMinutes(i).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            string counters = string.Join(", ", Enumerable.Range(1, 9).Select(c => (i + c) % 3 == 0 ? "null" : (i + c).ToString(CultureInfo.InvariantCulture)));
            Run($"insert into Posts values ({i}, '{new string('x', 200 + i % 64)}', '{date}', '{date}', {counters})");
        }

        transaction.Commit();

        _command = _connection.CreateCommand();
        _command.CommandText = Sql;

        _entityFramework = new PostContext(new DbContextOptionsBuilder<PostContext>().UseSqlite(_connection).Options);
        _linqToDb = new DataConnection(new DataOptions().UseConnection(
            SQLiteTools.GetDataProvider(SQLiteProvider.Microsoft), _connection));
        _petaPoco = new PetaPoco.Database(_connection);

        RepoDb.SqliteGlobalConfiguration.UseSqlite(RepoDb.GlobalConfiguration.Setup(
            new RepoDb.Options.GlobalConfigurationOptions { ConversionType = RepoDb.Enumerations.ConversionType.Automatic }));

        Check.Same(HandWritten(),
            ("Dapper", Dapper()), ("IsomerAce", IsomerAce()), ("EF Core", EntityFramework()),
            ("linq2db", LinqToDb()), ("RepoDb", RepoDbQuery()), ("PetaPoco", PetaPocoQuery()));

        _id = 41;
        Post? expected = ByIdHandWritten();
        (string, Func<Post?>)[] byId =
        [
            ("Dapper", ByIdDapper), ("IsomerAce", ByIdIsomerAce), ("EF Core", ByIdEntityFramework),
            ("linq2db", ByIdLinqToDb), ("RepoDb", ByIdRepoDb), ("PetaPoco", ByIdPetaPoco),
        ];

        foreach ((string library, Func<Post?> query) in byId)
        {
            _id = 41;
            Check.Same(expected, (library, query()));
        }
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _command.Dispose();
        _entityFramework.Dispose();
        _linqToDb.Dispose();
        _connection.Dispose();
    }

    private void Run(string sql)
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static Post Read(SqliteDataReader reader)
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
        using SqliteDataReader reader = _command.ExecuteReader();
        List<Post> list = [];

        while (reader.Read())
        {
            list.Add(Read(reader));
        }

        return list;
    }

    [Benchmark(Description = "1000 rows: Dapper")]
    public List<Post> Dapper() => global::Dapper.SqlMapper.Query<Post>(_connection, Sql).AsList();

    [Benchmark(Description = "1000 rows: IsomerAce")]
    public List<Post> IsomerAce() => DbConnectionExtensions.Query<Post>(_connection, Sql);

    [Benchmark(Description = "1000 rows: EF Core")]
    public List<Post> EntityFramework() => _entityFramework.Posts.AsNoTracking().ToList();

    [Benchmark(Description = "1000 rows: linq2db")]
    public List<Post> LinqToDb() => _linqToDb.Query<Post>(Sql).ToList();

    [Benchmark(Description = "1000 rows: RepoDb")]
    public List<Post> RepoDbQuery() => RepoDb.DbConnectionExtension.ExecuteQuery<Post>(_connection, Sql).AsList();

    [Benchmark(Description = "1000 rows: PetaPoco")]
    public List<Post> PetaPocoQuery() => _petaPoco.Fetch<Post>(Sql);

    [Benchmark(Description = "By id: hand-written")]
    public Post? ByIdHandWritten()
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = ByIdSql;
        command.Parameters.AddWithValue("@Id", NextId());
        using SqliteDataReader reader = command.ExecuteReader();
        return reader.Read() ? Read(reader) : null;
    }

    [Benchmark(Description = "By id: Dapper")]
    public Post? ByIdDapper() => global::Dapper.SqlMapper.QueryFirstOrDefault<Post>(_connection, ByIdSql, new { Id = NextId() });

    [Benchmark(Description = "By id: IsomerAce")]
    public Post? ByIdIsomerAce() => DbConnectionExtensions.QueryFirstOrDefault<Post>(_connection, ByIdSql, new { Id = NextId() });

    [Benchmark(Description = "By id: EF Core")]
    public Post? ByIdEntityFramework()
    {
        int id = NextId();
        return _entityFramework.Posts.AsNoTracking().FirstOrDefault(post => post.Id == id);
    }

    [Benchmark(Description = "By id: linq2db")]
    public Post? ByIdLinqToDb() => _linqToDb.Query<Post>(ByIdSql, new DataParameter("Id", NextId())).FirstOrDefault();

    [Benchmark(Description = "By id: RepoDb")]
    public Post? ByIdRepoDb() => RepoDb.DbConnectionExtension.ExecuteQuery<Post>(_connection, ByIdSql, new { Id = NextId() }).FirstOrDefault();

    [Benchmark(Description = "By id: PetaPoco")]
    public Post? ByIdPetaPoco() => _petaPoco.FirstOrDefault<Post>("select * from Posts where Id = @0", NextId());

    private int NextId() => _id = _id % 1000 + 1;
}

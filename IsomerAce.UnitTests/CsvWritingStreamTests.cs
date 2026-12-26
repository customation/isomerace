using System.Data;
using System.Text;
using IsomerAce.Data;

namespace IsomerAce.UnitTests;

/// <summary>How the CSV outputs treat the stream and the file they write to, awaited and not.</summary>
public sealed class CsvWritingStreamTests
{
    public sealed class Item
    {
        public int Id { get; set; }

        public string? Name { get; set; }
    }

    private const int Many = 20_000;

    private static IEnumerable<Item> Items(int count) => Enumerable.Range(1, count).Select(i => new Item { Id = i, Name = $"name {i}" });

    private static string Text(int count) => "Id,Name\r\n" + string.Concat(Items(count).Select(item => $"{item.Id},{item.Name}\r\n"));

    /// <summary>As many good items as are given, and then a null, which is refused.</summary>
    private static IEnumerable<Item?> Broken(int good) => Items(good).Append(null);

    private static DataTable Table(int count)
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));

        foreach (Item item in Items(count))
        {
            table.Rows.Add(item.Id, item.Name);
        }

        return table;
    }

    [Fact]
    public void AStreamIsWrittenAsTheRowsComeFlushedAndLeftOpen()
    {
        using CsvWritingKit.ForwardStream stream = new();
        Assert.Equal(Many, Mapper.WriteAll(Items(Many), Csv.To(stream)));

        Assert.Equal(Text(Many), CsvWritingKit.Utf8.GetString(stream.ToArray()));
        Assert.True(stream.Writes > 10);
        Assert.True(stream.LargestWrite < 17 * 1024);
        Assert.Equal(1, stream.Flushes);
        Assert.False(stream.Closed);
    }

    [Fact]
    public async Task AnAwaitedWriteMakesNoSynchronousWriteOrFlush()
    {
        foreach (int count in new[] { 0, 1, Many })
        {
            CsvWritingKit.AwaitedStream[] streams = [new(), new(), new(), new(), new()];
            Assert.Equal(count, await Mapper.WriteAllAsync(CsvWritingKit.Async(Items(count)), Csv.To(streams[0])));
            Assert.Equal(count, await Mapper.WriteAllAsync(Table(count).CreateDataReader(), Csv.To(streams[1])));
            Assert.Equal(count, await Mapper.WriteAllAsync(Items(count).ToList(), Csv.To(streams[2])));
            Assert.Equal(count, await Mapper.WriteAllAsync(new System.Collections.ArrayList(Items(count).ToArray()), Csv.To(streams[3])));
            Assert.Equal(count, await Mapper.WriteAllAsync(Table(count), Csv.To(streams[4])));

            foreach (CsvWritingKit.AwaitedStream stream in streams)
            {
                // A list that does not say what it holds has no names before its first item.
                Assert.Equal(count == 0 && stream == streams[3] ? "" : Text(count), CsvWritingKit.Utf8.GetString(stream.ToArray()));
                Assert.Equal(1, stream.Flushes);
                Assert.False(stream.Closed);
            }

            Assert.All(streams, stream => Assert.True(stream.LargestWrite < 17 * 1024));
        }
    }

    [Fact]
    public async Task AnAwaitedWriteInAnotherEncodingMakesNoSynchronousWriteEither()
    {
        CsvWritingKit.AwaitedStream stream = new();
        await Mapper.WriteAllAsync(CsvWritingKit.Async(Items(Many)), Csv.To(stream, new CsvOptions { Encoding = System.Text.Encoding.Unicode }));
        Assert.Equal("\uFEFF" + Text(Many), System.Text.Encoding.Unicode.GetString(stream.ToArray()));
    }

    [Fact]
    public async Task ACancelledWriteStops()
    {
        using CancellationTokenSource source = new();
        CsvWritingKit.AwaitedStream stream = new();
        int read = 0;

        IEnumerable<Item> items = Items(Many).Select(item =>
        {
            if (++read == 5_000)
            {
                source.Cancel();
            }

            return item;
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Mapper.WriteAllAsync(CsvWritingKit.Async(items), Csv.To(stream), source.Token));
        Assert.Equal(5_000, read);
        Assert.True(stream.ToArray().Length > 0);
        Assert.StartsWith(CsvWritingKit.Utf8.GetString(stream.ToArray()), Text(Many));
    }

    [Fact]
    public async Task ATokenThatIsCancelledAlreadyLeavesTheFileAsItIs()
    {
        string path = CsvWritingKit.NewPath();
        File.WriteAllText(path, "before");

        try
        {
            CancellationToken cancelled = new(canceled: true);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Mapper.WriteAllAsync(new List<Item>(), Csv.ToFile(path), cancelled));
            Assert.Equal("before", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileIsReplacedAndClosed(bool awaited)
    {
        string path = CsvWritingKit.NewPath();
        File.WriteAllText(path, new string('x', 1_000_000));

        try
        {
            Output<long> output = Csv.ToFile(path);

            // The one output writes the file as often as it is used.
            for (int i = 0; i < 2; i++)
            {
                Assert.Equal(Many, awaited ? await Mapper.WriteAllAsync(CsvWritingKit.Async(Items(Many)), output) : Mapper.WriteAll(Items(Many), output));
            }

            using FileStream alone = new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            using StreamReader reader = new(alone);
            Assert.Equal(Text(Many), reader.ReadToEnd());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, Many)]
    [InlineData(true, 1)]
    [InlineData(true, Many)]
    public async Task AFileIsDeletedWhenTheWriteFailsHalfway(bool awaited, int good)
    {
        string path = CsvWritingKit.NewPath();
        File.WriteAllText(path, "before");
        InvalidOperationException error = awaited
            ? await Assert.ThrowsAsync<InvalidOperationException>(() => Mapper.WriteAllAsync(CsvWritingKit.Async(Broken(good)), Csv.ToFile(path)))
            : Assert.Throws<InvalidOperationException>(() => Mapper.WriteAll(Broken(good), Csv.ToFile(path)));

        Assert.Equal($"Row {good + 1} is null. A null item cannot be written as CSV.", error.Message);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task ACancelledFileIsDeleted()
    {
        using CancellationTokenSource source = new();
        string path = CsvWritingKit.NewPath();
        IEnumerable<Item> items = Items(Many).Select(item =>
        {
            if (item.Id == 5_000)
            {
                source.Cancel();
            }

            return item;
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Mapper.WriteAllAsync(CsvWritingKit.Async(items), Csv.ToFile(path), source.Token));
        Assert.False(File.Exists(path));
    }

    /// <summary>A call that has no row to write has not opened the file.</summary>
    [Fact]
    public async Task ACallThatFailsBeforeItHasARowLeavesTheFileThatIsThere()
    {
        string path = CsvWritingKit.NewPath();
        File.WriteAllText(path, "before");
        Output<long> output = Csv.ToFile(path);

        try
        {
            Assert.Throws<InvalidOperationException>(() => Mapper.WriteAll(new Item(), output));
            Assert.Throws<InvalidOperationException>(() => Mapper.WriteAll(CsvWritingKit.Async(Items(2)), output));
            Assert.Throws<InvalidOperationException>(() => Mapper.WriteAll(new List<int> { 1 }, output));
            Assert.Throws<InvalidOperationException>(() => Mapper.Write(5, output));
            Assert.Throws<InvalidOperationException>(() => Mapper.Write((Item)null!, output));
            Assert.Throws<InvalidOperationException>(() => Mapper.Write(new { Name = (string?)null }, output));
            Assert.Throws<InvalidOperationException>(() => Mapper.Write(new Dictionary<string, int> { ["A"] = 1 }, Csv.ToFile(path, new CsvOptions { Columns = ["A", "B"] })));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Mapper.WriteAllAsync(new Item(), output));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Mapper.WriteAllAsync(new List<int> { 1 }, output));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Mapper.WriteAllAsync(CsvWritingKit.Async(Broken(0)), output));
            Assert.Equal("before", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>What the encoding does not have is found in the header and the first row before the file is opened.</summary>
    [Theory]
    [InlineData(false, "a", "\u20AC", 1, "The header")]
    [InlineData(false, "a", "\u20AC", 0, "The header")]
    [InlineData(false, "\u20AC", "Name", 1, "Row 1")]
    [InlineData(true, "a", "\u20AC", 1, "The header")]
    [InlineData(true, "a", "\u20AC", 0, "The header")]
    [InlineData(true, "\u20AC", "Name", 1, "Row 1")]
    public async Task ACharacterTheEncodingDoesNotHaveInTheFirstRowLeavesTheFileThatIsThere(bool awaited, string value, string name, int rows, string where)
    {
        string path = CsvWritingKit.NewPath();
        File.WriteAllText(path, "before");
        Output<long> output = Csv.ToFile(path, new CsvOptions { Encoding = Encoding.GetEncoding("iso-8859-1"), Columns = ["Id", name] });
        Item[] items = [.. Enumerable.Range(1, rows).Select(id => new Item { Id = id, Name = value })];

        try
        {
            InvalidOperationException error = awaited
                ? await Assert.ThrowsAsync<InvalidOperationException>(() => Mapper.WriteAllAsync(items, output))
                : Assert.Throws<InvalidOperationException>(() => Mapper.WriteAll(items, output));
            Assert.StartsWith($"{where} has '\u20AC' (U+20AC)", error.Message);
            Assert.Equal("before", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileThatIsReadAsItIsWrittenIsLeftAsItIs(bool awaited)
    {
        string path = CsvWritingKit.NewPath();
        File.WriteAllText(path, Text(Many));

        try
        {
            if (awaited)
            {
                await Assert.ThrowsAsync<IOException>(() => Mapper.WriteAllAsync(Mapper<Item>.StreamAsync(Csv.File(path)), Csv.ToFile(path)));
            }
            else
            {
                Assert.Throws<IOException>(() => Mapper.WriteAll(Mapper<Item>.Stream(Csv.File(path)), Csv.ToFile(path)));
            }

            Assert.Equal(Text(Many), File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// The handle of the file is one for overlapped writes where the call is awaited, and not where it is not:
    /// asked of the system while the rows are written, as nothing else tells the two apart.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAwaitedFileIsOpenedForWritesWithoutBlocking(bool awaited)
    {
        if (!System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows))
        {
            return;
        }

        string path = CsvWritingKit.NewPath();
        bool? overlapped = null;
        IEnumerable<Item> items = Items(3).Select(item =>
        {
            overlapped = item.Id == 3 ? FileHandles.IsOverlapped(path) : null;
            return item;
        });

        try
        {
            long rows = awaited ? await Mapper.WriteAllAsync(CsvWritingKit.Async(items), Csv.ToFile(path)) : Mapper.WriteAll(items, Csv.ToFile(path));
            Assert.Equal(3, rows);
            Assert.Equal(awaited, overlapped);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>The handles of this process, on Windows.</summary>
    private static class FileHandles
    {
        private const int Disk = 1;
        private const int ModeInformation = 16;
        private const int SynchronousAlert = 0x10;
        private const int SynchronousNonAlert = 0x20;

        /// <summary>Whether the handle this process has open on the file is for overlapped input and output; null where it has none.</summary>
        public static bool? IsOverlapped(string path)
        {
            System.Text.StringBuilder name = new(1024);

            for (int value = 4; value < 0x40000; value += 4)
            {
                IntPtr handle = new(value);

                if (GetFileType(handle) == Disk && GetFinalPathNameByHandle(handle, name, name.Capacity, 0) > 0
                    && name.ToString().EndsWith(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)
                    && NtQueryInformationFile(handle, out _, out int mode, sizeof(int), ModeInformation) == 0)
                {
                    return (mode & (SynchronousAlert | SynchronousNonAlert)) == 0;
                }
            }

            return null;
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct Status
        {
            public IntPtr Result;
            public IntPtr Information;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern int GetFileType(IntPtr file);

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, EntryPoint = "GetFinalPathNameByHandleW")]
        private static extern int GetFinalPathNameByHandle(IntPtr file, System.Text.StringBuilder path, int length, int flags);

        [System.Runtime.InteropServices.DllImport("ntdll.dll")]
        private static extern int NtQueryInformationFile(IntPtr file, out Status status, out int information, int length, int kind);
    }

    [Fact]
    public void AFileThatCannotBeOpenedIsNotDeleted()
    {
        string path = CsvWritingKit.NewPath();
        File.WriteAllText(path, "before");

        try
        {
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.Throws<IOException>(() => Mapper.WriteAll(Items(1), Csv.ToFile(path)));
            }

            Assert.Equal("before", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class FullStream : CsvWritingKit.ForwardStream
    {
        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("The disk is full.");
    }

    [Fact]
    public void AFailureOfTheStreamIsTheOneThatIsThrown()
    {
        Assert.Equal("The disk is full.", Assert.Throws<IOException>(() => Mapper.WriteAll(Items(Many), Csv.To(new FullStream()))).Message);
        Assert.Equal("The disk is full.", Assert.Throws<IOException>(() => Mapper.WriteAll(Table(Many).CreateDataReader(), Csv.To(new FullStream()))).Message);
    }

    [Fact]
    public void ACallAfterOneThatFailedStartsAfresh()
    {
        Assert.Throws<InvalidOperationException>(() => Mapper.WriteAll(Broken(3), Csv.ToText()));
        Assert.Equal(Text(2), Mapper.WriteAll(Items(2), Csv.ToText()));
    }
}

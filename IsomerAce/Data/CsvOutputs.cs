using System.Buffers;

namespace IsomerAce.Data;

/// <summary>
/// An output that writes CSV through a <see cref="CsvWriter"/> made for each call: what the outputs of
/// <see cref="Csv"/> have in common, which is how the writer is begun, written to and ended.
/// </summary>
internal abstract class CsvOutput<TResult>(CsvFormat format) : Output<CsvWriter, string, TResult>(CsvTarget.For(format))
{
    /// <summary>The options of the output.</summary>
    protected CsvFormat Format { get; } = format;

    /// <summary>A writer that has begun: with the header, where the names of <paramref name="items"/> are known. The caller disposes it.</summary>
    protected CsvWriter Begin(Writable<CsvWriter> items)
    {
        // What the items hold is looked at first: a type that cannot be written fails before there is a writer.
        IReadOnlyList<string>? names = items.RowNames;
        CsvWriter writer = new(Format);

        try
        {
            writer.Begin(names);
            return writer;
        }
        catch
        {
            writer.Dispose();
            throw;
        }
    }

    /// <summary>Writes the rows, to <paramref name="sink"/> where there is one, and sends the last of them.</summary>
    /// <returns>How many rows were written.</returns>
    protected static long Run(CsvWriter writer, Writable<CsvWriter> items, CsvSink? sink)
    {
        if (sink is not null)
        {
            writer.SendTo(sink, awaited: false);
        }

        try
        {
            items.WriteTo(writer);
        }
        catch (Exception error)
        {
            writer.RethrowIfWrapped(error);
            throw;
        }

        writer.End();
        return writer.Rows;
    }

    /// <summary>As <see cref="Run"/>, reading the items and sending the rows without blocking.</summary>
    protected static async Task<long> RunAsync(CsvWriter writer, Writable<CsvWriter> items, CsvSink? sink, CancellationToken cancellationToken)
    {
        if (sink is not null)
        {
            writer.SendTo(sink, awaited: true);
        }

        try
        {
            await items.WriteToAsync(writer, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            writer.RethrowIfWrapped(error);
            throw;
        }

        await writer.EndAsync(cancellationToken).ConfigureAwait(false);
        return writer.Rows;
    }

    protected sealed override ValueTask Written(CsvWriter writer, CancellationToken cancellationToken) => writer.SendAsync(cancellationToken);
}

/// <summary>CSV that is held in memory and given back as the result: text or a new array. One serves every call.</summary>
internal abstract class CsvMemoryOutput<TResult>(CsvFormat format) : CsvOutput<TResult>(format)
{
    protected sealed override TResult Write(Writable<CsvWriter> items)
    {
        using CsvWriter writer = Begin(items);
        Run(writer, items, null);
        return Result(writer);
    }

    protected sealed override async Task<TResult> WriteAsync(Writable<CsvWriter> items, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using CsvWriter writer = Begin(items);
        await RunAsync(writer, items, null, cancellationToken).ConfigureAwait(false);
        return Result(writer);
    }

    /// <summary>What the call gives back of what was written.</summary>
    protected abstract TResult Result(CsvWriter writer);
}

/// <summary>What <see cref="Csv.ToText"/> gives: the CSV as text.</summary>
internal sealed class CsvTextOutput(CsvFormat format) : CsvMemoryOutput<string>(format)
{
    public static readonly CsvTextOutput Default = new(CsvFormat.Default);

    protected override string Result(CsvWriter writer) => writer.Text();
}

/// <summary>What <see cref="Csv.ToUtf8"/> gives: the CSV in UTF-8, in a new array.</summary>
internal sealed class CsvUtf8Output(CsvFormat format) : CsvMemoryOutput<byte[]>(format)
{
    public static readonly CsvUtf8Output Default = new(CsvFormat.Default);

    protected override byte[] Result(CsvWriter writer) => writer.ToArray();
}

/// <summary>What <see cref="Csv.To(IBufferWriter{byte}, CsvOptions)"/> gives: the CSV in UTF-8, written to the caller's buffer writer.</summary>
internal sealed class CsvBufferWrite(CsvFormat format, IBufferWriter<byte> utf8) : CsvOutput<long>(format)
{
    protected override long Write(Writable<CsvWriter> items)
    {
        using CsvWriter writer = Begin(items);
        return Run(writer, items, new CsvBufferSink(utf8));
    }

    protected override async Task<long> WriteAsync(Writable<CsvWriter> items, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using CsvWriter writer = Begin(items);
        return await RunAsync(writer, items, new CsvBufferSink(utf8), cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>What <see cref="Csv.To(Stream, CsvOptions)"/> gives: the CSV sent to the stream as it is written, which is left open.</summary>
internal sealed class CsvStreamWrite(CsvFormat format, Stream stream) : CsvOutput<long>(format)
{
    protected override long Write(Writable<CsvWriter> items)
    {
        using CsvWriter writer = Begin(items);
        return Run(writer, items, new CsvStreamSink(stream, Format));
    }

    protected override async Task<long> WriteAsync(Writable<CsvWriter> items, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using CsvWriter writer = Begin(items);
        return await RunAsync(writer, items, new CsvStreamSink(stream, Format), cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// What <see cref="Csv.ToFile"/> gives: the CSV in a file, which each call replaces and closes. A file whose
/// write fails is deleted, as half of one looks like a whole one; a call that fails before it has a whole row
/// has not opened it, and leaves the file that is there.
/// </summary>
internal sealed class CsvFileWrite(CsvFormat format, string path) : CsvOutput<long>(format)
{
    protected override long Write(Writable<CsvWriter> items)
    {
        using CsvWriter writer = Begin(items);
        CsvFileSink file = new(path, FileOptions.None, Format);

        try
        {
            try
            {
                return Run(writer, items, file);
            }
            finally
            {
                file.Close();
            }
        }
        catch
        {
            file.Delete();
            throw;
        }
    }

    protected override async Task<long> WriteAsync(Writable<CsvWriter> items, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using CsvWriter writer = Begin(items);
        CsvFileSink file = new(path, FileOptions.Asynchronous, Format);

        try
        {
            try
            {
                return await RunAsync(writer, items, file, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await file.CloseAsync().ConfigureAwait(false);
            }
        }
        catch
        {
            file.Delete();
            throw;
        }
    }
}

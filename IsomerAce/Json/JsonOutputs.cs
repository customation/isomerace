using System.Buffers;
using System.Text.Json;

namespace IsomerAce.Json;

/// <summary>
/// An output that writes JSON through a <see cref="Utf8JsonWriter"/> made for each call: what the outputs of
/// <see cref="Json"/> have in common, which is how a writer is written to, finished and, on a failure, let go.
/// </summary>
internal abstract class JsonWriterOutput<TResult> : Output<Utf8JsonWriter, JsonEncodedText, TResult>
{
    protected JsonWriterOutput(JsonTarget target)
        : base(target)
    {
        Options = target.WriterOptions;
    }

    /// <summary>The options of the target, for the writers this makes.</summary>
    protected JsonWriterOptions Options { get; }

    /// <summary>
    /// Writes <paramref name="items"/> to <paramref name="writer"/>, flushes and disposes it. On a failure the
    /// writer is let go without sending what it holds, and the failure is thrown.
    /// </summary>
    /// <returns>How many items were written.</returns>
    protected static long Run(Utf8JsonWriter writer, Writable<Utf8JsonWriter> items)
    {
        long count;

        try
        {
            count = items.WriteTo(writer);
            writer.Flush();
        }
        catch
        {
            JsonTarget.Abandon(writer);
            throw;
        }

        writer.Dispose();
        return count;
    }

    /// <summary>As <see cref="Run"/>, writing the items without blocking and awaiting the flush.</summary>
    protected static async Task<long> RunAsync(Utf8JsonWriter writer, Writable<Utf8JsonWriter> items, CancellationToken cancellationToken)
    {
        long count;

        try
        {
            count = await items.WriteToAsync(writer, cancellationToken).ConfigureAwait(false);
            await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            JsonTarget.Abandon(writer);
            throw;
        }

        await writer.DisposeAsync().ConfigureAwait(false);
        return count;
    }
}

/// <summary>
/// JSON written to a buffer of the thread, and given back as the result: text or a new array. One serves every
/// call of its target; the buffer and the writer are the call's own.
/// </summary>
internal abstract class JsonMemoryOutput<TResult> : JsonWriterOutput<TResult>
{
    protected JsonMemoryOutput(JsonTarget target)
        : base(target)
    {
    }

    protected sealed override TResult Write(Writable<Utf8JsonWriter> items)
    {
        JsonOutput output = JsonOutput.Rent();

        try
        {
            // Run, written out: this is the write of one item to text, where a call more costs what can be measured.
            Utf8JsonWriter writer = new(output, Options);

            try
            {
                items.WriteTo(writer);
                writer.Flush();
            }
            catch
            {
                JsonTarget.Abandon(writer);
                throw;
            }

            writer.Dispose();
            return Result(output);
        }
        finally
        {
            output.Return();
        }
    }

    protected sealed override async Task<TResult> WriteAsync(Writable<Utf8JsonWriter> items, CancellationToken cancellationToken)
    {
        JsonOutput output = JsonOutput.Rent();

        try
        {
            await RunAsync(new Utf8JsonWriter(output, Options), items, cancellationToken).ConfigureAwait(false);
            return Result(output);
        }
        finally
        {
            output.Return();
        }
    }

    /// <summary>What the call gives back of what was written.</summary>
    protected abstract TResult Result(JsonOutput output);
}

/// <summary>What <see cref="Json.ToText"/> gives: the JSON as text.</summary>
internal sealed class JsonTextOutput(JsonTarget target) : JsonMemoryOutput<string>(target)
{
    protected override string Result(JsonOutput output) => output.Text();
}

/// <summary>What <see cref="Json.ToUtf8"/> gives: the JSON in UTF-8, in a new array.</summary>
internal sealed class JsonUtf8Output(JsonTarget target) : JsonMemoryOutput<byte[]>(target)
{
    protected override byte[] Result(JsonOutput output) => output.ToArray();
}

/// <summary>
/// What <see cref="Json.To(Stream, JsonTarget)"/> gives: the JSON in UTF-8, sent to the stream as it is written,
/// which is left open. A write that is awaited sends what is written whenever it has grown to about 16 KB.
/// </summary>
internal sealed class JsonStreamWrite(JsonTarget target, Stream utf8) : JsonWriterOutput<long>(target)
{
    /// <summary>How much a writer holds before a write that is awaited sends it to the stream.</summary>
    private const int FlushSize = 16 * 1024;

    protected override long Write(Writable<Utf8JsonWriter> items)
    {
        // Completed buffers are sent as the items are written: memory is that of the largest token, not of the whole result.
        using JsonStreamOutput output = new(utf8);

        try
        {
            long count = Run(new Utf8JsonWriter(output, Options), items);
            output.Flush();
            return count;
        }
        catch (Exception error)
        {
            output.RethrowIfWrapped(error);
            throw;
        }
    }

    protected override Task<long> WriteAsync(Writable<Utf8JsonWriter> items, CancellationToken cancellationToken)
        => RunAsync(new Utf8JsonWriter(utf8, Options), items, cancellationToken);

    protected override async ValueTask Written(Utf8JsonWriter writer, CancellationToken cancellationToken)
    {
        if (writer.BytesPending >= FlushSize)
        {
            await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}

/// <summary>What <see cref="Json.To(IBufferWriter{byte}, JsonTarget)"/> gives: the JSON in UTF-8, written to the caller's buffer writer.</summary>
internal sealed class JsonBufferWrite(JsonTarget target, IBufferWriter<byte> utf8) : JsonWriterOutput<long>(target)
{
    protected override long Write(Writable<Utf8JsonWriter> items) => Run(new Utf8JsonWriter(utf8, Options), items);

    protected override Task<long> WriteAsync(Writable<Utf8JsonWriter> items, CancellationToken cancellationToken)
        => RunAsync(new Utf8JsonWriter(utf8, Options), items, cancellationToken);
}

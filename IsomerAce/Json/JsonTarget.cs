using System.Buffers;
using System.Data.Common;
using System.Globalization;
using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace IsomerAce.Json;

/// <summary>
/// Writes objects as JSON: a <see cref="Target{TWriter, TName}"/> whose writer
/// is a <see cref="Utf8JsonWriter"/>. An object is a JSON object, a collection
/// an array, and the values are written as <see cref="JsonSerializer"/> writes
/// them, so that for the models it knows the text is the same.
/// </summary>
/// <remarks>
/// <para>
/// The source decides what is written and under which name: members of a
/// class, the columns of a reader or a table, the entries of a dictionary. The
/// naming policy changes the names of members and columns; the keys of a
/// dictionary are data and are written as they are, as <see cref="JsonSerializer"/>
/// writes them. A member with <c>[JsonPropertyName]</c> is written under exactly that
/// name, and one with <c>[JsonIgnore]</c> is left out.
/// </para>
/// <para>
/// An enum is its number, unless the target was made with names, and then its name
/// as <see cref="System.Text.Json.Serialization.JsonStringEnumConverter"/> writes it. A member that is null is
/// <c>null</c>, unless the target was made to leave it out; a null element of an
/// array and a null entry of a dictionary are always written. A <see cref="JsonElement"/>
/// is written as it is.
/// </para>
/// <para>
/// The encoder given to the constructor escapes names, and the values of the
/// forms that make a writer of their own (<see cref="Text{TSource}"/>,
/// <see cref="Utf8{TSource}"/> and those that take a stream or a buffer writer).
/// A writer a caller makes has the encoder of its own options: the names have
/// been encoded by the target's.
/// </para>
/// <para>
/// The class is not sealed: derive from it and register what the target does
/// not know with <c>Put</c> and <c>PutElement</c> in the constructor. Make one
/// instance and keep it; <see cref="Default"/> and <see cref="Web"/> are ready.
/// </para>
/// </remarks>
public class JsonTarget : Target<Utf8JsonWriter, JsonEncodedText>
{
    /// <summary>How much a writer holds before <c>WriteAllAsync</c> sends it to the stream.</summary>
    private const int FlushSize = 16 * 1024;

    private readonly JsonWriterOptions _options;
    private readonly JavaScriptEncoder? _encoder;

    /// <summary>Names as they are, numbers for enums, nulls written, the default encoder.</summary>
    public JsonTarget()
        : this(null)
    {
    }

    /// <summary>A target with the options of its own.</summary>
    /// <param name="naming">Changes each name of a member or a column before it is written; null leaves them as they are. The keys of a dictionary are not changed.</param>
    /// <param name="enumNames">True to write an enum as its name; false for its number.</param>
    /// <param name="omitNulls">True to leave out a member that is null; the null elements of an array and the null entries of a dictionary are still written.</param>
    /// <param name="encoder">What escapes names and values; null for <see cref="JavaScriptEncoder.Default"/>.</param>
    public JsonTarget(JsonNamingPolicy? naming, bool enumNames = false, bool omitNulls = false, JavaScriptEncoder? encoder = null)
        : base(Namer(naming, encoder), name => Encoded(name, encoder))
    {
        _options = new JsonWriterOptions { Encoder = encoder };
        _encoder = encoder;

        Numbers();
        Texts();
        Strings();

        if (enumNames)
        {
            Put(JsonEnums.Named);
            PutElement(JsonEnums.NamedElement);
        }

        PutNull(static (writer, name) => writer.WriteNull(name), members: !omitNulls);

        PutNullElement(static writer => writer.WriteNullValue());
        Item(static writer => writer.WriteStartObject(), static writer => writer.WriteEndObject());
        Nested(static (writer, name) => writer.WriteStartObject(name), static writer => writer.WriteEndObject());
        Collection(static (writer, name) => writer.WriteStartArray(name), static writer => writer.WriteEndArray());
        Items(static writer => writer.WriteStartArray(), static writer => writer.WriteEndArray());
    }

    /// <summary>The target with no options: names as they are, enums as numbers, nulls written.</summary>
    public static JsonTarget Default { get; } = new();

    /// <summary>The target with camel case names, as <see cref="JsonSerializerDefaults.Web"/> writes them.</summary>
    public static JsonTarget Web { get; } = new(JsonNamingPolicy.CamelCase);

    /// <summary>Writes one item as JSON text.</summary>
    /// <param name="item">The item to write: an object, a dictionary, a single value, a sequence.</param>
    /// <returns>The JSON.</returns>
    /// <exception cref="InvalidOperationException">A value has no put that takes it.</exception>
    /// <exception cref="ArgumentException">A number is NaN or infinite.</exception>
    public string Text<TSource>(TSource item)
    {
        JsonOutput output = JsonOutput.Rent();

        try
        {
            WriteTo(item, output);
            return output.Text();
        }
        finally
        {
            output.Return();
        }
    }

    /// <summary>Writes every item of a source that holds many as one JSON array, as text.</summary>
    /// <param name="items">The items: a sequence, a table, a reader.</param>
    /// <returns>The JSON.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The source is one item, or a value has no put that takes it.</exception>
    /// <exception cref="ArgumentException">A number is NaN or infinite.</exception>
    public string TextAll<TSource>(TSource items)
    {
        JsonOutput output = JsonOutput.Rent();

        try
        {
            WriteAllTo(items, output);
            return output.Text();
        }
        finally
        {
            output.Return();
        }
    }

    /// <summary>Writes one item as JSON in UTF-8.</summary>
    /// <param name="item">The item to write.</param>
    /// <returns>The JSON, in a new array.</returns>
    /// <exception cref="InvalidOperationException">A value has no put that takes it.</exception>
    /// <exception cref="ArgumentException">A number is NaN or infinite.</exception>
    public byte[] Utf8<TSource>(TSource item)
    {
        JsonOutput output = JsonOutput.Rent();

        try
        {
            WriteTo(item, output);
            return output.ToArray();
        }
        finally
        {
            output.Return();
        }
    }

    /// <summary>Writes every item of a source that holds many as one JSON array, in UTF-8.</summary>
    /// <param name="items">The items: a sequence, a table, a reader.</param>
    /// <returns>The JSON, in a new array.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The source is one item, or a value has no put that takes it.</exception>
    /// <exception cref="ArgumentException">A number is NaN or infinite.</exception>
    public byte[] Utf8All<TSource>(TSource items)
    {
        JsonOutput output = JsonOutput.Rent();

        try
        {
            WriteAllTo(items, output);
            return output.ToArray();
        }
        finally
        {
            output.Return();
        }
    }

    /// <summary>Writes one item as JSON in UTF-8 to a stream. The stream is not closed.</summary>
    /// <remarks>Completed buffers are sent as the item is written. Buffer space depends on the largest token, not the whole result.</remarks>
    /// <param name="item">The item to write.</param>
    /// <param name="utf8">Where the JSON goes.</param>
    /// <exception cref="ArgumentNullException"><paramref name="utf8"/> is null.</exception>
    /// <exception cref="InvalidOperationException">A value has no put that takes it.</exception>
    /// <exception cref="ArgumentException">A number is NaN or infinite.</exception>
    public void Write<TSource>(TSource item, Stream utf8)
    {
        ArgumentNullException.ThrowIfNull(utf8);

        using JsonStreamOutput output = new(utf8);
        try
        {
            WriteTo(item, output);
            output.Flush();
        }
        catch (Exception error)
        {
            output.RethrowIfWrapped(error);
            throw;
        }
    }

    /// <summary>Writes every item of a source that holds many as one JSON array in UTF-8 to a stream. The stream is not closed.</summary>
    /// <remarks>Completed buffers are sent while the source is read. Buffer space depends on the largest token, not the whole result.</remarks>
    /// <param name="items">The items: a sequence, a table, a reader.</param>
    /// <param name="utf8">Where the JSON goes.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> or <paramref name="utf8"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The source is one item, or a value has no put that takes it.</exception>
    /// <exception cref="ArgumentException">A number is NaN or infinite.</exception>
    public void WriteAll<TSource>(TSource items, Stream utf8)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(utf8);

        using JsonStreamOutput output = new(utf8);
        try
        {
            WriteAllTo(items, output);
            output.Flush();
        }
        catch (Exception error)
        {
            output.RethrowIfWrapped(error);
            throw;
        }
    }

    /// <summary>Writes one item as JSON in UTF-8 to a buffer writer.</summary>
    /// <param name="item">The item to write.</param>
    /// <param name="utf8">Where the JSON goes.</param>
    /// <exception cref="ArgumentNullException"><paramref name="utf8"/> is null.</exception>
    /// <exception cref="InvalidOperationException">A value has no put that takes it.</exception>
    /// <exception cref="ArgumentException">A number is NaN or infinite.</exception>
    public void Write<TSource>(TSource item, IBufferWriter<byte> utf8)
    {
        ArgumentNullException.ThrowIfNull(utf8);
        WriteTo(item, utf8);
    }

    /// <summary>Writes every item of a source that holds many as one JSON array in UTF-8 to a buffer writer.</summary>
    /// <param name="items">The items: a sequence, a table, a reader.</param>
    /// <param name="utf8">Where the JSON goes.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> or <paramref name="utf8"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The source is one item, or a value has no put that takes it.</exception>
    /// <exception cref="ArgumentException">A number is NaN or infinite.</exception>
    public void WriteAll<TSource>(TSource items, IBufferWriter<byte> utf8)
    {
        ArgumentNullException.ThrowIfNull(utf8);
        WriteAllTo(items, utf8);
    }

    /// <summary>
    /// Writes every remaining row of a reader to a stream as an array of
    /// objects. The rows are read without blocking, and what is written is sent
    /// on whenever it has grown to about 16 KB, so a large result needs memory
    /// for a part of it. An empty result is <c>[]</c>. The stream and the
    /// reader are not closed.
    /// </summary>
    /// <param name="reader">The reader, on its result before the first row.</param>
    /// <param name="utf8">Where the JSON goes.</param>
    /// <param name="cancellation">Stops the writing between rows.</param>
    /// <exception cref="ArgumentNullException"><paramref name="reader"/> or <paramref name="utf8"/> is null.</exception>
    /// <exception cref="OperationCanceledException">The writing was cancelled; what has been sent stays in the stream.</exception>
    /// <exception cref="InvalidOperationException">A value has no put that takes it.</exception>
    public async Task WriteAllAsync(DbDataReader reader, Stream utf8, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(utf8);

        Action<DbDataReader, Utf8JsonWriter> write = For(reader);
        Utf8JsonWriter writer = new(utf8, _options);

        try
        {
            writer.WriteStartArray();

            while (await reader.ReadAsync(cancellation).ConfigureAwait(false))
            {
                cancellation.ThrowIfCancellationRequested();
                write(reader, writer);

                if (writer.BytesPending >= FlushSize)
                {
                    await writer.FlushAsync(cancellation).ConfigureAwait(false);
                }
            }

            writer.WriteEndArray();
            await writer.FlushAsync(cancellation).ConfigureAwait(false);
        }
        catch
        {
            Abandon(writer);
            throw;
        }

        await writer.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Writes the items of an asynchronous sequence to a stream as an array, as
    /// <see cref="WriteAllAsync(DbDataReader, Stream, CancellationToken)"/> does
    /// for a reader: what is written is sent on whenever it has grown to about
    /// 16 KB. The method that writes an item is looked up with the first item
    /// (for a type that says what it holds, the item is not looked at), so an
    /// empty sequence is <c>[]</c> whatever its type. The stream is not closed.
    /// </summary>
    /// <typeparam name="T">The type of an item.</typeparam>
    /// <param name="items">The items, for example the objects of a query that is not buffered.</param>
    /// <param name="utf8">Where the JSON goes.</param>
    /// <param name="cancellation">Stops the writing between items.</param>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> or <paramref name="utf8"/> is null.</exception>
    /// <exception cref="OperationCanceledException">The writing was cancelled; what has been sent stays in the stream.</exception>
    /// <exception cref="InvalidOperationException">A value has no put that takes it.</exception>
    public async Task WriteAllAsync<T>(IAsyncEnumerable<T> items, Stream utf8, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(utf8);

        // A type that says what it holds is compiled now, so that one that cannot be written fails before anything is; any other waits for the first item.
        Action<T, Utf8JsonWriter>? write = TryFor(out Action<T, Utf8JsonWriter>? known) ? known : null;
        Utf8JsonWriter writer = new(utf8, _options);

        try
        {
            writer.WriteStartArray();

            await foreach (T item in items.WithCancellation(cancellation).ConfigureAwait(false))
            {
                cancellation.ThrowIfCancellationRequested();

                // An object is written as the class it is, so a sequence of them can hold items of any class.
                write ??= typeof(T) == typeof(object) ? For<T>() : For(item);
                write(item, writer);

                if (writer.BytesPending >= FlushSize)
                {
                    await writer.FlushAsync(cancellation).ConfigureAwait(false);
                }
            }

            writer.WriteEndArray();
            await writer.FlushAsync(cancellation).ConfigureAwait(false);
        }
        catch
        {
            Abandon(writer);
            throw;
        }

        await writer.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Whether the member is written: not one that <c>[JsonIgnore]</c> leaves out.</summary>
    protected override bool Includes(MemberInfo member) => !JsonAttributes.Ignored(member, reading: false);

    /// <summary>The name of the member: the one <c>[JsonPropertyName]</c> gives, exactly, else the name function's.</summary>
    protected override JsonEncodedText NameOf(MemberInfo member, string name)
        => JsonAttributes.Name(member) is { } exact ? Encoded(exact, _encoder) : base.NameOf(member, name);

    /// <summary>
    /// Lets go of a writer after a failure: what it still holds is dropped, not sent on, so that the
    /// failure that is thrown is the one that happened and not one of a stream that is gone.
    /// </summary>
    private static void Abandon(Utf8JsonWriter writer)
    {
        try
        {
            writer.Reset();
            writer.Dispose();
        }
        catch (Exception)
        {
            // Nothing is left to send; the failure being thrown is the one to keep.
        }
    }

    private static Func<string, JsonEncodedText> Namer(JsonNamingPolicy? naming, JavaScriptEncoder? encoder)
        => name => Encoded(naming?.ConvertName(name) ?? name, encoder);

    /// <summary>A name as JSON text. A lone surrogate, which a dictionary key can hold, is written as U+FFFD, as <see cref="JsonSerializer"/> does.</summary>
    private static JsonEncodedText Encoded(string name, JavaScriptEncoder? encoder)
    {
        try
        {
            return JsonEncodedText.Encode(name, encoder);
        }
        catch (ArgumentException)
        {
            return JsonEncodedText.Encode(WithoutLoneSurrogates(name), encoder);
        }
    }

    private static string WithoutLoneSurrogates(string text)
    {
        char[] characters = text.ToCharArray();

        for (int i = 0; i < characters.Length; i++)
        {
            if (char.IsHighSurrogate(characters[i]) && i + 1 < characters.Length && char.IsLowSurrogate(characters[i + 1]))
            {
                i++;
            }
            else if (char.IsSurrogate(characters[i]))
            {
                characters[i] = '\uFFFD';
            }
        }

        return new string(characters);
    }

    private void WriteTo<TSource>(TSource item, IBufferWriter<byte> utf8)
    {
        Utf8JsonWriter writer = new(utf8, _options);

        try
        {
            base.Write(item, writer);
            writer.Flush();
        }
        catch
        {
            Abandon(writer);
            throw;
        }

        writer.Dispose();
    }

    private void WriteAllTo<TSource>(TSource items, IBufferWriter<byte> utf8)
    {
        ArgumentNullException.ThrowIfNull(items);

        Utf8JsonWriter writer = new(utf8, _options);

        try
        {
            base.WriteAll(items, writer);
            writer.Flush();
        }
        catch
        {
            Abandon(writer);
            throw;
        }

        writer.Dispose();
    }

    /// <summary>The numbers, and what is a number in text, each named and as an element.</summary>
    private void Numbers()
    {
        Put<bool>(static (writer, name, value) => writer.WriteBoolean(name, value));
        Put<byte>(static (writer, name, value) => writer.WriteNumber(name, (int)value));
        Put<sbyte>(static (writer, name, value) => writer.WriteNumber(name, (int)value));
        Put<short>(static (writer, name, value) => writer.WriteNumber(name, (int)value));
        Put<ushort>(static (writer, name, value) => writer.WriteNumber(name, (int)value));
        Put<int>(static (writer, name, value) => writer.WriteNumber(name, value));
        Put<uint>(static (writer, name, value) => writer.WriteNumber(name, value));
        Put<long>(static (writer, name, value) => writer.WriteNumber(name, value));
        Put<ulong>(static (writer, name, value) => writer.WriteNumber(name, value));
        Put<float>(static (writer, name, value) => writer.WriteNumber(name, value));
        Put<double>(static (writer, name, value) => writer.WriteNumber(name, value));
        Put<decimal>(static (writer, name, value) => writer.WriteNumber(name, value));

        PutElement<bool>(static (writer, value) => writer.WriteBooleanValue(value));
        PutElement<byte>(static (writer, value) => writer.WriteNumberValue((int)value));
        PutElement<sbyte>(static (writer, value) => writer.WriteNumberValue((int)value));
        PutElement<short>(static (writer, value) => writer.WriteNumberValue((int)value));
        PutElement<ushort>(static (writer, value) => writer.WriteNumberValue((int)value));
        PutElement<int>(static (writer, value) => writer.WriteNumberValue(value));
        PutElement<uint>(static (writer, value) => writer.WriteNumberValue(value));
        PutElement<long>(static (writer, value) => writer.WriteNumberValue(value));
        PutElement<ulong>(static (writer, value) => writer.WriteNumberValue(value));
        PutElement<float>(static (writer, value) => writer.WriteNumberValue(value));
        PutElement<double>(static (writer, value) => writer.WriteNumberValue(value));
        PutElement<decimal>(static (writer, value) => writer.WriteNumberValue(value));

#if NET
        Put<Half>(static (writer, name, value) => WriteNumber(writer, name, value));
        Put<Int128>(static (writer, name, value) => WriteNumber(writer, name, value));
        Put<UInt128>(static (writer, name, value) => WriteNumber(writer, name, value));
        PutElement<Half>(static (writer, value) => WriteNumberValue(writer, value));
        PutElement<Int128>(static (writer, value) => WriteNumberValue(writer, value));
        PutElement<UInt128>(static (writer, value) => WriteNumberValue(writer, value));
#endif
    }

#if NET
    /// <summary>A number the writer has no method for, under a name: its digits in the invariant culture, as <see cref="JsonSerializer"/> writes it.</summary>
    private static void WriteNumber<T>(Utf8JsonWriter writer, JsonEncodedText name, T value)
        where T : struct, IFormattable
    {
        writer.WritePropertyName(name);
        WriteNumberValue(writer, value);
    }

    /// <summary>A number the writer has no method for: its digits in the invariant culture. A half that is NaN or infinite fails as a float does.</summary>
    private static void WriteNumberValue<T>(Utf8JsonWriter writer, T value)
        where T : struct, IFormattable
    {
        if (value is Half half && !Half.IsFinite(half))
        {
            writer.WriteNumberValue((double)half);
            return;
        }

        writer.WriteRawValue(value.ToString(null, CultureInfo.InvariantCulture), skipInputValidation: true);
    }
#endif

    /// <summary>The values that are JSON strings in the form <see cref="JsonSerializer"/> gives them, and a <see cref="JsonElement"/> as it is.</summary>
    private void Texts()
    {
        Put<Guid>(static (writer, name, value) => writer.WriteString(name, value));
        Put<DateTime>(static (writer, name, value) => writer.WriteString(name, value));
        Put<DateTimeOffset>(static (writer, name, value) => writer.WriteString(name, value));
        Put<TimeSpan>(static (writer, name, value) => writer.WriteString(name, Duration(value)));
        Put<byte[]>(static (writer, name, value) => writer.WriteBase64String(name, value));
        Put<char>(static (writer, name, value) => writer.WriteString(name, value.ToString()));
        Put<Uri>(static (writer, name, value) => writer.WriteString(name, value.OriginalString));
        Put<Version>(static (writer, name, value) => writer.WriteString(name, value.ToString()));
        Put<JsonElement>(static (writer, name, value) =>
        {
            writer.WritePropertyName(name);
            value.WriteTo(writer);
        });

        PutElement<Guid>(static (writer, value) => writer.WriteStringValue(value));
        PutElement<DateTime>(static (writer, value) => writer.WriteStringValue(value));
        PutElement<DateTimeOffset>(static (writer, value) => writer.WriteStringValue(value));
        PutElement<TimeSpan>(static (writer, value) => writer.WriteStringValue(Duration(value)));
        PutElement<byte[]>(static (writer, value) => writer.WriteBase64StringValue(value));
        PutElement<char>(static (writer, value) => writer.WriteStringValue(value.ToString()));
        PutElement<Uri>(static (writer, value) => writer.WriteStringValue(value.OriginalString));
        PutElement<Version>(static (writer, value) => writer.WriteStringValue(value.ToString()));
        PutElement<JsonElement>(static (writer, value) => value.WriteTo(writer));

#if NET
        Put<DateOnly>(static (writer, name, value) => writer.WriteString(name, value.ToString("yyyy'-'MM'-'dd", CultureInfo.InvariantCulture)));
        Put<TimeOnly>(static (writer, name, value) => writer.WriteString(name, Duration(value.ToTimeSpan())));
        PutElement<DateOnly>(static (writer, value) => writer.WriteStringValue(value.ToString("yyyy'-'MM'-'dd", CultureInfo.InvariantCulture)));
        PutElement<TimeOnly>(static (writer, value) => writer.WriteStringValue(Duration(value.ToTimeSpan())));
#endif
    }

    private void Strings()
    {
        Put<string>(static (writer, name, value) => writer.WriteString(name, value));
        PutElement<string>(static (writer, value) => writer.WriteStringValue(value));
    }

    /// <summary>A duration as <see cref="JsonSerializer"/> writes it: the constant format, <c>[-][d.]hh:mm:ss[.fffffff]</c>.</summary>
    private static string Duration(TimeSpan value) => value.ToString("c", CultureInfo.InvariantCulture);
}

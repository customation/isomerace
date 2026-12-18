using System.Data.Common;
using System.Text.Json;

namespace IsomerAce.Json;

/// <summary>
/// JSON in one line: reading through <see cref="JsonSource.Default"/> and writing
/// through <see cref="JsonTarget.Default"/>. Each method is the one of the same
/// name on that source or target.
/// </summary>
public static class Json
{
    /// <inheritdoc cref="JsonSource.Read{T}(string)"/>
    public static T? Read<T>(string json) => JsonSource.Default.Read<T>(json);

    /// <inheritdoc cref="JsonSource.Read{T}(ReadOnlySpan{byte})"/>
    public static T? Read<T>(ReadOnlySpan<byte> utf8) => JsonSource.Default.Read<T>(utf8);

    /// <inheritdoc cref="JsonSource.Read{T}(Stream)"/>
    public static T? Read<T>(Stream utf8) => JsonSource.Default.Read<T>(utf8);

    /// <inheritdoc cref="JsonSource.ReadAll{T}(string)"/>
    public static List<T> ReadAll<T>(string json) => JsonSource.Default.ReadAll<T>(json);

    /// <inheritdoc cref="JsonSource.ReadAll{T}(ReadOnlySpan{byte})"/>
    public static List<T> ReadAll<T>(ReadOnlySpan<byte> utf8) => JsonSource.Default.ReadAll<T>(utf8);

    /// <inheritdoc cref="JsonSource.ReadAll{T}(Stream)"/>
    public static IEnumerable<T> ReadAll<T>(Stream utf8) => JsonSource.Default.ReadAll<T>(utf8);

    /// <inheritdoc cref="JsonSource.ReadAllAsync{T}(Stream, CancellationToken)"/>
    public static IAsyncEnumerable<T> ReadAllAsync<T>(Stream utf8, CancellationToken cancellation = default)
        => JsonSource.Default.ReadAllAsync<T>(utf8, cancellation);

    /// <inheritdoc cref="JsonTarget.Text{TSource}(TSource)"/>
    public static string Text<TSource>(TSource item) => JsonTarget.Default.Text(item);

    /// <inheritdoc cref="JsonTarget.TextAll{TSource}(TSource)"/>
    public static string TextAll<TSource>(TSource items) => JsonTarget.Default.TextAll(items);

    /// <inheritdoc cref="JsonTarget.Utf8{TSource}(TSource)"/>
    public static byte[] Utf8<TSource>(TSource item) => JsonTarget.Default.Utf8(item);

    /// <inheritdoc cref="JsonTarget.Utf8All{TSource}(TSource)"/>
    public static byte[] Utf8All<TSource>(TSource items) => JsonTarget.Default.Utf8All(items);

    /// <inheritdoc cref="JsonTarget.Write{TSource}(TSource, Stream)"/>
    public static void Write<TSource>(TSource item, Stream utf8) => JsonTarget.Default.Write(item, utf8);

    /// <inheritdoc cref="JsonTarget.WriteAll{TSource}(TSource, Stream)"/>
    public static void WriteAll<TSource>(TSource items, Stream utf8) => JsonTarget.Default.WriteAll(items, utf8);

    /// <inheritdoc cref="JsonTarget.WriteAllAsync(DbDataReader, Stream, CancellationToken)"/>
    public static Task WriteAllAsync(DbDataReader reader, Stream utf8, CancellationToken cancellation = default)
        => JsonTarget.Default.WriteAllAsync(reader, utf8, cancellation);

    /// <inheritdoc cref="JsonTarget.WriteAllAsync{T}(IAsyncEnumerable{T}, Stream, CancellationToken)"/>
    public static Task WriteAllAsync<T>(IAsyncEnumerable<T> items, Stream utf8, CancellationToken cancellation = default)
        => JsonTarget.Default.WriteAllAsync(items, utf8, cancellation);
}

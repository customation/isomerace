#if NETSTANDARD2_0
using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;

namespace IsomerAce;

/// <summary>
/// The members of <see cref="Stream"/> and <see cref="Encoding"/> that work on
/// spans, memory and async disposal, which this runtime does not have. Each
/// does what the newer member does, through the array members it has.
/// </summary>
internal static class StreamMembers
{
    extension(Stream stream)
    {
        /// <summary>Reads until <paramref name="minimumBytes"/> are in the buffer or the stream ends.</summary>
        public int ReadAtLeast(Span<byte> buffer, int minimumBytes, bool throwOnEndOfStream = true)
        {
            if (minimumBytes < 0 || minimumBytes > buffer.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(minimumBytes));
            }

            byte[] rented = ArrayPool<byte>.Shared.Rent(buffer.Length);
            try
            {
                int total = 0;
                while (total < minimumBytes)
                {
                    int read = stream.Read(rented, total, buffer.Length - total);
                    if (read == 0)
                    {
                        if (throwOnEndOfStream)
                        {
                            throw new EndOfStreamException();
                        }

                        break;
                    }

                    total += read;
                }

                rented.AsSpan(0, total).CopyTo(buffer);
                return total;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }

        /// <summary>As <see cref="ReadAtLeast"/>, without blocking.</summary>
        public async ValueTask<int> ReadAtLeastAsync(Memory<byte> buffer, int minimumBytes, bool throwOnEndOfStream = true,
            CancellationToken cancellationToken = default)
        {
            if (minimumBytes < 0 || minimumBytes > buffer.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(minimumBytes));
            }

            int total = 0;
            while (total < minimumBytes)
            {
                int read = await stream.ReadAsync(buffer[total..], cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    if (throwOnEndOfStream)
                    {
                        throw new EndOfStreamException();
                    }

                    break;
                }

                total += read;
            }

            return total;
        }

        /// <summary>Reads into memory. Memory that is part of an array is read into the array itself.</summary>
        public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (MemoryMarshal.TryGetArray(buffer, out ArraySegment<byte> segment))
            {
                return new ValueTask<int>(stream.ReadAsync(segment.Array!, segment.Offset, segment.Count, cancellationToken));
            }

            return ReadThroughArray(stream, buffer, cancellationToken);
        }

        /// <summary>Writes from memory. Memory that is part of an array is written from the array itself.</summary>
        public ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!MemoryMarshal.TryGetArray(buffer, out ArraySegment<byte> segment))
            {
                segment = new ArraySegment<byte>(buffer.ToArray());
            }

            return new ValueTask(stream.WriteAsync(segment.Array!, segment.Offset, segment.Count, cancellationToken));
        }

        /// <summary>Disposes the stream. This runtime has no asynchronous disposal, so it blocks.</summary>
        public ValueTask DisposeAsync()
        {
            stream.Dispose();
            return default;
        }
    }

    extension(Encoding)
    {
        /// <summary>A read-only stream that reads <paramref name="stream"/> as <paramref name="innerStreamEncoding"/> and gives its text as <paramref name="outerStreamEncoding"/>.</summary>
        public static Stream CreateTranscodingStream(Stream stream, Encoding innerStreamEncoding, Encoding outerStreamEncoding,
            bool leaveOpen = false)
        {
            ArgumentNullException.ThrowIfNull(stream);
            ArgumentNullException.ThrowIfNull(innerStreamEncoding);
            ArgumentNullException.ThrowIfNull(outerStreamEncoding);
            return new TranscodingStream(stream, innerStreamEncoding, outerStreamEncoding, leaveOpen);
        }
    }

    private static async ValueTask<int> ReadThroughArray(Stream stream, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        byte[] rented = ArrayPool<byte>.Shared.Rent(buffer.Length);
        try
        {
            int read = await stream.ReadAsync(rented, 0, buffer.Length, cancellationToken).ConfigureAwait(false);
            rented.AsSpan(0, read).CopyTo(buffer.Span);
            return read;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }
}
#endif

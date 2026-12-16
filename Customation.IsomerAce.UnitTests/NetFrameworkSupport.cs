#if NETFRAMEWORK
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace System.Diagnostics.CodeAnalysis
{
    /// <summary>Allows null as an input to a parameter or property whose type does not.</summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.Property, Inherited = false)]
    internal sealed class AllowNullAttribute : Attribute
    {
    }
}

namespace System.Buffers
{
    /// <summary>Fills a span from a state value.</summary>
    internal delegate void SpanAction<T, in TArg>(Span<T> span, TArg arg);
}

namespace Customation.IsomerAce.UnitTests
{
    using System.Buffers;

    /// <summary>
    /// Members of the framework that the tests call and .NET Framework lacks.
    /// The library's own stand-ins, compiled in beside this file, cover the rest.
    /// </summary>
    internal static class NetFrameworkSupport
    {
        extension(CancellationTokenSource source)
        {
            public Task CancelAsync()
            {
                source.Cancel();
                return Task.CompletedTask;
            }
        }

        extension(Task task)
        {
            public bool IsCompletedSuccessfully => task.Status == TaskStatus.RanToCompletion;
        }

        extension(Random random)
        {
            public void Shuffle<T>(T[] values)
            {
                for (int i = values.Length - 1; i > 0; i--)
                {
                    int j = random.Next(i + 1);
                    (values[i], values[j]) = (values[j], values[i]);
                }
            }
        }

        extension(StringBuilder builder)
        {
            public StringBuilder Append(IFormatProvider? provider, FormattableString value)
                => builder.Append(value.ToString(provider));

            public StringBuilder AppendJoin(string separator, IEnumerable<string> values)
                => builder.Append(string.Join(separator, values));

            public StringBuilder AppendJoin(char separator, IEnumerable<string> values)
                => builder.Append(string.Join(separator.ToString(), values));
        }

        extension(Encoding)
        {
            public static Encoding Latin1 => Encoding.GetEncoding("iso-8859-1");
        }

        extension(File)
        {
            public static async Task WriteAllTextAsync(string path, string contents, Encoding encoding)
            {
                byte[] bytes = encoding.GetPreamble().Concat(encoding.GetBytes(contents)).ToArray();
                using FileStream stream = new(path, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true);
                await stream.WriteAsync(bytes, 0, bytes.Length);
            }
        }

        extension(BitConverter)
        {
            public static int SingleToInt32Bits(float value) => BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
        }

        extension<T>(IEnumerable<T> source)
        {
            public IOrderedEnumerable<T> Order() => source.OrderBy(static value => value);
        }

        extension(string)
        {
            public static unsafe string Create<TState>(int length, TState state, SpanAction<char, TState> action)
            {
                string text = new('\0', length);
                fixed (char* start = text)
                {
                    action(new Span<char>(start, length), state);
                }

                return text;
            }
        }
    }
}
#endif

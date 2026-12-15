using System.Text.Json;

namespace Customation.IsomerAce.Benchmarks;

/// <summary>
/// Run from each benchmark's setup: every library must produce what the
/// hand-written code produces, or the comparison of their times means nothing.
/// </summary>
internal static class Check
{
    public static void Same(object? expected, params (string Library, object? Actual)[] results)
    {
        string want = Describe(expected);

        foreach ((string library, object? actual) in results)
        {
            string got = Describe(actual);
            if (got != want)
            {
                throw new InvalidOperationException($"{library} gives a different result.\nExpected: {Shorten(want)}\nActual:   {Shorten(got)}");
            }
        }
    }

    /// <summary>The value as JSON; elements of a list by their own class, with its name.</summary>
    private static string Describe(object? value)
        => value is System.Collections.IEnumerable items and not string
            ? string.Join("\n", items.Cast<object?>().Select(Describe))
            : $"{value?.GetType().Name} {JsonSerializer.Serialize(value, value?.GetType() ?? typeof(object))}";

    private static string Shorten(string text) => text.Length <= 600 ? text : text[..600] + "...";
}

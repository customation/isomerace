#if NETSTANDARD2_0
using System.Linq.Expressions;
using System.Reflection;

namespace System.Runtime.InteropServices;

/// <summary>
/// A view of the items of a list as a span. The list keeps its items in an
/// array of its own, which this runtime has no public way to reach: the array
/// is read from the list's private field. If a list class has no such field,
/// the span covers a copy.
/// </summary>
internal static class CollectionsMarshal
{
    public static Span<T> AsSpan<T>(List<T>? list)
    {
        if (list is null)
        {
            return default;
        }

        Func<List<T>, T[]>? items = ListItems<T>.Read;
        return items is null ? new Span<T>(list.ToArray()) : new Span<T>(items(list), 0, list.Count);
    }

    private static class ListItems<T>
    {
        public static readonly Func<List<T>, T[]>? Read = Create();

        private static Func<List<T>, T[]>? Create()
        {
            FieldInfo? field = typeof(List<T>).GetField("_items", BindingFlags.Instance | BindingFlags.NonPublic);
            if (field is null || field.FieldType != typeof(T[]))
            {
                return null;
            }

            ParameterExpression list = Expression.Parameter(typeof(List<T>));
            return Expression.Lambda<Func<List<T>, T[]>>(Expression.Field(list, field), list).Compile();
        }
    }
}
#endif

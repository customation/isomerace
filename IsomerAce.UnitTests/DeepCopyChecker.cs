using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace IsomerAce.UnitTests;

/// <summary>
/// Walks an original and its deep copy together by reflection, field by field, and asserts that the
/// copy is exact: the same classes, equal values, the same sharing (two paths to one original are two
/// paths to one copy), and no object common to both graphs unless a rule passes it on. It walks on a
/// list of its own, so a graph of any depth is checked.
/// </summary>
internal static class DeepCopyChecker
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static readonly Type[] PassedKinds =
    [
        typeof(Delegate), typeof(MemberInfo), typeof(Assembly), typeof(Module), typeof(ParameterInfo), typeof(Task),
        typeof(CancellationTokenSource), typeof(CultureInfo), typeof(Encoding), typeof(StringComparer), typeof(DBNull),
        typeof(Missing), typeof(AppDomain), typeof(System.Threading.Timer),
    ];

    private static readonly Type[] PassedDefinitions =
        [typeof(EqualityComparer<>), typeof(Comparer<>), typeof(AsyncLocal<>), typeof(ConditionalWeakTable<,>)];

    /// <summary>The number of objects of the original that the last check walked.</summary>
    [ThreadStatic]
    public static int Walked;

    /// <summary>Checks that <paramref name="copy"/> is an exact deep copy of <paramref name="original"/>.</summary>
    /// <param name="original">The graph copied.</param>
    /// <param name="copy">Its copy.</param>
    /// <param name="shared">Objects that a test passes on with <c>Mapper.ShareOnCopy</c>, besides the built-in rules.</param>
    public static void Check(object? original, object? copy, Func<object, bool>? shared = null)
    {
        Dictionary<object, object> copies = new(Identity.Instance);
        Dictionary<object, object> originals = new(Identity.Instance);
        HashSet<object> passed = new(Identity.Instance);
        Stack<(object? Original, object? Copy, string Path, bool Value)> work = new();
        work.Push((original, copy, "root", false));
        int walked = 0;

        while (work.Count > 0)
        {
            (object? from, object? to, string path, bool value) = work.Pop();

            if (from is null || to is null)
            {
                Assert.True(from is null && to is null, $"{path}: one is null, the other is {from ?? to}");
                continue;
            }

            Assert.True(from.GetType() == to.GetType(), $"{path}: {from.GetType()} was copied as {to.GetType()}");
            Type type = from.GetType();

            if (value)
            {
                // A struct read out of a field: compared by its fields, never by identity.
                CompareFields(from, to, path, work);
                continue;
            }

            if (IsPassed(from, shared))
            {
                Assert.True(ReferenceEquals(from, to), $"{path}: a {type} is passed on, and was copied");
                passed.Add(from);
                continue;
            }

            Assert.False(ReferenceEquals(from, to), $"{path}: a {type} is shared by the original and the copy");

            if (copies.TryGetValue(from, out object? known))
            {
                Assert.True(ReferenceEquals(known, to), $"{path}: one original has two copies");
                continue;
            }

            Assert.False(originals.ContainsKey(to), $"{path}: two originals have one copy");
            copies.Add(from, to);
            originals.Add(to, from);
            walked++;

            if (from is Array array)
            {
                CompareArrays(array, (Array)to, path, work);
            }
            else if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>))
            {
                CompareEntries(from, to, path, work, keyed: true);
            }
            else if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(HashSet<>))
            {
                CompareEntries(from, to, path, work, keyed: false);
            }
            else
            {
                CompareFields(from, to, path, work);
            }
        }

        foreach (object made in originals.Keys)
        {
            Assert.False(copies.ContainsKey(made) && !passed.Contains(made), $"A {made.GetType()} is in the original and in the copy");
        }

        foreach (object source in copies.Keys)
        {
            Assert.False(originals.ContainsKey(source), $"A {source.GetType()} of the original is in the copy");
        }

        Walked = walked;
    }

    /// <summary>Whether an object is passed on by the rules: the built-in ones, or the test's own.</summary>
    public static bool IsPassed(object item, Func<object, bool>? shared = null)
    {
        Type type = item.GetType();

        if (shared?.Invoke(item) == true || item is string || type.IsCOMObject)
        {
            return true;
        }

        if (type.IsValueType)
        {
            return !HasReferences(type);
        }

        if (PassedKinds.Any(kind => kind.IsAssignableFrom(type)) || type.FullName == "System.Threading.Lock")
        {
            return true;
        }

        for (Type? current = type; current != null; current = current.BaseType)
        {
            if (current.IsGenericType && PassedDefinitions.Contains(current.GetGenericTypeDefinition()))
            {
                return true;
            }
        }

        return type.GetMethod("Finalize", BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null)?.DeclaringType
            is { } declared && declared != typeof(object);
    }

    private static bool HasReferences(Type value)
        => AllFields(value).Any(field => !field.FieldType.IsPointer
            && (!field.FieldType.IsValueType || (!field.FieldType.IsPrimitive && !field.FieldType.IsEnum && HasReferences(field.FieldType))));

    private static IEnumerable<FieldInfo> AllFields(Type type)
    {
        for (Type? current = type; current != null && current != typeof(object) && current != typeof(ValueType); current = current.BaseType)
        {
            foreach (FieldInfo field in current.GetFields(Fields))
            {
                yield return field;
            }
        }
    }

    private static void CompareFields(object from, object to, string path, Stack<(object?, object?, string, bool)> work)
    {
        foreach (FieldInfo field in AllFields(from.GetType()))
        {
            Slot(field.FieldType, field.GetValue(from), field.GetValue(to), Join(path, "." + field.Name), work);
        }
    }

    private static void Slot(Type declared, object? from, object? to, string path, Stack<(object?, object?, string, bool)> work)
    {
        if (declared.IsPointer)
        {
            Assert.True(from is Pointer && to is Pointer, $"{path}: a pointer");
            return;
        }

        if (declared.IsValueType)
        {
            if (from is null || to is null)
            {
                // A nullable without a value.
                Assert.True(from is null && to is null, $"{path}: one nullable has a value, the other has none");
                return;
            }

            if (!HasReferences(from.GetType()))
            {
                Assert.True(from.Equals(to), $"{path}: {from} was copied as {to}");
                return;
            }

            work.Push((from, to, path, true));
            return;
        }

        work.Push((from, to, path, false));
    }

    private static void CompareArrays(Array from, Array to, string path, Stack<(object?, object?, string, bool)> work)
    {
        Assert.Equal(from.Rank, to.Rank);

        for (int dimension = 0; dimension < from.Rank; dimension++)
        {
            Assert.Equal(from.GetLowerBound(dimension), to.GetLowerBound(dimension));
            Assert.Equal(from.GetLength(dimension), to.GetLength(dimension));
        }

        Type element = from.GetType().GetElementType()!;
        int[] index = new int[from.Rank];

        for (int dimension = 0; dimension < from.Rank; dimension++)
        {
            index[dimension] = from.GetLowerBound(dimension);
        }

        for (long i = 0; i < from.LongLength; i++)
        {
            Slot(element, from.GetValue(index), to.GetValue(index), Join(path, $"[{string.Join(",", index)}]"), work);

            for (int dimension = from.Rank - 1; dimension >= 0; dimension--)
            {
                if (++index[dimension] <= from.GetUpperBound(dimension))
                {
                    break;
                }

                index[dimension] = from.GetLowerBound(dimension);
            }
        }
    }

    private static void CompareEntries(object from, object to, string path, Stack<(object?, object?, string, bool)> work, bool keyed)
    {
        Type type = from.GetType();
        Type[] arguments = type.GenericTypeArguments;
        PropertyInfo comparer = type.GetProperty("Comparer")!;
        Slot(comparer.PropertyType, comparer.GetValue(from), comparer.GetValue(to), Join(path, ".Comparer"), work);

        List<object?> fromItems = [.. ((IEnumerable)from).Cast<object?>()];
        List<object?> toItems = [.. ((IEnumerable)to).Cast<object?>()];
        Assert.Equal(fromItems.Count, toItems.Count);

        for (int i = 0; i < fromItems.Count; i++)
        {
            if (keyed)
            {
                Type entry = fromItems[i]!.GetType();
                PropertyInfo key = entry.GetProperty("Key")!;
                PropertyInfo value = entry.GetProperty("Value")!;
                Slot(arguments[0], key.GetValue(fromItems[i]), key.GetValue(toItems[i]), Join(path, $".key{i}"), work);
                Slot(arguments[1], value.GetValue(fromItems[i]), value.GetValue(toItems[i]), Join(path, $".value{i}"), work);
            }
            else
            {
                Slot(arguments[0], fromItems[i], toItems[i], Join(path, $".item{i}"), work);
            }
        }
    }

    /// <summary>A path for the messages, cut to its end so that a deep graph does not make long texts.</summary>
    private static string Join(string path, string step)
        => path.Length > 160 ? "..." + path.Substring(path.Length - 120) + step : path + step;

    /// <summary>Compares objects by reference, as the copy does.</summary>
    private sealed class Identity : IEqualityComparer<object>
    {
        public static readonly Identity Instance = new();

        public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);

        public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
    }
}

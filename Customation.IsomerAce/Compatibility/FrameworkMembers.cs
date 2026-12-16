#if NETSTANDARD2_0
using System.Reflection;
using System.Reflection.Emit;

namespace Customation.IsomerAce;

/// <summary>
/// Members of the framework's own types that newer runtimes have and this one
/// lacks, so that the code calls them as it does there.
/// </summary>
internal static class FrameworkMembers
{
    extension(Math)
    {
        public static int Clamp(int value, int min, int max)
        {
            if (min > max)
            {
                throw new ArgumentException($"{min} cannot be greater than {max}.");
            }

            return value < min ? min : value > max ? max : value;
        }

        public static long Clamp(long value, long min, long max)
        {
            if (min > max)
            {
                throw new ArgumentException($"{min} cannot be greater than {max}.");
            }

            return value < min ? min : value > max ? max : value;
        }
    }

    extension(Array)
    {
        /// <summary>The most elements an array can have.</summary>
        public static int MaxLength => 0x7FFFFFC7;

        public static void Fill<T>(T[] array, T value)
        {
            ArgumentNullException.ThrowIfNull(array);
            for (int i = 0; i < array.Length; i++)
            {
                array[i] = value;
            }
        }
    }

    extension(ValueTask)
    {
        public static ValueTask CompletedTask => default;
    }

    extension(Enum)
    {
        public static TEnum Parse<TEnum>(string value, bool ignoreCase)
            where TEnum : struct, Enum
            => (TEnum)Enum.Parse(typeof(TEnum), value, ignoreCase);
    }

    extension(Type type)
    {
        public bool IsAssignableTo(Type? targetType) => targetType != null && targetType.IsAssignableFrom(type);

        public MethodInfo? GetMethod(string name, BindingFlags bindingAttr, Type[] types)
            => type.GetMethod(name, bindingAttr, null, types, null);
    }

    extension(MethodInfo method)
    {
        public T CreateDelegate<T>()
            where T : Delegate
            => (T)method.CreateDelegate(typeof(T));

        public T CreateDelegate<T>(object? target)
            where T : Delegate
            => (T)method.CreateDelegate(typeof(T), target);
    }
}
#endif

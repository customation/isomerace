using System.Collections;
using System.Text.Json;

namespace IsomerAce.Json;

/// <summary>
/// The elements of a JSON array, as a sequence the engine builds a list, an array or a set from without
/// an allocation: <c>foreach</c> takes it, and the engine reads the count from it to size the collection.
/// </summary>
internal readonly struct JsonArrayItems
{
    private readonly JsonElement _array;

    /// <summary>The elements of <paramref name="array"/>.</summary>
    /// <exception cref="InvalidOperationException"><paramref name="array"/> is not a JSON array.</exception>
    public JsonArrayItems(JsonElement array)
    {
        if (array.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException($"A JSON array is wanted, and this is a JSON {JsonReads.KindName(array.ValueKind)}.");
        }

        _array = array;
    }

    /// <summary>The number of elements.</summary>
    public int Count => _array.GetArrayLength();

    /// <summary>The elements, in the order of the array.</summary>
    public JsonElement.ArrayEnumerator GetEnumerator() => _array.EnumerateArray();
}

/// <summary>
/// The properties of a JSON object, as a sequence of entries (the name as it is written, and the value) the engine
/// builds a dictionary from without an allocation.
/// </summary>
internal readonly struct JsonObjectEntries
{
    private readonly JsonElement _object;

    /// <summary>The properties of <paramref name="element"/>.</summary>
    /// <exception cref="InvalidOperationException"><paramref name="element"/> is not a JSON object.</exception>
    public JsonObjectEntries(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException($"A JSON object is wanted, and this is a JSON {JsonReads.KindName(element.ValueKind)}.");
        }

        _object = element;
    }

    /// <summary>The properties, in the order of the object.</summary>
    public PropertyEntries GetEnumerator() => new(_object.EnumerateObject());

    /// <summary>The enumerator over the properties of an object, as entries.</summary>
    internal struct PropertyEntries : IEnumerator<KeyValuePair<string, JsonElement>>
    {
        private JsonElement.ObjectEnumerator _properties;

        /// <summary>Starts before the first property of <paramref name="properties"/>.</summary>
        public PropertyEntries(JsonElement.ObjectEnumerator properties) => _properties = properties;

        /// <summary>The property the enumerator is at.</summary>
        public readonly KeyValuePair<string, JsonElement> Current
        {
            get
            {
                JsonProperty property = _properties.Current;
                return new(property.Name, property.Value);
            }
        }

        readonly object IEnumerator.Current => Current;

        /// <summary>Moves to the next property.</summary>
        public bool MoveNext() => _properties.MoveNext();

        /// <summary>Starts again before the first property.</summary>
        public void Reset() => _properties.Reset();

        /// <summary>Nothing is held that needs to be given back.</summary>
        public readonly void Dispose()
        {
        }
    }
}

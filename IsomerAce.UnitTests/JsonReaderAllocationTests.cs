#if NET
using System.Text;
using System.Text.Json;
using IsomerAce.Json;

namespace IsomerAce.UnitTests;

// Declared here, inside the namespace: the namespace IsomerAce.Json would otherwise be what the name means.
using Json = IsomerAce.Json.Json;

/// <summary>What reading JSON from the reader allocates: the objects, the strings and the lists, and nothing for each member or call.</summary>
public sealed class JsonReaderAllocationTests
{
    public sealed class Entry
    {
        public int Id { get; set; }

        public string? Name { get; set; }

        public double Score { get; set; }

        public bool Flag { get; set; }

        public List<int>? Marks { get; set; }

        public Entry? Inner { get; set; }
    }

    private static byte[] Document(int count)
    {
        StringBuilder text = new("[");

        for (int i = 0; i < count; i++)
        {
            text.Append(i > 0 ? "," : "");
            string flag = i % 2 == 0 ? "true" : "false";
            text.Append("{\"id\":" + i + ",\"name\":\"name " + i + "\",\"score\":" + i + ".5,\"flag\":" + flag);
            text.Append(",\"unknown\":[1,2,{\"a\":null}],\"marks\":[1,2,3],\"inner\":{\"id\":" + i + ",\"name\":\"inner\",\"marks\":[]}}");
        }

        return Encoding.UTF8.GetBytes(text.Append(']').ToString());
    }

    /// <summary>The same objects, strings and lists as <see cref="Entry"/> is read into, made by code written for the one document, and nothing else.</summary>
    private static List<Entry> ByHand(ReadOnlySpan<byte> utf8)
    {
        Utf8JsonReader reader = new(utf8);
        List<Entry> all = [];
        reader.Read();

        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            all.Add(Object(ref reader));
        }

        return all;
    }

    private static Entry Object(ref Utf8JsonReader reader)
    {
        Entry entry = new();

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string name = reader.GetString()!;
            reader.Read();

            switch (name)
            {
                case "id":
                    entry.Id = reader.GetInt32();
                    break;
                case "name":
                    entry.Name = reader.GetString();
                    break;
                case "score":
                    entry.Score = reader.GetDouble();
                    break;
                case "flag":
                    entry.Flag = reader.GetBoolean();
                    break;
                case "marks":
                    List<int> marks = [];

                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        marks.Add(reader.GetInt32());
                    }

                    entry.Marks = marks;
                    break;
                case "inner":
                    entry.Inner = Object(ref reader);
                    break;
                default:
                    reader.Skip();
                    break;
            }
        }

        return entry;
    }

    /// <summary>
    /// What one call of the action allocates on this thread: its smallest count over several calls, made after calls that
    /// compile every method it uses and fill the pools it rents from. The runtime's count of the bytes of a thread sometimes
    /// holds more than the call made, a few kilobytes at most, when other tests run on other threads; it never holds
    /// less, so the smallest of the counts is what the call allocates.
    /// </summary>
    private static long Allocated(Action action)
    {
        for (int i = 0; i < 5; i++)
        {
            action();
        }

        long smallest = long.MaxValue;

        for (int i = 0; i < 25; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            action();
            smallest = Math.Min(smallest, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return smallest;
    }

    [Fact]
    public void ReadingTheSameListTwiceAllocatesOnlyWhatTheObjectsAreMadeOf()
    {
        byte[] utf8 = Document(300);
        string text = Encoding.UTF8.GetString(utf8);

        long expected = Allocated(() => _ = ByHand(utf8));
        long bytes = Allocated(() => _ = JsonSource.Default.ReadAll<Entry>(utf8));
        long again = Allocated(() => _ = JsonSource.Default.ReadAll<Entry>(utf8));
        long fromText = Allocated(() => _ = Mapper<Entry>.MapAll(Json.From(text)));

        // The code written for the document makes a string of each name it meets, which the reader does not: it allocates more, never less than the objects, strings and lists.
        Assert.True(bytes <= expected, $"bytes: {bytes}, by hand: {expected}");
        Assert.Equal(bytes, again);

        // A string is made into UTF-8 in a buffer of the pool, which is not allocated again once it has been used.
        Assert.Equal(bytes, fromText);
    }

    [Fact]
    public void ReadingASingleObjectAllocatesNothingForTheMembersItDoesNotKeep()
    {
        byte[] small = Encoding.UTF8.GetBytes("""{"id":1,"name":"a","score":1.5,"flag":true}""");
        byte[] larger = Encoding.UTF8.GetBytes("""{"id":1,"name":"a","score":1.5,"flag":true,"unknown":[1,2,{"a":[null,"text",{"b":1}]}],"other":"a long text that is passed over","third":123456789}""");

        long first = Allocated(() => _ = JsonSource.Default.Read<Entry>(small));
        long second = Allocated(() => _ = JsonSource.Default.Read<Entry>(larger));

        Assert.Equal(first, second);
    }

    [Fact]
    public void ReadingAStreamOfElementsAllocatesNoDocumentForEachElement()
    {
        byte[] utf8 = Document(300);
        long once = Allocated(() => _ = Mapper<Entry>.Stream(Json.From(new MemoryStream(utf8))).ToList());
        long twice = Allocated(() => _ = Mapper<Entry>.Stream(Json.From(new MemoryStream(utf8))).ToList());

        long expected = Allocated(() => _ = ByHand(utf8));

        Assert.Equal(once, twice);

        // The stream, the enumerator, the buffer on the first use and the list's growth are all there is besides what the objects are made of.
        Assert.True(once <= expected + 4096, $"stream: {once}, by hand: {expected}");
    }
}
#endif

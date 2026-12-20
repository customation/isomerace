using System.Globalization;
using System.Reflection;
using System.Text;

namespace IsomerAce.UnitTests;

/// <summary>What a <see cref="ProbeTarget"/> does that a plain one does not.</summary>
public sealed class ProbeOptions
{
    /// <summary>Prefixed to every name the name function makes.</summary>
    public string NamePrefix { get; init; } = "N:";

    /// <summary>The key function; null to give none, so keys are named by the name function.</summary>
    public Func<string, string>? Key { get; init; }

    /// <summary>The members that are written; null for all.</summary>
    public Func<MemberInfo, bool>? Includes { get; init; }

    /// <summary>The name of a member; null for the name function's.</summary>
    public Func<MemberInfo, string, string>? NameOf { get; init; }

    /// <summary>The value of <c>PutNull</c>'s <c>members</c>; null to register no null put.</summary>
    public bool? NullMembers { get; init; } = true;

    /// <summary>Whether nested objects have a scope of their own.</summary>
    public bool Nested { get; init; } = true;

    /// <summary>Open puts, in the order they are registered.</summary>
    public Func<Type, Delegate?>[] OpenPuts { get; init; } = [];

    /// <summary>Open element puts, in the order they are registered.</summary>
    public Func<Type, Delegate?>[] OpenElementPuts { get; init; } = [];

    /// <summary>The exact puts to register: "int", "string", "bool".</summary>
    public string[] Puts { get; init; } = ["int", "string", "bool", "long", "double", "decimal"];
}

/// <summary>
/// A target that writes text a test can read: a name is its prefix and the
/// name, so that which function made it shows; a value says its type. It
/// counts what it is asked while a method is compiled.
/// </summary>
public sealed class ProbeTarget : Target<StringBuilder, string>
{
    private readonly ProbeOptions _options;

    public ProbeTarget(ProbeOptions? options = null)
        : this(options ?? new ProbeOptions(), 0)
    {
    }

    private ProbeTarget(ProbeOptions options, int _)
        : base(name => options.NamePrefix + name, options.Key)
    {
        _options = options;

        foreach (string put in options.Puts)
        {
            switch (put)
            {
                case "int":
                    Put<int>((writer, name, value) => writer.Append(name).Append(":int=").Append(value).Append(';'));
                    PutElement<int>((writer, value) => writer.Append("int ").Append(value).Append(';'));
                    break;

                case "long":
                    Put<long>((writer, name, value) => writer.Append(name).Append(":long=").Append(value).Append(';'));
                    PutElement<long>((writer, value) => writer.Append("long ").Append(value).Append(';'));
                    break;

                case "double":
                    Put<double>((writer, name, value) => writer.Append(name).Append(":double=").Append(value.ToString(CultureInfo.InvariantCulture)).Append(';'));
                    PutElement<double>((writer, value) => writer.Append("double ").Append(value.ToString(CultureInfo.InvariantCulture)).Append(';'));
                    break;

                case "decimal":
                    Put<decimal>((writer, name, value) => writer.Append(name).Append(":decimal=").Append(value.ToString(CultureInfo.InvariantCulture)).Append(';'));
                    PutElement<decimal>((writer, value) => writer.Append("decimal ").Append(value.ToString(CultureInfo.InvariantCulture)).Append(';'));
                    break;

                case "bool":
                    Put<bool>((writer, name, value) => writer.Append(name).Append(":bool=").Append(value ? "true" : "false").Append(';'));
                    PutElement<bool>((writer, value) => writer.Append("bool ").Append(value ? "true" : "false").Append(';'));
                    break;

                case "string":
                    Put<string>((writer, name, value) => writer.Append(name).Append(":string=").Append(value).Append(';'));
                    PutElement<string>((writer, value) => writer.Append("string ").Append(value).Append(';'));
                    break;

                default:
                    throw new ArgumentException(put);
            }
        }

        foreach (Func<Type, Delegate?> open in options.OpenPuts)
        {
            Put(open);
        }

        foreach (Func<Type, Delegate?> open in options.OpenElementPuts)
        {
            PutElement(open);
        }

        if (options.NullMembers is { } members)
        {
            PutNull((writer, name) => writer.Append(name).Append(":null;"), members);
        }

        PutNullElement(writer => writer.Append("null;"));
        Item(writer => writer.Append('{'), writer => writer.Append('}'));
        Items(writer => writer.Append('['), writer => writer.Append(']'));
        Collection((writer, name) => writer.Append(name).Append('['), writer => writer.Append(']'));

        if (options.Nested)
        {
            Nested((writer, name) => writer.Append(name).Append('{'), writer => writer.Append('}'));
        }
    }

    /// <summary>The members <see cref="Includes"/> was asked about, in the order asked.</summary>
    public List<string> IncludesAsked { get; } = [];

    /// <summary>The members <see cref="NameOf"/> was asked about, as <c>Member:name</c>.</summary>
    public List<string> NameOfAsked { get; } = [];

    protected override bool Includes(MemberInfo member)
    {
        IncludesAsked.Add(member.DeclaringType!.Name + "." + member.Name);
        return _options.Includes?.Invoke(member) ?? true;
    }

    protected override string NameOf(MemberInfo member, string name)
    {
        NameOfAsked.Add(member.Name + ":" + name);
        return _options.NameOf?.Invoke(member, name) ?? base.NameOf(member, name);
    }

    /// <summary>Registers a put after a method may have been compiled.</summary>
    public void RegisterLate() => Put<int>((writer, name, value) => { });

    /// <summary>Registers an open put after a method may have been compiled.</summary>
    public void RegisterOpenLate() => Put(type => null);

    /// <summary>Registers an open element put after a method may have been compiled.</summary>
    public void RegisterOpenElementLate() => PutElement(type => null);

    /// <summary>Registers a null open put.</summary>
    public void RegisterNullOpen() => Put((Func<Type, Delegate?>)null!);

    /// <summary>Registers a null open element put.</summary>
    public void RegisterNullOpenElement() => PutElement((Func<Type, Delegate?>)null!);

    /// <summary>One item as text.</summary>
    public string Text<TSource>(TSource item)
    {
        StringBuilder writer = new();
        Mapper.Write(item, To(writer));
        return writer.ToString();
    }

    /// <summary>Every item of a source that holds many, as text.</summary>
    public string TextOfAll<TSource>(TSource items)
    {
        StringBuilder writer = new();
        Mapper.WriteAll(items, To(writer));
        return writer.ToString();
    }
}

/// <summary>How many times a function was called.</summary>
public sealed class Calls
{
    public int Count { get; set; }
}

/// <summary>A target that overrides nothing of what <c>Includes</c> and <c>NameOf</c> are for, and counts its functions.</summary>
public sealed class PlainTarget : Target<StringBuilder, string>
{
    public PlainTarget(bool withKey = false)
        : this(new Calls(), new Calls(), withKey)
    {
    }

    private PlainTarget(Calls names, Calls keys, bool withKey)
        : base(
            name =>
            {
                names.Count++;
                return "N:" + name;
            },
            withKey
                ? key =>
                {
                    keys.Count++;
                    return "K:" + key;
                }
                : null)
    {
        NameCalls = names;
        KeyCalls = keys;
        Put<int>((writer, name, value) => writer.Append(name).Append(":int=").Append(value).Append(';'));
        Put<string>((writer, name, value) => writer.Append(name).Append(":string=").Append(value).Append(';'));
        PutNull((writer, name) => writer.Append(name).Append(":null;"));
        Item(writer => writer.Append('{'), writer => writer.Append('}'));
        Nested((writer, name) => writer.Append(name).Append('{'), writer => writer.Append('}'));
    }

    /// <summary>How many times the name function ran.</summary>
    public Calls NameCalls { get; }

    /// <summary>How many times the key function ran.</summary>
    public Calls KeyCalls { get; }

    /// <summary>One item as text.</summary>
    public string Text<TSource>(TSource item)
    {
        StringBuilder writer = new();
        Mapper.Write(item, To(writer));
        return writer.ToString();
    }
}

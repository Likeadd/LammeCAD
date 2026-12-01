using System.Collections;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LammeCAD.Domain;

/// <summary>Liste immuable à égalité structurelle (indispensable pour comparer Avant/Après d'un record).</summary>
[JsonConverter(typeof(ValueListConverterFactory))]
public readonly struct ValueList<T> : IReadOnlyList<T>, IEquatable<ValueList<T>>
{
    private readonly ImmutableArray<T> _items;

    public ValueList(IEnumerable<T> items) => _items = items.ToImmutableArray();
    public ValueList(ImmutableArray<T> items) => _items = items;

    private ImmutableArray<T> Items => _items.IsDefault ? ImmutableArray<T>.Empty : _items;
    public int Count => Items.Length;
    public T this[int index] => Items[index];
    public static ValueList<T> Empty => new(ImmutableArray<T>.Empty);

    public ValueList<T> Add(T item) => new(Items.Add(item));
    public ValueList<T> SetItem(int index, T item) => new(Items.SetItem(index, item));
    public ValueList<T> RemoveAt(int index) => new(Items.RemoveAt(index));
    public ValueList<T> Insert(int index, T item) => new(Items.Insert(index, item));

    public bool Equals(ValueList<T> other)
    {
        var a = Items; var b = other.Items;
        if (a.Length != b.Length) return false;
        var cmp = EqualityComparer<T>.Default;
        for (int i = 0; i < a.Length; i++) if (!cmp.Equals(a[i], b[i])) return false;
        return true;
    }

    public override bool Equals(object? obj) => obj is ValueList<T> o && Equals(o);

    public override int GetHashCode()
    {
        var h = new HashCode();
        foreach (var x in Items) h.Add(x);
        return h.ToHashCode();
    }

    public static bool operator ==(ValueList<T> a, ValueList<T> b) => a.Equals(b);
    public static bool operator !=(ValueList<T> a, ValueList<T> b) => !a.Equals(b);
    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)Items).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

public static class ValueList
{
    public static ValueList<T> Of<T>(params T[] items) => new(items);
    public static ValueList<T> ToValueList<T>(this IEnumerable<T> items) => new(items);
}

internal sealed class ValueListConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type t) => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(ValueList<>);

    public override JsonConverter CreateConverter(Type t, JsonSerializerOptions o) =>
        (JsonConverter)Activator.CreateInstance(typeof(ValueListConverter<>).MakeGenericType(t.GetGenericArguments()[0]))!;

    private sealed class ValueListConverter<T> : JsonConverter<ValueList<T>>
    {
        public override ValueList<T> Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
        {
            if (r.TokenType == JsonTokenType.Null) return ValueList<T>.Empty;
            var list = JsonSerializer.Deserialize<List<T>>(ref r, o) ?? new List<T>();
            return new ValueList<T>(list);
        }

        public override void Write(Utf8JsonWriter w, ValueList<T> v, JsonSerializerOptions o)
        {
            w.WriteStartArray();
            foreach (var x in v) JsonSerializer.Serialize(w, x, o);
            w.WriteEndArray();
        }
    }
}

/// <summary>Dictionnaire texte→texte immuable, trié, à égalité structurelle (attributs d'entités).</summary>
[JsonConverter(typeof(ValueMapConverter))]
public readonly struct ValueMap : IReadOnlyDictionary<string, string>, IEquatable<ValueMap>
{
    private readonly ImmutableSortedDictionary<string, string>? _d;

    public ValueMap(IEnumerable<KeyValuePair<string, string>> items) =>
        _d = ImmutableSortedDictionary.CreateRange(StringComparer.Ordinal, items);

    private ImmutableSortedDictionary<string, string> D => _d ?? ImmutableSortedDictionary<string, string>.Empty.WithComparers(StringComparer.Ordinal);
    public static ValueMap Empty => new(Array.Empty<KeyValuePair<string, string>>());
    public int Count => D.Count;
    public string this[string key] => D[key];
    public IEnumerable<string> Keys => D.Keys;
    public IEnumerable<string> Values => D.Values;
    public bool ContainsKey(string key) => D.ContainsKey(key);
    public bool TryGetValue(string key, out string value) => D.TryGetValue(key, out value!);
    public ValueMap With(string key, string value) => new(D.SetItem(key, value));
    public ValueMap Without(string key) => new(D.Remove(key));

    public bool Equals(ValueMap o)
    {
        var a = D; var b = o.D;
        if (a.Count != b.Count) return false;
        foreach (var kv in a) if (!b.TryGetValue(kv.Key, out var v) || v != kv.Value) return false;
        return true;
    }

    public override bool Equals(object? obj) => obj is ValueMap o && Equals(o);

    public override int GetHashCode()
    {
        var h = new HashCode();
        foreach (var kv in D) { h.Add(kv.Key); h.Add(kv.Value); }
        return h.ToHashCode();
    }

    public static bool operator ==(ValueMap a, ValueMap b) => a.Equals(b);
    public static bool operator !=(ValueMap a, ValueMap b) => !a.Equals(b);
    public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => D.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

internal sealed class ValueMapConverter : JsonConverter<ValueMap>
{
    public override ValueMap Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o)
    {
        if (r.TokenType == JsonTokenType.Null) return ValueMap.Empty;
        var d = JsonSerializer.Deserialize<Dictionary<string, string?>>(ref r, o) ?? new Dictionary<string, string?>();
        foreach (var kv in d)
            if (kv.Value == null) throw new JsonException($"valeur nulle pour la clé « {kv.Key} »");
        return new ValueMap(d!);
    }

    public override void Write(Utf8JsonWriter w, ValueMap v, JsonSerializerOptions o)
    {
        w.WriteStartObject();
        foreach (var kv in v) w.WriteString(kv.Key, kv.Value);
        w.WriteEndObject();
    }
}

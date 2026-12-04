using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Disqord.Serialization.Json.Default;

/// <summary>
///     Represents a default JSON object node.
/// </summary>
internal sealed class DefaultJsonObject : DefaultJsonNode, IJsonObject
{
    /// <inheritdoc cref="DefaultJsonNode.Node"/>
    public new JsonObject Node => (base.Node as JsonObject)!;

    /// <inheritdoc/>
    public int Count => HasElement ? Element.GetPropertyCount() : Node.Count;

    /// <inheritdoc/>
    public ICollection<string> Keys
    {
        get
        {
            if (HasElement)
            {
                var list = new List<string>(Element.GetPropertyCount());
                foreach (var prop in Element.EnumerateObject())
                {
                    list.Add(prop.Name);
                }

                return list;
            }

            return (Node as IDictionary<string, JsonNode?>).Keys;
        }
    }

    /// <inheritdoc/>
    public ICollection<IJsonNode?> Values
    {
        get
        {
            if (HasElement)
            {
                var list = new List<IJsonNode?>(Element.GetPropertyCount());
                foreach (var prop in Element.EnumerateObject())
                {
                    list.Add(Create(prop.Value, Options));
                }

                return list;
            }

            return (Node as IDictionary<string, JsonNode?>).Values.Select(value => Create(value, Options)).ToArray();
        }
    }

    /// <inheritdoc/>
    public IJsonNode? this[string key]
    {
        get
        {
            if (HasElement)
            {
                return Element.TryGetProperty(key, out var prop) ? Create(prop, Options) : null;
            }

            return Create(Node[key], Options);
        }
        set => Node[key] = GetSystemNode(value);
    }

    bool ICollection<KeyValuePair<string, IJsonNode?>>.IsReadOnly => false;

    internal DefaultJsonObject(JsonObject @object, JsonSerializerOptions options)
        : base(@object, options)
    { }

    internal DefaultJsonObject(JsonElement element, JsonSerializerOptions options)
        : base(element, options)
    { }

    internal DefaultJsonObject(ReadOnlyMemory<byte> rawBytes, JsonSerializerOptions options)
        : base(rawBytes, options)
    { }

    /// <inheritdoc/>
    public void Add(KeyValuePair<string, IJsonNode?> item)
    {
        Add(item.Key, item.Value);
    }

    /// <inheritdoc/>
    public void Clear()
    {
        Node.Clear();
    }

    /// <inheritdoc/>
    public bool Contains(KeyValuePair<string, IJsonNode?> item)
    {
        return TryGetValue(item.Key, out var value) && ReferenceEquals(value, item.Value);
    }

    /// <inheritdoc/>
    public void CopyTo(KeyValuePair<string, IJsonNode?>[] array, int arrayIndex)
    {
        var index = 0;
        foreach (var (key, value) in this)
        {
            array[arrayIndex + index++] = KeyValuePair.Create(key, value);
        }
    }

    /// <inheritdoc/>
    public bool Remove(KeyValuePair<string, IJsonNode?> item)
    {
        return Remove(item.Key);
    }

    /// <inheritdoc/>
    public void Add(string key, IJsonNode? value)
    {
        Node.Add(key, GetSystemNode(value));
    }

    /// <inheritdoc/>
    public bool ContainsKey(string key)
    {
        return HasElement ? Element.TryGetProperty(key, out _) : Node.ContainsKey(key);
    }

    /// <inheritdoc/>
    public bool TryGetValue(string key, out IJsonNode? value)
    {
        if (HasElement)
        {
            if (Element.TryGetProperty(key, out var prop))
            {
                value = Create(prop, Options);
                return true;
            }

            value = null;
            return false;
        }

        if (Node.TryGetPropertyValue(key, out var node))
        {
            value = Create(node, Options);
            return true;
        }

        value = null;
        return false;
    }

    /// <inheritdoc/>
    public bool Remove(string key)
    {
        return Node.Remove(key);
    }

    private sealed class NodeEnumerator : IEnumerator<KeyValuePair<string, IJsonNode?>>
    {
        public KeyValuePair<string, IJsonNode?> Current => KeyValuePair.Create(_enumerator.Current.Key, Create(_enumerator.Current.Value, _options));

        object IEnumerator.Current => Current;

        private readonly IEnumerator<KeyValuePair<string, JsonNode?>> _enumerator;
        private readonly JsonSerializerOptions _options;

        internal NodeEnumerator(IEnumerator<KeyValuePair<string, JsonNode?>> enumerator, JsonSerializerOptions options)
        {
            _enumerator = enumerator;
            _options = options;
        }

        public bool MoveNext()
            => _enumerator.MoveNext();

        public void Reset()
            => _enumerator.Reset();

        public void Dispose()
            => _enumerator.Dispose();
    }

    private sealed class ElementEnumerator : IEnumerator<KeyValuePair<string, IJsonNode?>>
    {
        public KeyValuePair<string, IJsonNode?> Current
        {
            get
            {
                var current = _enumerator.Current;
                return KeyValuePair.Create(current.Name, Create(current.Value, _options));
            }
        }

        object IEnumerator.Current => Current;

        private JsonElement.ObjectEnumerator _enumerator;
        private readonly JsonSerializerOptions _options;

        internal ElementEnumerator(JsonElement.ObjectEnumerator enumerator, JsonSerializerOptions options)
        {
            _enumerator = enumerator;
            _options = options;
        }

        public bool MoveNext()
            => _enumerator.MoveNext();

        public void Reset()
            => _enumerator.Reset();

        public void Dispose()
            => _enumerator.Dispose();
    }

    /// <inheritdoc/>
    public IEnumerator<KeyValuePair<string, IJsonNode?>> GetEnumerator()
    {
        return HasElement
            ? new ElementEnumerator(Element.EnumerateObject(), Options)
            : new NodeEnumerator(Node.GetEnumerator(), Options);
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }
}

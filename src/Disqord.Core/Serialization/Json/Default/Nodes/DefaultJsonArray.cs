using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Disqord.Serialization.Json.Default;

/// <summary>
///     Represents a default JSON array node.
/// </summary>
internal sealed class DefaultJsonArray : DefaultJsonNode, IJsonArray
{
    /// <inheritdoc cref="DefaultJsonNode.Node"/>
    public new JsonArray Node => (base.Node as JsonArray)!;

    /// <inheritdoc/>
    public int Count => HasElement ? Element.GetArrayLength() : Node.Count;

    /// <inheritdoc/>
    public IJsonNode? this[int index]
    {
        get => HasElement ? Create(Element[index], Options) : Create(Node[index], Options);
        set => Node[index] = GetSystemNode(value);
    }

    bool ICollection<IJsonNode?>.IsReadOnly => false;

    internal DefaultJsonArray(JsonArray node, JsonSerializerOptions options)
        : base(node, options)
    { }

    internal DefaultJsonArray(JsonElement element, JsonSerializerOptions options)
        : base(element, options)
    { }

    internal DefaultJsonArray(ReadOnlyMemory<byte> rawBytes, JsonSerializerOptions options)
        : base(rawBytes, options)
    { }

    /// <inheritdoc/>
    public void Add(IJsonNode? item)
    {
        Node.Add(GetSystemNode(item));
    }

    /// <inheritdoc/>
    public void Clear()
    {
        Node.Clear();
    }

    /// <inheritdoc/>
    public bool Contains(IJsonNode? item)
    {
        return Node.Contains(GetSystemNode(item));
    }

    /// <inheritdoc/>
    public void CopyTo(IJsonNode?[] array, int arrayIndex)
    {
        if (HasElement)
        {
            var index = arrayIndex;
            foreach (var element in Element.EnumerateArray())
            {
                array[index++] = Create(element, Options);
            }

            return;
        }

        var count = Node.Count;
        for (var i = 0; i < count; i++)
        {
            array[arrayIndex + i] = Create(Node[i], Options);
        }
    }

    /// <inheritdoc/>
    public bool Remove(IJsonNode? item)
    {
        return Node.Remove(GetSystemNode(item));
    }

    /// <inheritdoc/>
    public int IndexOf(IJsonNode? item)
    {
        return Node.IndexOf(GetSystemNode(item));
    }

    /// <inheritdoc/>
    public void Insert(int index, IJsonNode? item)
    {
        Node.Insert(index, GetSystemNode(item));
    }

    /// <inheritdoc/>
    public void RemoveAt(int index)
    {
        Node.RemoveAt(index);
    }

    /// <inheritdoc/>
    public IEnumerator<IJsonNode?> GetEnumerator()
    {
        return HasElement
            ? new ElementEnumerator(Element.EnumerateArray(), Options)
            : new NodeEnumerator(Node, Options);
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    private sealed class ElementEnumerator : IEnumerator<IJsonNode?>
    {
        public IJsonNode? Current { get; private set; }

        object? IEnumerator.Current => Current;

        private JsonElement.ArrayEnumerator _enumerator;
        private readonly JsonSerializerOptions _options;

        internal ElementEnumerator(JsonElement.ArrayEnumerator enumerator, JsonSerializerOptions options)
        {
            _enumerator = enumerator;
            _options = options;
        }

        public bool MoveNext()
        {
            if (_enumerator.MoveNext())
            {
                Current = Create(_enumerator.Current, _options);
                return true;
            }

            Current = null;
            return false;
        }

        public void Reset()
        {
            _enumerator.Reset();
            Current = null;
        }

        public void Dispose()
            => _enumerator.Dispose();
    }

    private sealed class NodeEnumerator : IEnumerator<IJsonNode?>
    {
        public IJsonNode? Current { get; private set; }

        object? IEnumerator.Current => Current;

        private readonly JsonArray _array;
        private readonly JsonSerializerOptions _options;
        private int _index;

        internal NodeEnumerator(JsonArray array, JsonSerializerOptions options)
        {
            _array = array;
            _options = options;
        }

        public bool MoveNext()
        {
            var index = _index;
            if (index < _array.Count)
            {
                _index = index + 1;
                Current = Create(_array[index], _options);
                return true;
            }

            Current = null;
            return false;
        }

        public void Reset()
        {
            _index = 0;
            Current = null;
        }

        public void Dispose()
        { }
    }
}

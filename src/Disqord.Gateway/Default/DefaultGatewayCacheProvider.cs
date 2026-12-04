using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Disqord.Gateway.Api;
using Microsoft.Extensions.Options;
using Qommon;
using Qommon.Collections.Proxied;
using Qommon.Collections.ThreadSafe;

namespace Disqord.Gateway.Default;

public class DefaultGatewayCacheProvider : IGatewayCacheProvider
{
    public int MessagesPerChannel { get; }

    private readonly HashSet<Type> _supportedTypes;
    private readonly HashSet<Type> _supportedNestedTypes;
    private readonly bool _supportsGuilds;
    private readonly bool _supportsUsers;
    private readonly bool _supportsChannels;
    private readonly bool _supportsMembers;
    private readonly bool _supportsRoles;
    private readonly bool _supportsVoiceStates;
    private readonly bool _supportsPresences;
    private readonly bool _supportsStages;
    private readonly bool _supportsGuildEvents;
    private readonly bool _supportsMessages;
    private readonly MethodInfo _createConcurrentDictionaryMethod;
    private readonly object _resetLock = new();
    private volatile CacheState _state = null!;

    public DefaultGatewayCacheProvider(
        IOptions<DefaultGatewayCacheProviderConfiguration> options)
    {
        var configuration = options.Value;
        Guard.IsGreaterThanOrEqualTo(configuration.MessagesPerChannel, 0);
        MessagesPerChannel = configuration.MessagesPerChannel;
        _supportedTypes = configuration.SupportedTypes.ToHashSet();
        _supportedNestedTypes = configuration.SupportedNestedTypes.ToHashSet();
        if (MessagesPerChannel == 0)
        {
            _supportedNestedTypes.Remove(typeof(CachedUserMessage));
        }

        _supportsGuilds = _supportedTypes.Contains(typeof(CachedGuild));
        _supportsUsers = _supportedTypes.Contains(typeof(CachedSharedUser));
        _supportsChannels = _supportedNestedTypes.Contains(typeof(CachedGuildChannel));
        _supportsMembers = _supportedNestedTypes.Contains(typeof(CachedMember));
        _supportsRoles = _supportedNestedTypes.Contains(typeof(CachedRole));
        _supportsVoiceStates = _supportedNestedTypes.Contains(typeof(CachedVoiceState));
        _supportsPresences = _supportedNestedTypes.Contains(typeof(CachedPresence));
        _supportsStages = _supportedNestedTypes.Contains(typeof(CachedStage));
        _supportsGuildEvents = _supportedNestedTypes.Contains(typeof(CachedGuildEvent));
        _supportsMessages = _supportedNestedTypes.Contains(typeof(CachedUserMessage));

        var methods = typeof(ThreadSafeDictionary.ConcurrentDictionary)
            .GetMethods(BindingFlags.Public | BindingFlags.Static);

        foreach (var method in methods)
        {
            if (method.Name == nameof(ThreadSafeDictionary.ConcurrentDictionary.Create)
                && method.GetParameters().Length == 1)
            {
                _createConcurrentDictionaryMethod = method;
                break;
            }
        }

        Guard.IsNotNull(_createConcurrentDictionaryMethod);

        Reset();
    }

    public void Bind(IGatewayClient value)
    { }

    /// <inheritdoc/>
    public bool Supports<TEntity>()
    {
        if (typeof(TEntity) == typeof(CachedGuild)) return _supportsGuilds;
        if (typeof(TEntity) == typeof(CachedSharedUser)) return _supportsUsers;
        if (typeof(TEntity) == typeof(CachedGuildChannel)) return _supportsChannels;
        if (typeof(TEntity) == typeof(CachedMember)) return _supportsMembers;
        if (typeof(TEntity) == typeof(CachedRole)) return _supportsRoles;
        if (typeof(TEntity) == typeof(CachedVoiceState)) return _supportsVoiceStates;
        if (typeof(TEntity) == typeof(CachedPresence)) return _supportsPresences;
        if (typeof(TEntity) == typeof(CachedStage)) return _supportsStages;
        if (typeof(TEntity) == typeof(CachedGuildEvent)) return _supportsGuildEvents;
        if (typeof(TEntity) == typeof(CachedUserMessage)) return _supportsMessages;

        return _supportedTypes.Contains(typeof(TEntity)) || _supportedNestedTypes.Contains(typeof(TEntity));
    }

    /// <inheritdoc/>
    public bool TryGetCache<TEntity>([MaybeNullWhen(false)] out IThreadSafeDictionary<Snowflake, TEntity> cache)
    {
        var state = _state;
        if (typeof(TEntity) == typeof(CachedGuild))
        {
            var guilds = state.Guilds;
            if (guilds != null)
            {
                cache = Unsafe.As<IThreadSafeDictionary<Snowflake, TEntity>>(guilds);
                return true;
            }

            cache = default;
            return false;
        }

        if (typeof(TEntity) == typeof(CachedSharedUser))
        {
            var users = state.Users;
            if (users != null)
            {
                cache = Unsafe.As<IThreadSafeDictionary<Snowflake, TEntity>>(users);
                return true;
            }

            cache = default;
            return false;
        }

        if (state.CustomCaches != null && state.CustomCaches.TryGetValue(typeof(TEntity), out var boxedCache))
        {
            cache = (IThreadSafeDictionary<Snowflake, TEntity>) boxedCache;
            return true;
        }

        cache = default;
        return false;
    }

    /// <inheritdoc/>
    public bool TryGetCache<TEntity>(Snowflake parentId, [MaybeNullWhen(false)] out IThreadSafeDictionary<Snowflake, TEntity> cache, bool lookupOnly = false)
    {
        var state = _state;
        if (typeof(TEntity) == typeof(CachedGuildChannel))
            return TryGetNested(state.Channels, parentId, lookupOnly, out cache, static () => ThreadSafeDictionary.ConcurrentDictionary.Create<Snowflake, CachedGuildChannel>());

        if (typeof(TEntity) == typeof(CachedMember))
            return TryGetNested(state.Members, parentId, lookupOnly, out cache, this, static self => ThreadSafeDictionary.Monitor.Wrap(new MemberDictionary(self)));

        if (typeof(TEntity) == typeof(CachedRole))
            return TryGetNested(state.Roles, parentId, lookupOnly, out cache, static () => ThreadSafeDictionary.ConcurrentDictionary.Create<Snowflake, CachedRole>());

        if (typeof(TEntity) == typeof(CachedVoiceState))
            return TryGetNested(state.VoiceStates, parentId, lookupOnly, out cache, static () => ThreadSafeDictionary.ConcurrentDictionary.Create<Snowflake, CachedVoiceState>());

        if (typeof(TEntity) == typeof(CachedPresence))
            return TryGetNested(state.Presences, parentId, lookupOnly, out cache, static () => ThreadSafeDictionary.ConcurrentDictionary.Create<Snowflake, CachedPresence>());

        if (typeof(TEntity) == typeof(CachedStage))
            return TryGetNested(state.Stages, parentId, lookupOnly, out cache, static () => ThreadSafeDictionary.ConcurrentDictionary.Create<Snowflake, CachedStage>());

        if (typeof(TEntity) == typeof(CachedGuildEvent))
            return TryGetNested(state.GuildEvents, parentId, lookupOnly, out cache, static () => ThreadSafeDictionary.ConcurrentDictionary.Create<Snowflake, CachedGuildEvent>());

        if (typeof(TEntity) == typeof(CachedUserMessage))
            return TryGetNested(state.Messages, parentId, lookupOnly, out cache, this, static self => ThreadSafeDictionary.Monitor.Wrap(new MessageDictionary(self.MessagesPerChannel)));

        if (state.CustomNestedCaches == null || !state.CustomNestedCaches.TryGetValue(typeof(TEntity), out var nestedCache))
        {
            cache = default;
            return false;
        }

        if (nestedCache.TryGetValue(parentId, out var boxedCache))
        {
            cache = (IThreadSafeDictionary<Snowflake, TEntity>) boxedCache;
            return true;
        }

        if (!lookupOnly)
        {
            cache = (IThreadSafeDictionary<Snowflake, TEntity>) nestedCache.GetOrAdd(parentId, static _ => ThreadSafeDictionary.Monitor.Create<Snowflake, TEntity>());
            return true;
        }

        cache = default;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryGetNested<TActual, TEntity>(
        ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, TActual>>? dict,
        Snowflake parentId,
        bool lookupOnly,
        [MaybeNullWhen(false)] out IThreadSafeDictionary<Snowflake, TEntity> cache,
        Func<IThreadSafeDictionary<Snowflake, TActual>> factory)
    {
        if (dict == null)
        {
            cache = default;
            return false;
        }

        if (dict.TryGetValue(parentId, out var existing))
        {
            cache = Unsafe.As<IThreadSafeDictionary<Snowflake, TEntity>>(existing);
            return true;
        }

        if (!lookupOnly)
        {
            var created = dict.GetOrAdd(parentId, static (_, f) => f(), factory);
            cache = Unsafe.As<IThreadSafeDictionary<Snowflake, TEntity>>(created);
            return true;
        }

        cache = default;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryGetNested<TActual, TEntity>(
        ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, TActual>>? dict,
        Snowflake parentId,
        bool lookupOnly,
        [MaybeNullWhen(false)] out IThreadSafeDictionary<Snowflake, TEntity> cache,
        DefaultGatewayCacheProvider provider,
        Func<DefaultGatewayCacheProvider, IThreadSafeDictionary<Snowflake, TActual>> factory)
    {
        if (dict == null)
        {
            cache = default;
            return false;
        }

        if (dict.TryGetValue(parentId, out var existing))
        {
            cache = Unsafe.As<IThreadSafeDictionary<Snowflake, TEntity>>(existing);
            return true;
        }

        if (!lookupOnly)
        {
            var created = dict.GetOrAdd(parentId, static (_, args) => args.factory(args.provider), (provider, factory));
            cache = Unsafe.As<IThreadSafeDictionary<Snowflake, TEntity>>(created);
            return true;
        }

        cache = default;
        return false;
    }

    /// <inheritdoc/>
    public bool TryRemoveCache<TEntity>(Snowflake parentId, [MaybeNullWhen(false)] out IThreadSafeDictionary<Snowflake, TEntity> cache)
    {
        var state = _state;
        if (typeof(TEntity) == typeof(CachedGuildChannel))
            return TryRemoveNested(state.Channels, parentId, out cache);

        if (typeof(TEntity) == typeof(CachedMember))
            return TryRemoveNested(state.Members, parentId, out cache);

        if (typeof(TEntity) == typeof(CachedRole))
            return TryRemoveNested(state.Roles, parentId, out cache);

        if (typeof(TEntity) == typeof(CachedVoiceState))
            return TryRemoveNested(state.VoiceStates, parentId, out cache);

        if (typeof(TEntity) == typeof(CachedPresence))
            return TryRemoveNested(state.Presences, parentId, out cache);

        if (typeof(TEntity) == typeof(CachedStage))
            return TryRemoveNested(state.Stages, parentId, out cache);

        if (typeof(TEntity) == typeof(CachedGuildEvent))
            return TryRemoveNested(state.GuildEvents, parentId, out cache);

        if (typeof(TEntity) == typeof(CachedUserMessage))
            return TryRemoveNested(state.Messages, parentId, out cache);

        if (state.CustomNestedCaches != null
            && state.CustomNestedCaches.TryGetValue(typeof(TEntity), out var nestedCache)
            && nestedCache.TryRemove(parentId, out var boxedCache))
        {
            cache = (IThreadSafeDictionary<Snowflake, TEntity>) boxedCache;
            return true;
        }

        cache = default;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryRemoveNested<TActual, TEntity>(
        ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, TActual>>? dict,
        Snowflake parentId,
        [MaybeNullWhen(false)] out IThreadSafeDictionary<Snowflake, TEntity> cache)
    {
        if (dict != null && dict.TryRemove(parentId, out var removed))
        {
            cache = Unsafe.As<IThreadSafeDictionary<Snowflake, TEntity>>(removed);
            return true;
        }

        cache = default;
        return false;
    }

    /// <inheritdoc/>
    public void Reset(ShardId shardId = default)
    {
        lock (_resetLock)
        {
            if (shardId.Count == -1)
            {
                Throw.ArgumentException(
                    $"A {nameof(ShardId)} created via {nameof(ShardId.FromIndex)} has no shard count and cannot be used to scope a cache reset. " +
                    $"Pass the shard's actual {nameof(ShardId)} (with its count), or no {nameof(ShardId)} at all to reset the entire cache.",
                    nameof(shardId));
            }

            if (!shardId.HasCount)
            {
                Dictionary<Type, object>? customCaches = null;
                foreach (var type in _supportedTypes)
                {
                    if (type == typeof(CachedGuild) || type == typeof(CachedSharedUser))
                        continue;

                    var genericCreateDictionaryMethod = _createConcurrentDictionaryMethod.MakeGenericMethod(typeof(Snowflake), type);
                    var cache = genericCreateDictionaryMethod.Invoke(null, new object?[] { null })!;
                    (customCaches ??= new())[type] = cache;
                }

                Dictionary<Type, ConcurrentDictionary<Snowflake, object>>? customNestedCaches = null;
                foreach (var type in _supportedNestedTypes)
                {
                    if (type == typeof(CachedGuildChannel)
                        || type == typeof(CachedMember)
                        || type == typeof(CachedRole)
                        || type == typeof(CachedVoiceState)
                        || type == typeof(CachedPresence)
                        || type == typeof(CachedStage)
                        || type == typeof(CachedGuildEvent)
                        || type == typeof(CachedUserMessage))
                    {
                        continue;
                    }

                    (customNestedCaches ??= new())[type] = new ConcurrentDictionary<Snowflake, object>();
                }

                _state = new CacheState(
                    _supportsGuilds ? ThreadSafeDictionary.ConcurrentDictionary.Create<Snowflake, CachedGuild>() : null,
                    _supportsUsers ? ThreadSafeDictionary.ConcurrentDictionary.Create<Snowflake, CachedSharedUser>() : null,
                    _supportsChannels ? new ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedGuildChannel>>() : null,
                    _supportsMembers ? new ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedMember>>() : null,
                    _supportsRoles ? new ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedRole>>() : null,
                    _supportsVoiceStates ? new ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedVoiceState>>() : null,
                    _supportsPresences ? new ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedPresence>>() : null,
                    _supportsStages ? new ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedStage>>() : null,
                    _supportsGuildEvents ? new ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedGuildEvent>>() : null,
                    _supportsMessages ? new ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedUserMessage>>() : null,
                    customCaches,
                    customNestedCaches);
            }
            else
            {
                var guildsCache = _state.Guilds;
                if (guildsCache != null)
                {
                    foreach (var guildId in guildsCache.Keys)
                    {
                        if (ShardId.FromGuildId(guildId, shardId.Count) != shardId)
                            continue;

                        guildsCache.Remove(guildId);
                        InternalReset(guildId);
                    }
                }
            }
        }
    }

    /// <inheritdoc/>
    public void Reset(Snowflake guildId, out CachedGuild? guild)
    {
        var guilds = _state.Guilds;
        if (guilds != null)
        {
            guilds.TryRemove(guildId, out guild);
        }
        else
        {
            guild = default;
        }

        InternalReset(guildId);
    }

    private void InternalReset(Snowflake guildId)
    {
        if (TryRemoveCache<CachedGuildChannel>(guildId, out var channelCache))
        {
            if (_supportsMessages)
            {
                foreach (var channelId in channelCache.Keys)
                {
                    if (TryRemoveCache<CachedUserMessage>(channelId, out var messageCache))
                        messageCache.Clear();
                }
            }

            channelCache.Clear();
        }

        if (TryRemoveCache<CachedMember>(guildId, out var memberCache))
            memberCache.Clear();

        if (TryRemoveCache<CachedRole>(guildId, out var roleCache))
            roleCache.Clear();

        if (TryRemoveCache<CachedVoiceState>(guildId, out var voiceStates))
            voiceStates.Clear();

        if (TryRemoveCache<CachedPresence>(guildId, out var presences))
            presences.Clear();

        if (TryRemoveCache<CachedStage>(guildId, out var stages))
            stages.Clear();

        if (TryRemoveCache<CachedGuildEvent>(guildId, out var guildEvents))
            guildEvents.Clear();
    }

    private sealed class CacheState
    {
        public readonly IThreadSafeDictionary<Snowflake, CachedGuild>? Guilds;
        public readonly IThreadSafeDictionary<Snowflake, CachedSharedUser>? Users;
        public readonly ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedGuildChannel>>? Channels;
        public readonly ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedMember>>? Members;
        public readonly ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedRole>>? Roles;
        public readonly ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedVoiceState>>? VoiceStates;
        public readonly ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedPresence>>? Presences;
        public readonly ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedStage>>? Stages;
        public readonly ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedGuildEvent>>? GuildEvents;
        public readonly ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedUserMessage>>? Messages;
        public readonly Dictionary<Type, object>? CustomCaches;
        public readonly Dictionary<Type, ConcurrentDictionary<Snowflake, object>>? CustomNestedCaches;

        public CacheState(
            IThreadSafeDictionary<Snowflake, CachedGuild>? guilds,
            IThreadSafeDictionary<Snowflake, CachedSharedUser>? users,
            ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedGuildChannel>>? channels,
            ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedMember>>? members,
            ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedRole>>? roles,
            ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedVoiceState>>? voiceStates,
            ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedPresence>>? presences,
            ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedStage>>? stages,
            ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedGuildEvent>>? guildEvents,
            ConcurrentDictionary<Snowflake, IThreadSafeDictionary<Snowflake, CachedUserMessage>>? messages,
            Dictionary<Type, object>? customCaches,
            Dictionary<Type, ConcurrentDictionary<Snowflake, object>>? customNestedCaches)
        {
            Guilds = guilds;
            Users = users;
            Channels = channels;
            Members = members;
            Roles = roles;
            VoiceStates = voiceStates;
            Presences = presences;
            Stages = stages;
            GuildEvents = guildEvents;
            Messages = messages;
            CustomCaches = customCaches;
            CustomNestedCaches = customNestedCaches;
        }
    }

    // This automatically removes references from the shared users and removes them as necessary.
    private sealed class MemberDictionary : ProxiedDictionary<Snowflake, CachedMember>
    {
        private readonly DefaultGatewayCacheProvider _provider;

        public MemberDictionary(DefaultGatewayCacheProvider provider)
            : base(new Dictionary<Snowflake, CachedMember>())
        {
            _provider = provider;
        }

        public override bool Remove(Snowflake key)
        {
            if ((Dictionary as Dictionary<Snowflake, CachedMember>)!.Remove(key, out var member))
            {
                if (member.SharedUser.RemoveReference(member) <= 0 && _provider.TryGetUsers(out var cache))
                    cache.Remove(key);

                return true;
            }

            return false;
        }

        public override void Clear()
        {
            _provider.TryGetUsers(out var cache);
            foreach (var member in Values)
            {
                if (member.SharedUser.RemoveReference(member) <= 0)
                    cache?.Remove(member.Id);
            }

            Dictionary.Clear();
        }
    }

    // O(1) bounded FIFO eviction dictionary replacing SortedList.RemoveAt(0).
    private sealed class MessageDictionary : ProxiedDictionary<Snowflake, CachedUserMessage>
    {
        private readonly int _capacity;
        private readonly Queue<Snowflake> _order;

        public MessageDictionary(int capacity)
            : base(new Dictionary<Snowflake, CachedUserMessage>(Math.Min(capacity, 16)))
        {
            _capacity = capacity;
            _order = new Queue<Snowflake>(Math.Min(capacity, 16));
        }

        public override void Add(Snowflake key, CachedUserMessage value)
        {
            var dict = (Dictionary<Snowflake, CachedUserMessage>) Dictionary;
            if (!dict.ContainsKey(key))
            {
                while (dict.Count >= _capacity && _order.Count > 0)
                {
                    var oldestKey = _order.Dequeue();
                    if (dict.Remove(oldestKey))
                        break;
                }

                dict.Add(key, value);
                _order.Enqueue(key);
            }
            else
            {
                dict[key] = value;
            }
        }

        public override void Clear()
        {
            Dictionary.Clear();
            _order.Clear();
        }
    }
}

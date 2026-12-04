using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Disqord.Gateway.Api;
using Disqord.Gateway.Api.Models;
using Disqord.Utilities.Threading;
using Microsoft.Extensions.Logging;
using Qommon;
using Qommon.Collections.ThreadSafe;

namespace Disqord.Gateway.Default.Dispatcher;

public class ReadyDispatchHandler : DispatchHandler<ReadyJsonModel, ReadyEventArgs>
{
    public IThreadSafeDictionary<ShardId, IThreadSafeDictionary<Snowflake, bool>> PendingGuilds { get; }

    private readonly IThreadSafeDictionary<ShardId, DelayToken> _delays;

    private readonly Tcs _readyTcs;

    // The shards that fired their ready event.
    private readonly Dictionary<ShardId, IShard> _readyShards;
    private int _shardCount;

    public ReadyDispatchHandler()
    {
        PendingGuilds = ThreadSafeDictionary.Monitor.Create<ShardId, IThreadSafeDictionary<Snowflake, bool>>();

        _delays = ThreadSafeDictionary.Monitor.Create<ShardId, DelayToken>();
        _readyTcs = new();
        _readyShards = new();
    }

    private void NotifyShardReady(IShard shard)
    {
        lock (_readyShards)
        {
            _readyShards[shard.Id] = shard;

            // Goes by the shards that run now, so that the ones of a shard set that was replaced do not stand in for them.
            foreach (var currentShard in shard.ApiClient.Shards.Values)
            {
                if (!_readyShards.TryGetValue(currentShard.Id, out var readyShard) || readyShard != currentShard)
                    return;
            }

            _readyTcs.Complete();
        }
    }

    public override async ValueTask<ReadyEventArgs?> HandleDispatchAsync(IShard shard, ReadyJsonModel model)
    {
        lock (_readyShards)
        {
            if (_shardCount != shard.Id.Count)
            {
                // The shard set was replaced, so whatever was tracked for the shards of the previous one no longer applies.
                _shardCount = shard.Id.Count;
                _readyShards.Clear();
                PendingGuilds.Clear();
                _delays.Clear();
            }
        }

        if (_delays.TryRemove(shard.Id, out var previousDelay))
        {
            // The session that delay was waiting on is gone.
            previousDelay.Tcs.Cancel();
            shard.Logger.LogWarning("The ready delay was overwritten by a new session.");
        }

        CacheProvider.Reset(shard.Id);
        var pendingGuilds = ThreadSafeDictionary.Monitor.Wrap(model.Guilds.ToDictionary(x => x.Id, x => !x.Unavailable.GetValueOrDefault()));
        PendingGuilds[shard.Id] = pendingGuilds;

        var guildIds = pendingGuilds.Keys;
        var chunkingTask = (Client.Chunker as IAutomaticGatewayMemberChunker)?.OnReady(shard, guildIds) ?? Task.CompletedTask;

        if (Dispatcher.CurrentUser == null)
        {
            // The shared user for the bot is always going to be referenced.
            var sharedUser = new CachedSharedUser(Client, model.User);
            if (CacheProvider.TryGetUsers(out var sharedUserCache))
            {
                sharedUserCache.Add(sharedUser.Id, sharedUser);
            }

            Dispatcher.CurrentUser = new CachedCurrentUser(sharedUser, model.User);
        }
        else
        {
            Dispatcher.CurrentUser.Update(model.User);
        }

        Dispatcher.CurrentApplicationId = model.Application.Id;
        Dispatcher.CurrentApplicationFlags = model.Application.Flags;

        var e = new ReadyEventArgs(shard.Id, guildIds, Dispatcher.CurrentUser, Dispatcher.CurrentApplicationId.Value, Dispatcher.CurrentApplicationFlags.Value);
        var delayMode = Dispatcher.ReadyEventDelayMode;
        if (delayMode == ReadyEventDelayMode.None || guildIds.Length == 0)
        {
            shard.Logger.LogInformation("Ready as {0} with {1} pending guilds.", Dispatcher.CurrentUser.Tag, guildIds.Length);
            await InvokeEventAsync(e).ConfigureAwait(false);
            NotifyShardReady(shard);
            return null;
        }

        shard.Logger.LogInformation("Identified as {0} with {1} pending guilds. Ready delay mode: {2}.", Dispatcher.CurrentUser.Tag, guildIds.Length, Dispatcher.ReadyEventDelayMode);
        _ = DelayReadyAsync(shard, e, chunkingTask);
        return null;
    }

    /// <inheritdoc cref="DefaultGatewayDispatcher.WaitUntilReadyAsync"/>
    public Task WaitUntilReadyAsync(CancellationToken cancellationToken)
    {
        return _readyTcs.Task.WaitAsync(cancellationToken);
    }

    public bool IsPendingGuild(ShardId shardId, Snowflake guildId)
    {
        return PendingGuilds.TryGetValue(shardId, out var guilds) && guilds.ContainsKey(guildId);
    }

    public void PopPendingGuild(ShardId shardId, Snowflake guildId)
    {
        if (!PendingGuilds.TryGetValue(shardId, out var guilds) || !guilds.TryRemove(guildId, out _))
        {
            return;
        }

        if (guilds.Count != 0)
        {
            return;
        }

        PendingGuilds.Remove(shardId);

        // Started before the delay is completed, so that a delay waiting on the chunking sees it in progress
        (Client.Chunker as IAutomaticGatewayMemberChunker)?.OnPendingGuildsReceived(shardId);

        if (_delays.TryRemove(shardId, out var delay))
        {
            delay.Tcs.Complete();
        }
    }

    private async Task DelayReadyAsync(IShard shard, ReadyEventArgs e, Task chunkingTask)
    {
        var sw = Stopwatch.StartNew();
        using (var delay = new DelayToken(shard.StoppingToken))
        {
            _delays[shard.Id] = delay;
            try
            {
                var result = await WaitForPendingGuildsAsync(shard, delay).ConfigureAwait(false)
                    ? "Received all pending guilds"
                    : "Stopped waiting for the pending guilds";

                if (Dispatcher.ReadyEventDelayMode == ReadyEventDelayMode.Members && Client.Chunker is IAutomaticGatewayMemberChunker { IsEnabled: true })
                {
                    shard.Logger.LogInformation("{0} in {1}ms. Waiting for member chunking...", result, sw.ElapsedMilliseconds);

                    sw.Restart();
                    await chunkingTask.WaitAsync(shard.StoppingToken).ConfigureAwait(false);

                    shard.Logger.LogInformation("Ready. Finished member chunking in {0}ms.", sw.ElapsedMilliseconds);
                }
                else
                {
                    shard.Logger.LogInformation("Ready. {0} in {1}ms.", result, sw.ElapsedMilliseconds);
                }

                await InvokeEventAsync(e).ConfigureAwait(false);

                NotifyShardReady(shard);
            }
            catch (OperationCanceledException)
            { }
        }
    }

    /// <summary>
    ///     Waits for the pending guilds of the shard.
    ///     Gives up on the ones that are left once none of them arrived for the configured timeout.
    /// </summary>
    /// <returns>
    ///     <see langword="true"/> if all pending guilds were received.
    /// </returns>
    private async Task<bool> WaitForPendingGuildsAsync(IShard shard, DelayToken delay)
    {
        var timeout = Dispatcher.ReadyEventDelayTimeout;
        if (timeout == Timeout.InfiniteTimeSpan)
        {
            await delay.Tcs.Task.ConfigureAwait(false);
            return true;
        }

        while (true)
        {
            var pendingCount = GetPendingGuildCount(shard.Id);
            try
            {
                await delay.Tcs.Task.WaitAsync(timeout).ConfigureAwait(false);
                return true;
            }
            catch (TimeoutException)
            {
                // No guild can arrive while the shard is reconnecting, so that time does not count against them.
                if (delay.Tcs.Task.IsCompleted || GetPendingGuildCount(shard.Id) != pendingCount || shard.State != ShardState.Ready)
                    continue;
            }

            // Only the delay of the current session gets to act on the shard.
            if (!_delays.TryGetValue(shard.Id, out var currentDelay) || currentDelay.Tcs != delay.Tcs)
            {
                await delay.Tcs.Task.ConfigureAwait(false);
                return true;
            }

            _delays.Remove(shard.Id);
            shard.Logger.LogWarning("{0} pending guilds are still unavailable after {1}ms without any becoming available. No longer delaying ready for them.", pendingCount, (int) timeout.TotalMilliseconds);

            // The remaining guilds stay pending, so they are still handled as becoming available when they arrive.
            (Client.Chunker as IAutomaticGatewayMemberChunker)?.OnPendingGuildsReceived(shard.Id);
            return false;
        }
    }

    private int GetPendingGuildCount(ShardId shardId)
    {
        return PendingGuilds.TryGetValue(shardId, out var guilds)
            ? guilds.Count
            : 0;
    }

    private readonly struct DelayToken : IDisposable
    {
        public Tcs Tcs { get; }

        private readonly CancellationTokenRegistration _reg;

        public DelayToken(CancellationToken stoppingToken)
        {
            Tcs = new Tcs();

            static void CancellationCallback(object? state, CancellationToken cancellationToken)
            {
                var tcs = Unsafe.As<Tcs>(state)!;
                tcs.Cancel(cancellationToken);
            }

            _reg = stoppingToken.UnsafeRegister(CancellationCallback, Tcs);
        }

        public void Dispose()
        {
            _reg.Dispose();
        }
    }
}

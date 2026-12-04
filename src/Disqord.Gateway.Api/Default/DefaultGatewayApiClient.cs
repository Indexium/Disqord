using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Disqord.Serialization.Json;
using Disqord.Utilities.Threading;
using Disqord.WebSocket;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Qommon;
using Qommon.Collections.ReadOnly;
using Qommon.Collections.ThreadSafe;
using Qommon.Events;

namespace Disqord.Gateway.Api.Default;

public class DefaultGatewayApiClient : IGatewayApiClient
{
    /// <inheritdoc/>
    public ILogger Logger { get; }

    /// <inheritdoc/>
    public Token Token { get; }

    /// <inheritdoc/>
    public IJsonSerializer Serializer { get; }

    /// <inheritdoc/>
    public IShardCoordinator ShardCoordinator { get; }

    /// <inheritdoc/>
    public IShardFactory ShardFactory { get; }

    /// <inheritdoc/>
    public IReadOnlyDictionary<ShardId, IShard> Shards => _shards as IReadOnlyDictionary<ShardId, IShard> ?? ReadOnlyDictionary<ShardId, IShard>.Empty;

    /// <inheritdoc/>
    public CancellationToken StoppingToken { get; private set; }

    /// <inheritdoc/>
    public AsynchronousEvent<GatewayDispatchReceivedEventArgs> DispatchReceivedEvent { get; }

    private IThreadSafeDictionary<ShardId, IShard>? _shards;
    private Uri? _gatewayUri;

    public DefaultGatewayApiClient(
        IOptions<DefaultGatewayApiClientConfiguration> options,
        ILogger<DefaultGatewayApiClient> logger,
        Token token,
        IJsonSerializer serializer,
        IShardCoordinator shardCoordinator,
        IShardFactory shardFactory)
    {
        Logger = logger;
        Serializer = serializer;
        Token = token;
        ShardCoordinator = shardCoordinator;
        ShardFactory = shardFactory;
        DispatchReceivedEvent = new();
    }

    public async Task RunAsync(Uri? initialUri, CancellationToken stoppingToken)
    {
        StoppingToken = stoppingToken;

        var shardSetAttempt = 0;
        while (true)
        {
            stoppingToken.ThrowIfCancellationRequested();

            if (shardSetAttempt != 0)
            {
                if (shardSetAttempt > 1)
                {
                    Throw.InvalidOperationException($"The shard set was invalid {shardSetAttempt} times in a row. "
                        + "Validate the shard set provider logic.");
                }

                Logger.LogInformation("Reinitializing the shards...");
            }

            var shardQueues = await InitializeShards(stoppingToken).ConfigureAwait(false);
            var shards = _shards!.Values;
            var uri = initialUri ?? _gatewayUri;
            Logger.LogInformation("Running {ShardCount} shards with indices: {ShardIndices}...", shards.Length, shards.Select(shard => shard.Id.Index));
            var runTasks = new List<Task>(shards.Length);
            var linkedCts = Cts.Linked(stoppingToken);
            try
            {
                var linkedCancellationToken = linkedCts.Token;
                var isShardSetInvalid = false;
                var shardBucket = new List<IShard>();
                while (true)
                {
                    shardBucket.Clear();
                    for (var i = 0; i < shardQueues.Length; i++)
                    {
                        if (!shardQueues[i].MoveNext())
                            continue;

                        shardBucket.Add(shardQueues[i].Current);
                    }

                    if (shardBucket.Count == 0)
                        break;

                    var readyTasks = new Task[shardBucket.Count];
                    for (var i = 0; i < shardBucket.Count; i++)
                    {
                        var shard = shardBucket[i];
                        readyTasks[i] = shard.WaitForReadyAsync(linkedCancellationToken);
                        runTasks.Add(Task.Run(() => shard.RunAsync(uri, linkedCancellationToken)));
                    }

                    // The next bucket starts once this one is ready, unless any of the shards started so far stops first.
                    var readyTask = Task.WhenAll(readyTasks);
                    var stoppedTask = Task.WhenAny(runTasks);
                    await Task.WhenAny(readyTask, stoppedTask).ConfigureAwait(false);
                    if (readyTask.IsCompletedSuccessfully)
                        continue;

                    // A shard that stops also fails its ready task, possibly ahead of its run task.
                    await ThrowUnlessShardSetInvalidAsync(await stoppedTask.ConfigureAwait(false), stoppingToken).ConfigureAwait(false);
                    isShardSetInvalid = true;
                    break;
                }

                if (!isShardSetInvalid)
                {
                    shardSetAttempt = 0;

                    // The shards keep themselves connected, so one that stops did so for good.
                    // Its siblings are stopped with it rather than left running an incomplete set.
                    var stoppedTask = await Task.WhenAny(runTasks).ConfigureAwait(false);
                    await ThrowUnlessShardSetInvalidAsync(stoppedTask, stoppingToken).ConfigureAwait(false);
                }

                shardSetAttempt++;
            }
            finally
            {
                linkedCts.Cancel();
                try
                {
                    await Task.WhenAll(runTasks).ConfigureAwait(false);
                }
                catch
                {
                    // The outcome that matters was already handled above.
                }

                linkedCts.Dispose();
                foreach (var shard in shards)
                {
                    try
                    {
                        await shard.DisposeAsync().ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        Logger.LogError(ex, "An exception occurred while disposing {ShardId}.", shard.Id);
                    }
                }
            }
        }
    }

    /// <summary>
    ///     Returns if the shard stopped because the gateway demands a different shard set, which the coordinator can provide.
    ///     Throws for every other reason the shard stopped for.
    /// </summary>
    private async Task ThrowUnlessShardSetInvalidAsync(Task runTask, CancellationToken stoppingToken)
    {
        try
        {
            await runTask.ConfigureAwait(false);
        }
        catch (WebSocketClosedException ex) when (ShardCoordinator.HasDynamicShardSets
            && ex.CloseStatus == (int) GatewayCloseCode.ShardingRequired
            && !stoppingToken.IsCancellationRequested)
        {
            return;
        }

        stoppingToken.ThrowIfCancellationRequested();
        throw new InvalidOperationException("A shard stopped running without a reason.");
    }

    protected async ValueTask<List<IShard>.Enumerator[]> InitializeShards(CancellationToken stoppingToken)
    {
        var shardSet = await ShardCoordinator.GetShardSetAsync(stoppingToken).ConfigureAwait(false);
        var shards = new Dictionary<ShardId, IShard>();

        var shardGroups = shardSet.ShardIds.GroupBy(shardId => shardId.Index % shardSet.MaxConcurrency).ToArray();
        Array.Sort(shardGroups, (a, b) => a.Key.CompareTo(b.Key));

        var shardQueues = new List<IShard>.Enumerator[shardGroups.Length];
        for (var i = 0; i < shardGroups.Length; i++)
        {
            var shardGroup = shardGroups[i];
            var shardQueue = new List<IShard>();
            foreach (var shardId in shardGroup)
            {
                var shard = ShardFactory.Create(shardId);
                shards[shardId] = shard;
                shardQueue.Add(shard);
            }

            shardQueues[i] = shardQueue.GetEnumerator();
        }

        _shards = ThreadSafeDictionary.ConcurrentDictionary.Create(shards);
        _gatewayUri = shardSet.GatewayUri;
        return shardQueues;
    }
}

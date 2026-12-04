using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Disqord.Gateway.Api;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Qommon;

namespace Disqord.Api;

/// <summary>
///     Represents the default, local shard coordinator implementation.
/// </summary>
public class LocalDiscordShardCoordinator : DiscordShardCoordinator
{
    /// <inheritdoc/>
    /// <returns>
    ///     <see langword="true"/> if <see cref="CustomShardSet"/> is not set.
    /// </returns>
    public override bool HasDynamicShardSets => CustomShardSet.Equals(default);

    /// <summary>
    ///     Gets the identify delay used between separate identify calls.
    /// </summary>
    public TimeSpan IdentifyDelay { get; }

    /// <summary>
    ///     Gets the custom shard set.
    /// </summary>
    /// <remarks>
    ///     Defaults to an empty instance.
    /// </remarks>
    protected ShardSet CustomShardSet { get; }

    // Discord allows one identify per identify delay for each rate-limit key, i.e. the shard index modulo the max concurrency.
    // The buckets outlive the shard sets, as Discord does not forget the identifies of the previous set.
    private readonly Dictionary<int, SemaphoreSlim> _identifyBuckets = new();
    private readonly Dictionary<ShardId, SemaphoreSlim> _heldIdentifyBuckets = new();
    private int _maxConcurrency = 1;

    public LocalDiscordShardCoordinator(
        IOptions<LocalDiscordShardCoordinatorConfiguration> options,
        ILogger<LocalDiscordShardCoordinator> logger)
        : base(logger)
    {
        var configuration = options.Value;
        Guard.IsGreaterThanOrEqualTo(configuration.IdentifyDelay, TimeSpan.FromSeconds(5));
        IdentifyDelay = configuration.IdentifyDelay;
        CustomShardSet = configuration.CustomShardSet.GetValueOrDefault();
    }

    /// <inheritdoc/>
    protected override async ValueTask<ShardSet> OnGetShardSet(CancellationToken stoppingToken)
    {
        ShardSet currentShardSet;
        if (CustomShardSet.Equals(default))
        {
            currentShardSet = await base.OnGetShardSet(stoppingToken).ConfigureAwait(false);
            Logger.LogInformation("Using Discord's recommended total shard amount of {ShardCount}.", currentShardSet.ShardIds.Count);
        }
        else
        {
            currentShardSet = CustomShardSet;
            Logger.LogInformation("Using a custom total shard amount of {ShardCount}.", currentShardSet.ShardIds.Count);
        }

        lock (_identifyBuckets)
        {
            CurrentShardSet = currentShardSet;
            _maxConcurrency = currentShardSet.MaxConcurrency;
        }

        return currentShardSet;
    }

    /// <inheritdoc/>
    public override async ValueTask WaitToIdentifyShardAsync(ShardId shardId, CancellationToken stoppingToken)
    {
        SemaphoreSlim? bucket;
        lock (_identifyBuckets)
        {
            var key = shardId.Index % _maxConcurrency;
            if (!_identifyBuckets.TryGetValue(key, out bucket))
            {
                _identifyBuckets[key] = bucket = new SemaphoreSlim(1, 1);
            }
        }

        await ReserveSessionStartAsync(stoppingToken).ConfigureAwait(false);
        await bucket.WaitAsync(stoppingToken).ConfigureAwait(false);
        lock (_identifyBuckets)
        {
            _heldIdentifyBuckets[shardId] = bucket;
        }
    }

    /// <inheritdoc/>
    public override ValueTask OnShardIdentifySent(ShardId shardId, CancellationToken stoppingToken)
    {
        SemaphoreSlim? bucket;
        lock (_identifyBuckets)
        {
            if (!_heldIdentifyBuckets.Remove(shardId, out bucket))
            {
                return default;
            }
        }

        _ = ReleaseAsync(bucket);
        return default;
    }

    private async Task ReleaseAsync(SemaphoreSlim bucket)
    {
        // The next shard of the bucket gets its turn once Discord accepts another identify for it.
        await Task.Delay(IdentifyDelay).ConfigureAwait(false);
        bucket.Release();
    }
}

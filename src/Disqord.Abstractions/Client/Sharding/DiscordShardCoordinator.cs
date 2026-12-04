using System;
using System.Threading;
using System.Threading.Tasks;
using Disqord.Gateway.Api;
using Disqord.Rest;
using Microsoft.Extensions.Logging;
using Qommon.Binding;

namespace Disqord.Api;

/// <summary>
///     Represents an <see cref="IShardCoordinator"/> which is bound to a <see cref="DiscordClientBase"/>.
/// </summary>
/// <remarks>
///     Implement this type rather than <see cref="IShardCoordinator"/> directly.
/// </remarks>
public abstract class DiscordShardCoordinator : IShardCoordinator, IBindable<DiscordClientBase>
{
    /// <inheritdoc/>
    public ILogger Logger { get; }

    /// <summary>
    ///     Gets the client of this coordinator.
    /// </summary>
    /// <returns>
    ///     The client or <b><see langword="null"/> if accessed in the constructor</b>.
    /// </returns>
    public DiscordClientBase Client => _binder.Value;

    /// <inheritdoc/>
    public abstract bool HasDynamicShardSets { get; }

    /// <summary>
    ///     Gets or sets the current shard set.
    /// </summary>
    /// <remarks>
    ///     Defaults to an empty instance.
    /// </remarks>
    protected ShardSet CurrentShardSet { get; set; }

    private readonly Binder<DiscordClientBase> _binder;

    // The session starts Discord still allows, as of when it was last asked. Zero has it asked again.
    private readonly object _sessionStartLock = new();
    private int _remainingSessionStarts;

    protected DiscordShardCoordinator(
        ILogger logger)
    {
        Logger = logger;

        _binder = new(this, allowRebinding: true);
    }

    /// <inheritdoc/>
    public virtual void Bind(DiscordClientBase value)
    {
        _binder.Bind(value);
    }

    /// <summary>
    ///     Invoked when a new <see cref="ShardSet"/> is requested.
    /// </summary>
    /// <param name="stoppingToken"> The cancellation token to observe. </param>
    /// <returns>
    ///     A <see cref="ValueTask{TResult}"/> representing the callback work
    ///     with the result being the <see cref="ShardSet"/>.
    /// </returns>
    protected virtual async ValueTask<ShardSet> OnGetShardSet(CancellationToken stoppingToken)
    {
        var gatewayData = await Client.FetchBotGatewayDataAsync(cancellationToken: stoppingToken).ConfigureAwait(false);
        var shardCount = gatewayData.RecommendedShardCount;
        var sessions = gatewayData.Sessions;
        Logger.LogInformation("{RemainingCount} of {MaxCount} session starts remain, the limit resets in {ResetAfter}.", sessions.RemainingCount, sessions.MaxCount, sessions.ResetAfter);
        if (sessions.RemainingCount < shardCount)
        {
            // Identifying past the limit has Discord reset the token of the bot.
            Logger.LogWarning("Starting {ShardCount} shards requires more session starts than the {RemainingCount} that remain. Waiting {ResetAfter} for the limit to reset...", shardCount, sessions.RemainingCount, sessions.ResetAfter);
            await Task.Delay(sessions.ResetAfter, stoppingToken).ConfigureAwait(false);
        }
        else
        {
            lock (_sessionStartLock)
            {
                _remainingSessionStarts = sessions.RemainingCount;
            }
        }

        return ShardSet.FromCount(shardCount, sessions.MaxConcurrency) with
        {
            GatewayUri = Uri.TryCreate(gatewayData.Url, UriKind.Absolute, out var gatewayUri)
                ? gatewayUri
                : null
        };
    }

    /// <inheritdoc/>
    /// <summary>
    ///     Takes one of the session starts Discord allows the bot per day, waiting for the limit to reset when none are left.
    ///     Identifying past the limit has Discord reset the token of the bot.
    /// </summary>
    /// <param name="stoppingToken"> The cancellation token to observe. </param>
    protected async ValueTask ReserveSessionStartAsync(CancellationToken stoppingToken)
    {
        while (true)
        {
            lock (_sessionStartLock)
            {
                if (_remainingSessionStarts > 0)
                {
                    _remainingSessionStarts--;
                    return;
                }
            }

            IBotGatewaySessionData sessions;
            try
            {
                sessions = (await Client.FetchBotGatewayDataAsync(cancellationToken: stoppingToken).ConfigureAwait(false)).Sessions;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Not knowing the limit is no reason to keep the shard offline.
                Logger.LogWarning(ex, "Failed to fetch the session start limit. Identifying without it.");
                return;
            }

            if (sessions.RemainingCount > 0)
            {
                lock (_sessionStartLock)
                {
                    _remainingSessionStarts = sessions.RemainingCount;
                }

                continue;
            }

            Logger.LogWarning("No session starts remain. Waiting {ResetAfter} for the limit to reset...", sessions.ResetAfter);
            await Task.Delay(sessions.ResetAfter + TimeSpan.FromSeconds(1), stoppingToken).ConfigureAwait(false);
        }
    }

    public async ValueTask<ShardSet> GetShardSetAsync(CancellationToken stoppingToken)
    {
        var currentShardSet = CurrentShardSet;
        if (!currentShardSet.Equals(default))
            return currentShardSet;

        currentShardSet = await OnGetShardSet(stoppingToken).ConfigureAwait(false);
        CurrentShardSet = currentShardSet;
        return currentShardSet;
    }

    /// <inheritdoc/>
    public virtual ValueTask OnShardSetInvalidated(CancellationToken stoppingToken)
    {
        CurrentShardSet = default;
        return default;
    }

    /// <inheritdoc/>
    public abstract ValueTask WaitToIdentifyShardAsync(ShardId shardId, CancellationToken stoppingToken);

    /// <inheritdoc/>
    public virtual ValueTask OnShardIdentifySent(ShardId shardId, CancellationToken stoppingToken)
    {
        return default;
    }

    /// <inheritdoc/>
    public virtual ValueTask OnShardReady(ShardId shardId, string sessionId, CancellationToken stoppingToken)
    {
        return default;
    }

    /// <inheritdoc/>
    public virtual ValueTask OnShardSessionInvalidated(ShardId shardId, string sessionId, CancellationToken stoppingToken)
    {
        return default;
    }

    /// <inheritdoc/>
    public virtual ValueTask OnShardDisconnected(ShardId shardId, Exception? exception, string? sessionId, CancellationToken stoppingToken)
    {
        return default;
    }

    /// <inheritdoc/>
    public virtual ValueTask OnShardStateUpdated(ShardId shardId, ShardState oldState, ShardState newState, CancellationToken stoppingToken)
    {
        return default;
    }
}

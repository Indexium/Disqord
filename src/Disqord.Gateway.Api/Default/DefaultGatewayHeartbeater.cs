using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Disqord.Gateway.Api.Models;
using Disqord.Utilities.Threading;
using Disqord.WebSocket;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Qommon.Binding;

namespace Disqord.Gateway.Api.Default;

public class DefaultGatewayHeartbeater : IGatewayHeartbeater
{
    public ILogger Logger => Shard.Logger;

    public IShard Shard => _binder.Value;

    public TimeSpan Interval { get; private set; }

    public TimeSpan? Latency
    {
        get
        {
            var latencyTicks = Interlocked.Read(ref _latencyTicks);
            return latencyTicks != NoValue
                ? TimeSpan.FromTicks(latencyTicks)
                : null;
        }
    }

    public DateTimeOffset? LastSentAt => ToDateTimeOffset(Interlocked.Read(ref _lastSentTicks));

    public DateTimeOffset? LastAcknowledgedAt => ToDateTimeOffset(Interlocked.Read(ref _lastAcknowledgedTicks));

    private const long NoValue = -1;

    private long _latencyTicks = NoValue;
    private long _lastSentTicks = NoValue;
    private long _lastAcknowledgedTicks = NoValue;
    private long _lastSendTimestamp;

    // Whether the last heartbeat sent by the loop is yet to be acknowledged.
    private volatile bool _isAwaitingAcknowledge;

    private Cts? _cts;
    private Task? _task;
    private readonly Binder<IShard> _binder;

    public DefaultGatewayHeartbeater(
        IOptions<DefaultGatewayHeartbeaterConfiguration> options)
    {
        _binder = new Binder<IShard>(this);
    }

    public void Bind(IShard value)
    {
        _binder.Bind(value);
    }

    public async ValueTask StartAsync(TimeSpan interval, CancellationToken stoppingToken)
    {
        await StopAsync().ConfigureAwait(false);

        Interval = interval;
        _isAwaitingAcknowledge = false;
        Interlocked.Exchange(ref _lastSendTimestamp, 0);

        var cts = Cts.Linked(stoppingToken);
        _cts = cts;
        _task = Task.Run(() => InternalRunAsync(cts.Token));
    }

    private async Task InternalRunAsync(CancellationToken cancellationToken)
    {
        try
        {
            // Discord asks for the first heartbeat to be sent after a random part of the interval.
            var delay = Interval * Random.Shared.NextDouble();
            while (true)
            {
                Logger.LogTrace("Delaying heartbeat for {0}ms.", (int) delay.TotalMilliseconds);
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                delay = Interval;

                if (_isAwaitingAcknowledge)
                {
                    // The connection is dead or the gateway behind it is, either way it will not recover on its own.
                    Logger.LogWarning("The gateway did not acknowledge the last heartbeat, reconnecting...");
                    Shard.Reconnect();
                    return;
                }

                Logger.LogDebug("Heartbeating...");
                _isAwaitingAcknowledge = true;

                // A connection that does not take the heartbeat in time is as dead as one that does not acknowledge it.
                using (var cts = Cts.Linked(cancellationToken))
                {
                    cts.CancelAfter(Interval);
                    try
                    {
                        await HeartbeatAsync(cts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                    {
                        Logger.LogWarning("The heartbeat could not be sent in time, reconnecting...");
                        Shard.Reconnect();
                        return;
                    }
                }
            }
        }
        catch (OperationCanceledException)
        { }
        catch (WebSocketClosedException ex)
        {
            // The shard sees the closure as well and reconnects.
            Logger.LogDebug(ex, "The connection was closed while heartbeating.");
        }
        catch (Exception ex)
        {
            // A shard without heartbeats gets closed by the gateway, so it is reconnected right away instead.
            Logger.LogError(ex, "An exception occurred while heartbeating, reconnecting...");
            Shard.Reconnect();
        }
    }

    public async ValueTask StopAsync()
    {
        var cts = _cts;
        var task = _task;
        if (cts == null)
            return;

        _cts = null;
        _task = null;

        // The loop is waited for, so that it cannot send a heartbeat through the next connection.
        cts.Cancel();
        if (task != null)
        {
            await task.ConfigureAwait(false);
        }

        cts.Dispose();
    }

    protected virtual GatewayPayloadJsonModel GetPayload()
    {
        return new GatewayPayloadJsonModel
        {
            Op = GatewayPayloadOperation.Heartbeat,
            D = Shard.Serializer.GetJsonNode(Shard.Sequence)
        };
    }

    public Task HeartbeatAsync(CancellationToken cancellationToken = default)
    {
        Interlocked.Exchange(ref _lastSendTimestamp, Stopwatch.GetTimestamp());
        Interlocked.Exchange(ref _lastSentTicks, DateTimeOffset.UtcNow.UtcTicks);
        return Shard.SendAsync(GetPayload(), cancellationToken);
    }

    public ValueTask AcknowledgeAsync()
    {
        _isAwaitingAcknowledge = false;
        Interlocked.Exchange(ref _lastAcknowledgedTicks, DateTimeOffset.UtcNow.UtcTicks);

        var sendTimestamp = Interlocked.Read(ref _lastSendTimestamp);
        if (sendTimestamp != 0)
        {
            var latency = Stopwatch.GetElapsedTime(sendTimestamp);
            Interlocked.Exchange(ref _latencyTicks, latency.Ticks);
            Logger.LogDebug("Heartbeat acknowledged. Latency: {0}ms.", (int) latency.TotalMilliseconds);
        }

        return default;
    }

    private static DateTimeOffset? ToDateTimeOffset(long ticks)
    {
        return ticks != NoValue
            ? new DateTimeOffset(ticks, TimeSpan.Zero)
            : null;
    }
}

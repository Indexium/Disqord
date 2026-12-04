using System;
using System.Threading;
using System.Threading.Tasks;
using Disqord.Logging;
using Qommon.Binding;

namespace Disqord.Gateway.Api;

public interface IGatewayHeartbeater : IBindable<IShard>, ILogging
{
    /// <summary>
    ///     Gets the shard of this heartbeater.
    /// </summary>
    IShard Shard { get; }

    TimeSpan Interval { get; }

    TimeSpan? Latency { get; }

    /// <summary>
    ///     Gets when the last heartbeat was sent.
    /// </summary>
    DateTimeOffset? LastSentAt { get; }

    /// <summary>
    ///     Gets when the gateway last acknowledged a heartbeat.
    /// </summary>
    DateTimeOffset? LastAcknowledgedAt { get; }

    ValueTask StartAsync(TimeSpan interval, CancellationToken stoppingToken);

    ValueTask StopAsync();

    Task HeartbeatAsync(CancellationToken cancellationToken);

    ValueTask AcknowledgeAsync();
}

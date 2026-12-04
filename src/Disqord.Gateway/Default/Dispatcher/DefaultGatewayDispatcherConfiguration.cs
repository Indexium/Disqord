using System;
using System.Threading;

namespace Disqord.Gateway.Default;

public class DefaultGatewayDispatcherConfiguration
{
    /// <summary>
    ///     Gets or sets whether the <see cref="DefaultGatewayDispatcher.ReadyEvent"/> should be delayed.
    ///     Defaults to <see cref="Disqord.ReadyEventDelayMode.Members"/>.
    /// </summary>
    public virtual ReadyEventDelayMode ReadyEventDelayMode { get; set; } = ReadyEventDelayMode.Members;

    /// <summary>
    ///     Gets or sets how long a delayed <see cref="DefaultGatewayDispatcher.ReadyEvent"/> waits
    ///     without any of the shard's pending guilds becoming available before it fires regardless.
    ///     Guilds affected by an outage are not sent by Discord until they are back,
    ///     so without this the event would not fire until then.
    ///     Defaults to <c>15</c> seconds. Set to <see cref="Timeout.InfiniteTimeSpan"/> to wait for every guild.
    /// </summary>
    public virtual TimeSpan ReadyEventDelayTimeout { get; set; } = TimeSpan.FromSeconds(15);
}
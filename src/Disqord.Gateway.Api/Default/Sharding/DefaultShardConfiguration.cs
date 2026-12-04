using System;
using System.ComponentModel.DataAnnotations;
using Disqord.Gateway.Api.Models;

namespace Disqord.Gateway.Api.Default;

public class DefaultShardConfiguration
{
    [Required]
    public virtual GatewayIntents Intents { get; set; } = GatewayIntents.Unprivileged;

    public virtual GatewayCapabilities Capabilities { get; set; } = GatewayCapabilities.None;

    [Range(50, 250)]
    public virtual int LargeGuildThreshold { get; set; } = 250;

    public virtual UpdatePresenceJsonModel? Presence { get; set; }

    /// <summary>
    ///     Gets or sets how long a single attempt to connect to the gateway can take.
    ///     Defaults to <c>20</c> seconds.
    /// </summary>
    public virtual TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>
    ///     Gets or sets how long the shard waits for each payload of the gateway handshake,
    ///     i.e. everything from connecting until the session is ready, before it reconnects.
    ///     Defaults to <c>30</c> seconds.
    /// </summary>
    public virtual TimeSpan HandshakeTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    ///     Gets or sets the longest delay between two attempts to reconnect.
    ///     The delay doubles from one second with each connection that fails in a row.
    ///     Defaults to <c>60</c> seconds.
    /// </summary>
    public virtual TimeSpan MaximumReconnectDelay { get; set; } = TimeSpan.FromSeconds(60);

    public DefaultShardConfiguration Clone()
    {
        var @this = (DefaultShardConfiguration) MemberwiseClone();
        @this.Presence = Presence?.Clone();
        return @this;
    }
}

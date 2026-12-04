using System;
using System.Net.WebSockets;
using Microsoft.Extensions.Options;

namespace Disqord.WebSocket.Default;

public class DefaultWebSocketClientFactory : IWebSocketClientFactory
{
    private readonly Action<ClientWebSocketOptions>? _clientConfiguration;

    public DefaultWebSocketClientFactory(
        IOptions<DefaultWebSocketClientFactoryConfiguration> options)
    {
        var configuration = options.Value;
        _clientConfiguration = configuration.ClientConfiguration;
    }

    public virtual IWebSocketClient CreateClient()
    {
        var ws = new ClientWebSocket();
        // KeepAliveTimeout is deliberately left unset: .NET only reads the pong while a receive is pending,
        // which the gateway does not keep while it handles a payload, so it would abort healthy connections.
        // Dead connections are detected by the gateway heartbeats instead.
        ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(10);

        _clientConfiguration?.Invoke(ws.Options);

        return new DefaultWebSocketClient(ws);
    }
}

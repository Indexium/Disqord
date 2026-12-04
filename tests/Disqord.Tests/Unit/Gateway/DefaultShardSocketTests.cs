using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Disqord.Gateway.Api;
using Disqord.Gateway.Api.Default;
using Disqord.Serialization.Json.Default;
using Disqord.WebSocket.Default;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NetWebSocket = System.Net.WebSockets.WebSocket;
using NetWebSocketCloseStatus = System.Net.WebSockets.WebSocketCloseStatus;
using NetWebSocketMessageType = System.Net.WebSockets.WebSocketMessageType;

namespace Disqord.Tests.Unit.Gateway;

/// <summary>
///     Runs the shard through the actual gateway and web socket client against a gateway server on the loopback interface.
/// </summary>
[Parallelizable(ParallelScope.All)]
public class DefaultShardSocketTests
{
    [Test]
    public async Task ServerClosesTheSocketWithARecoverableCode_ResumesOverANewSocket()
    {
        await using var fixture = new Fixture();
        var connection = await fixture.IdentifyAsync();

        await connection.CloseAsync(4000);
        var resume = await fixture.ResumeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(resume.GetProperty("session_id").GetString(), Is.EqualTo("session-1"));
            Assert.That(resume.GetProperty("seq").GetInt32(), Is.EqualTo(1));
            Assert.That(fixture.Shard.LastCloseCode, Is.EqualTo(4000));
        });
    }

    [Test]
    public async Task ServerClosesTheSocketWithSessionTimedOut_IdentifiesOverANewSocket()
    {
        await using var fixture = new Fixture();
        var connection = await fixture.IdentifyAsync();

        await connection.CloseAsync(4009);
        await fixture.IdentifyAsync("session-2");

        Assert.That(fixture.Log.Count("SessionInvalidated:session-1"), Is.EqualTo(1));
    }

    [Test]
    public async Task ServerDropsTheSocket_ResumesOverANewSocket()
    {
        await using var fixture = new Fixture();
        var connection = await fixture.IdentifyAsync();

        connection.Abort();
        var resume = await fixture.ResumeAsync();

        Assert.That(resume.GetProperty("session_id").GetString(), Is.EqualTo("session-1"));
    }

    [Test]
    public async Task ServerGoesSilent_ReconnectsWithoutWaitingForTheCloseHandshake()
    {
        await using var fixture = new Fixture();
        var connection = await fixture.IdentifyAsync(heartbeatInterval: 200);

        // Neither the heartbeats nor the close frame of the shard are answered from here on.
        connection.GoSilent();
        var resume = await fixture.ResumeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(resume.GetProperty("session_id").GetString(), Is.EqualTo("session-1"));
            Assert.That(fixture.Logs.TimeOf("The gateway did not acknowledge the last heartbeat"), Is.Not.Null, fixture.Logs.ToString());
        });
    }

    [Test]
    public async Task Stop_ClosesTheSocketNormally()
    {
        await using var fixture = new Fixture();
        var connection = await fixture.IdentifyAsync();

        fixture.Stop();

        Assert.That(await connection.ClientCloseStatus.WaitAsync(TestWait.Timeout), Is.EqualTo(1000));
        Assert.That(() => fixture.RunTask.WaitAsync(TestWait.Timeout), Throws.InstanceOf<OperationCanceledException>());
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public CallLog Log { get; } = new();

        public RecordingLoggerFactory Logs { get; } = new();

        public DefaultShard Shard { get; }

        public Task RunTask { get; }

        private readonly LoopbackGatewayServer _server = new();
        private readonly CancellationTokenSource _cts = new();

        public Fixture()
        {
            var serializer = new DefaultJsonSerializer();
            Shard = new DefaultShard(
                new ShardId(0, 1),
                Options.Create(new DefaultShardConfiguration
                {
                    MaximumReconnectDelay = TimeSpan.FromMilliseconds(20)
                }),
                Logs,
                new FakeGatewayApiClient(serializer, new FakeShardCoordinator(Log)),
                new DefaultGatewayRateLimiter(Options.Create(new DefaultGatewayRateLimiterConfiguration()), NullLoggerFactory.Instance),
                new DefaultGatewayHeartbeater(Options.Create(new DefaultGatewayHeartbeaterConfiguration())),
                new DefaultGateway(
                    Options.Create(new DefaultGatewayConfiguration()),
                    serializer,
                    new DefaultWebSocketClientFactory(Options.Create(new DefaultWebSocketClientFactoryConfiguration()))));

            RunTask = Task.Run(() => Shard.RunAsync(_server.Uri, _cts.Token));
        }

        public void Stop() => _cts.Cancel();

        public async Task<ServerConnection> IdentifyAsync(string sessionId = "session-1", int heartbeatInterval = 60_000)
        {
            var connection = await _server.NextConnectionAsync();
            await connection.SendAsync("{\"op\":10,\"d\":{\"heartbeat_interval\":" + heartbeatInterval + "}}");
            await connection.NextReceivedAsync(GatewayPayloadOperation.Identify);
            await connection.SendAsync("{\"op\":0,\"s\":1,\"t\":\"READY\",\"d\":{\"session_id\":\"" + sessionId + "\",\"resume_gateway_url\":\"" + _server.Uri + "\"}}");
            await TestWait.UntilAsync(() => Shard.State == ShardState.Ready && Shard.SessionId == sessionId, $"the shard is ready on {sessionId}");
            return connection;
        }

        /// <returns>
        ///     The data of the resume payload the shard sent.
        /// </returns>
        public async Task<JsonElement> ResumeAsync()
        {
            var connection = await _server.NextConnectionAsync();
            await connection.SendAsync("{\"op\":10,\"d\":{\"heartbeat_interval\":60000}}");
            var resume = await connection.NextReceivedAsync(GatewayPayloadOperation.Resume);
            await connection.SendAsync("{\"op\":0,\"s\":2,\"t\":\"RESUMED\",\"d\":{}}");
            await TestWait.UntilAsync(() => Shard.State == ShardState.Ready && Shard.ResumeCount == 1, "the shard resumed");
            return resume.GetProperty("d");
        }

        public async ValueTask DisposeAsync()
        {
            _cts.Cancel();
            try
            {
                await RunTask.WaitAsync(TestWait.Timeout);
            }
            catch
            { }

            await Shard.DisposeAsync();
            _server.Dispose();
            _cts.Dispose();
        }
    }

    private sealed class LoopbackGatewayServer : IDisposable
    {
        public Uri Uri { get; }

        private readonly HttpListener _listener = new();
        private readonly Channel<ServerConnection> _connections = Channel.CreateUnbounded<ServerConnection>();

        public LoopbackGatewayServer()
        {
            var portListener = new TcpListener(IPAddress.Loopback, 0);
            portListener.Start();
            var port = ((IPEndPoint) portListener.LocalEndpoint).Port;
            portListener.Stop();

            _listener.Prefixes.Add($"http://localhost:{port}/");
            _listener.Start();
            Uri = new Uri($"ws://localhost:{port}/");
            _ = Task.Run(AcceptAsync);
        }

        public async Task<ServerConnection> NextConnectionAsync()
        {
            using var cts = new CancellationTokenSource(TestWait.Timeout);
            try
            {
                return await _connections.Reader.ReadAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                Assert.Fail("Timed out waiting for the shard to connect.");
                throw;
            }
        }

        private async Task AcceptAsync()
        {
            try
            {
                while (true)
                {
                    var context = await _listener.GetContextAsync();
                    var webSocketContext = await context.AcceptWebSocketAsync(null);
                    _connections.Writer.TryWrite(new ServerConnection(webSocketContext.WebSocket));
                }
            }
            catch
            {
                // The listener was stopped.
            }
        }

        public void Dispose()
        {
            _listener.Close();
        }
    }

    private sealed class ServerConnection
    {
        /// <summary>
        ///     The status the shard closed the socket with.
        /// </summary>
        public Task<int?> ClientCloseStatus => _clientCloseStatusTcs.Task;

        private readonly NetWebSocket _webSocket;
        private readonly Channel<JsonElement> _received = Channel.CreateUnbounded<JsonElement>();
        private readonly TaskCompletionSource<int?> _clientCloseStatusTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private volatile bool _isSilent;

        public ServerConnection(NetWebSocket webSocket)
        {
            _webSocket = webSocket;
            _ = Task.Run(ReceiveAsync);
        }

        public Task SendAsync(string json)
            => _webSocket.SendAsync(Encoding.UTF8.GetBytes(json), NetWebSocketMessageType.Text, true, CancellationToken.None);

        public Task CloseAsync(int closeStatus)
            => _webSocket.CloseOutputAsync((NetWebSocketCloseStatus) closeStatus, null, CancellationToken.None);

        public void Abort()
            => _webSocket.Abort();

        /// <summary>
        ///     Stops reading from the socket, which leaves everything the shard sends unanswered, its close frame included.
        /// </summary>
        public void GoSilent()
            => _isSilent = true;

        public async Task<JsonElement> NextReceivedAsync(GatewayPayloadOperation operation)
        {
            using var cts = new CancellationTokenSource(TestWait.Timeout);
            try
            {
                while (true)
                {
                    var payload = await _received.Reader.ReadAsync(cts.Token);
                    if (payload.GetProperty("op").GetInt32() == (int) operation)
                        return payload;
                }
            }
            catch (OperationCanceledException)
            {
                Assert.Fail($"Timed out waiting for the shard to send {operation}.");
                throw;
            }
        }

        private async Task ReceiveAsync()
        {
            var buffer = new byte[8192];
            try
            {
                while (!_isSilent)
                {
                    using var stream = new MemoryStream();
                    while (true)
                    {
                        var result = await _webSocket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                        if (result.MessageType == NetWebSocketMessageType.Close)
                        {
                            _clientCloseStatusTcs.TrySetResult((int?) result.CloseStatus);
                            await _webSocket.CloseOutputAsync(result.CloseStatus ?? NetWebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
                            return;
                        }

                        stream.Write(buffer, 0, result.Count);
                        if (result.EndOfMessage)
                            break;
                    }

                    _received.Writer.TryWrite(JsonDocument.Parse(stream.ToArray()).RootElement);
                }
            }
            catch
            {
                _clientCloseStatusTcs.TrySetResult(null);
            }
        }
    }
}

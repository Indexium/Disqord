using System.Text;
using System.Threading.Channels;
using Disqord.Gateway;
using Disqord.Gateway.Api;
using Disqord.Gateway.Api.Default;
using Disqord.Gateway.Api.Models;
using Disqord.Serialization.Json;
using Disqord.Serialization.Json.Default;
using Disqord.WebSocket;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Qommon.Events;

namespace Disqord.Tests.Unit.Gateway;

internal static class TestWait
{
    // The example token of the Discord documentation.
    public const string BotToken = "MjM4NDk0NzU2NTIxMzc3Nzky.CunGFQ.wUILz7z6HoJzVeq6pyHPmVgQgV4";

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    public static async Task UntilAsync(Func<bool> condition, string description)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail($"Timed out waiting until {description}.");
            }

            await Task.Delay(10);
        }
    }
}

/// <summary>
///     Keeps what the shard logged, with the time since the factory was created.
/// </summary>
internal sealed class RecordingLoggerFactory : ILoggerFactory, ILogger
{
    private readonly System.Diagnostics.Stopwatch _stopwatch = System.Diagnostics.Stopwatch.StartNew();
    private readonly List<(TimeSpan Elapsed, string Message)> _messages = new();

    public (TimeSpan Elapsed, string Message)[] Messages
    {
        get
        {
            lock (_messages)
            {
                return _messages.ToArray();
            }
        }
    }

    /// <summary>
    ///     Gets when the first message containing the text was logged.
    /// </summary>
    public TimeSpan? TimeOf(string text)
    {
        foreach (var (elapsed, message) in Messages)
        {
            if (message.Contains(text))
                return elapsed;
        }

        return null;
    }

    public override string ToString()
        => string.Join(Environment.NewLine, Messages.Select(x => $"{(int) x.Elapsed.TotalMilliseconds,6}ms {x.Message}"));

    public ILogger CreateLogger(string categoryName) => this;

    public void AddProvider(ILoggerProvider provider)
    { }

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        lock (_messages)
        {
            _messages.Add((_stopwatch.Elapsed, $"[{logLevel}] {formatter(state, exception)}{(exception != null ? $" ({exception.GetType().Name}: {exception.Message})" : "")}"));
        }
    }

    public void Dispose()
    { }
}

/// <summary>
///     The calls the fakes received, in order.
/// </summary>
internal sealed class CallLog
{
    private readonly List<string> _calls = new();

    public void Add(string call)
    {
        lock (_calls)
        {
            _calls.Add(call);
        }
    }

    public string[] Snapshot()
    {
        lock (_calls)
        {
            return _calls.ToArray();
        }
    }

    public int Count(string call)
    {
        lock (_calls)
        {
            return _calls.Count(x => x == call);
        }
    }

    public int IndexOf(string call, int occurrence = 1)
    {
        lock (_calls)
        {
            for (var i = 0; i < _calls.Count; i++)
            {
                if (_calls[i] == call && --occurrence == 0)
                    return i;
            }

            return -1;
        }
    }
}

/// <summary>
///     A gateway connection the test plays the Discord side of.
/// </summary>
internal sealed class FakeGatewayConnection
{
    public Uri Uri { get; }

    /// <summary>
    ///     The status the shard closed the connection with.
    /// </summary>
    public int? CloseStatus { get; private set; }

    public Task Closed => _closedTcs.Task;

    /// <summary>
    ///     The operations of the payloads the shard sent through the connection, in order.
    /// </summary>
    public GatewayPayloadOperation[] SentOperations
    {
        get
        {
            lock (_sentOperations)
            {
                return _sentOperations.ToArray();
            }
        }
    }

    private readonly IJsonSerializer _serializer;
    private readonly List<GatewayPayloadOperation> _sentOperations = new();
    private readonly Channel<object> _incoming = Channel.CreateUnbounded<object>();
    private readonly Channel<GatewayPayloadJsonModel> _sent = Channel.CreateUnbounded<GatewayPayloadJsonModel>();
    private readonly TaskCompletionSource _closedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public FakeGatewayConnection(Uri uri, IJsonSerializer serializer)
    {
        Uri = uri;
        _serializer = serializer;
    }

    public void Receive(string json)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        _incoming.Writer.TryWrite(_serializer.Deserialize<GatewayPayloadJsonModel>(stream)!);
    }

    public void Hello(int heartbeatInterval = 60_000)
        => Receive("{\"op\":10,\"d\":{\"heartbeat_interval\":" + heartbeatInterval + "}}");

    public void Ready(string sessionId, string? resumeGatewayUrl = null, int sequence = 1)
    {
        var data = "\"session_id\":\"" + sessionId + "\"";
        if (resumeGatewayUrl != null)
        {
            data += ",\"resume_gateway_url\":\"" + resumeGatewayUrl + "\"";
        }

        Dispatch("READY", sequence, data);
    }

    public void Resumed(int sequence)
        => Dispatch("RESUMED", sequence);

    public void Dispatch(string name, int sequence, string data = "")
        => Receive("{\"op\":0,\"s\":" + sequence + ",\"t\":\"" + name + "\",\"d\":{" + data + "}}");

    public void InvalidSession(bool resumable)
        => Receive("{\"op\":9,\"d\":" + (resumable ? "true" : "false") + "}");

    public void RequestReconnect()
        => Receive("""{"op":7,"d":null}""");

    public void AcknowledgeHeartbeat()
        => Receive("""{"op":11}""");

    /// <summary>
    ///     Closes the connection from the Discord side.
    /// </summary>
    public void Close(int? closeStatus, string? closeMessage = null)
        => _incoming.Writer.TryWrite(new WebSocketClosedException(closeStatus, closeMessage));

    /// <summary>
    ///     Makes the next receive of the shard throw.
    /// </summary>
    public void Fail(Exception exception)
        => _incoming.Writer.TryWrite(exception);

    public async Task<GatewayPayloadJsonModel> NextSentAsync(GatewayPayloadOperation operation)
    {
        using var cts = new CancellationTokenSource(TestWait.Timeout);
        try
        {
            while (true)
            {
                var payload = await _sent.Reader.ReadAsync(cts.Token);
                if (payload.Op == operation)
                    return payload;
            }
        }
        catch (OperationCanceledException)
        {
            Assert.Fail($"Timed out waiting for the shard to send {operation}.");
            throw;
        }
    }

    internal async ValueTask<GatewayPayloadJsonModel> ReceiveAsync(CancellationToken cancellationToken)
    {
        // As with an actual socket, what already arrived is there to be read.
        if (!_incoming.Reader.TryRead(out var item))
        {
            item = await _incoming.Reader.ReadAsync(cancellationToken);
        }

        if (item is Exception exception)
            throw exception;

        return (GatewayPayloadJsonModel) item;
    }

    internal void Send(GatewayPayloadJsonModel payload)
    {
        lock (_sentOperations)
        {
            _sentOperations.Add(payload.Op);
        }

        _sent.Writer.TryWrite(payload);
    }

    internal void OnClosed(int closeStatus)
    {
        CloseStatus = closeStatus;
        _closedTcs.TrySetResult();
    }
}

internal sealed class FakeGateway : IGateway
{
    public ILogger Logger => NullLogger.Instance;

    public int Version => 10;

    public IShard Shard { get; private set; } = null!;

    public IJsonSerializer Serializer { get; }

    public IWebSocketClientFactory WebSocketClientFactory => throw new NotSupportedException();

    /// <summary>
    ///     Invoked for each connection attempt with its 1-based number. Throwing fails the attempt.
    /// </summary>
    public Func<int, Uri, CancellationToken, Task>? Connecting { get; set; }

    /// <summary>
    ///     Invoked for each payload before it is sent. Lets a test stall or fail the send.
    /// </summary>
    public Func<GatewayPayloadJsonModel, CancellationToken, Task>? Sending { get; set; }

    public Uri[] ConnectUris
    {
        get
        {
            lock (_connectUris)
            {
                return _connectUris.ToArray();
            }
        }
    }

    public bool IsDisposed { get; private set; }

    private readonly CallLog _log;
    private readonly List<Uri> _connectUris = new();
    private readonly Channel<FakeGatewayConnection> _connections = Channel.CreateUnbounded<FakeGatewayConnection>();
    private volatile FakeGatewayConnection? _connection;

    public FakeGateway(IJsonSerializer serializer, CallLog log)
    {
        Serializer = serializer;
        _log = log;
    }

    public void Bind(IShard value)
    {
        Shard = value;
    }

    public async Task<FakeGatewayConnection> NextConnectionAsync()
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

    public async ValueTask ConnectAsync(Uri uri, CancellationToken cancellationToken)
    {
        int attempt;
        lock (_connectUris)
        {
            _connectUris.Add(uri);
            attempt = _connectUris.Count;
        }

        _log.Add("Connect");
        if (Connecting != null)
        {
            await Connecting(attempt, uri, cancellationToken);
        }

        var connection = new FakeGatewayConnection(uri, Serializer);
        _connection = connection;
        _connections.Writer.TryWrite(connection);
    }

    public ValueTask CloseAsync(int closeStatus, string? closeMessage, CancellationToken cancellationToken)
    {
        var connection = Interlocked.Exchange(ref _connection, null);
        connection?.OnClosed(closeStatus);
        return default;
    }

    public async ValueTask SendAsync(GatewayPayloadJsonModel payload, CancellationToken cancellationToken)
    {
        if (Sending != null)
        {
            await Sending(payload, cancellationToken);
        }

        // As with the actual web socket, the payload goes through whichever connection is there once the send gets its turn.
        var connection = _connection ?? throw new WebSocketClosedException(null, "The web socket is not connected.");
        connection.Send(payload);
    }

    public ValueTask<GatewayPayloadJsonModel> ReceiveAsync(CancellationToken cancellationToken)
    {
        var connection = _connection ?? throw new WebSocketClosedException(null, "The web socket is not connected.");
        return connection.ReceiveAsync(cancellationToken);
    }

    public ValueTask DisposeAsync()
    {
        IsDisposed = true;
        return default;
    }
}

internal sealed class FakeShardCoordinator : IShardCoordinator
{
    public ILogger Logger => NullLogger.Instance;

    public bool HasDynamicShardSets { get; set; }

    /// <summary>
    ///     Provides the shard set for each request, given the 1-based number of the request.
    /// </summary>
    public Func<int, ShardSet> ShardSetProvider { get; set; } = _ => ShardSet.FromCount(1);

    /// <summary>
    ///     When set, identifying waits for this to be released.
    /// </summary>
    public SemaphoreSlim? IdentifyGate { get; set; }

    public int ShardSetRequests => _shardSetRequests;

    private readonly CallLog _log;
    private int _shardSetRequests;

    public FakeShardCoordinator(CallLog log)
    {
        _log = log;
    }

    public ValueTask<ShardSet> GetShardSetAsync(CancellationToken stoppingToken)
    {
        return new(ShardSetProvider(Interlocked.Increment(ref _shardSetRequests)));
    }

    public ValueTask OnShardSetInvalidated(CancellationToken stoppingToken)
    {
        _log.Add("ShardSetInvalidated");
        return default;
    }

    public async ValueTask WaitToIdentifyShardAsync(ShardId shardId, CancellationToken stoppingToken)
    {
        _log.Add("WaitToIdentify");
        if (IdentifyGate != null)
        {
            await IdentifyGate.WaitAsync(stoppingToken);
        }
    }

    public ValueTask OnShardIdentifySent(ShardId shardId, CancellationToken stoppingToken)
    {
        _log.Add("IdentifySent");
        return default;
    }

    public ValueTask OnShardReady(ShardId shardId, string sessionId, CancellationToken stoppingToken)
    {
        _log.Add($"Ready:{sessionId}");
        return default;
    }

    public ValueTask OnShardSessionInvalidated(ShardId shardId, string sessionId, CancellationToken stoppingToken)
    {
        _log.Add($"SessionInvalidated:{sessionId}");
        return default;
    }

    public ValueTask OnShardDisconnected(ShardId shardId, Exception? exception, string? sessionId, CancellationToken stoppingToken)
    {
        _log.Add($"Disconnected:{sessionId}");
        return default;
    }

    public ValueTask OnShardStateUpdated(ShardId shardId, ShardState oldState, ShardState newState, CancellationToken stoppingToken)
    {
        _log.Add($"State:{newState}");
        return default;
    }
}

internal sealed class FakeGatewayApiClient : IGatewayApiClient
{
    public ILogger Logger => NullLogger.Instance;

    public Token Token { get; } = Token.Bot(TestWait.BotToken);

    public IJsonSerializer Serializer { get; }

    public IShardCoordinator ShardCoordinator { get; }

    public IShardFactory ShardFactory => throw new NotSupportedException();

    public IReadOnlyDictionary<ShardId, IShard> Shards { get; } = new Dictionary<ShardId, IShard>();

    public CancellationToken StoppingToken => default;

    public AsynchronousEvent<GatewayDispatchReceivedEventArgs> DispatchReceivedEvent { get; } = new();

    public FakeGatewayApiClient(IJsonSerializer serializer, IShardCoordinator shardCoordinator)
    {
        Serializer = serializer;
        ShardCoordinator = shardCoordinator;
    }

    public Task RunAsync(Uri? initialUri, CancellationToken stoppingToken) => throw new NotSupportedException();
}

/// <summary>
///     Runs a <see cref="DefaultShard"/> with its actual heartbeater and rate-limiter against a <see cref="FakeGateway"/>.
/// </summary>
internal sealed class ShardHarness : IAsyncDisposable
{
    public const string ResumeGatewayUrl = "wss://resume.test";

    public CallLog Log { get; } = new();

    public RecordingLoggerFactory Logs { get; } = new();

    public FakeGateway Gateway { get; }

    public FakeShardCoordinator Coordinator { get; }

    public FakeGatewayApiClient ApiClient { get; }

    public DefaultShard Shard { get; }

    public Task RunTask { get; private set; } = Task.CompletedTask;

    private readonly CancellationTokenSource _cts = new();

    public ShardHarness(Action<DefaultShardConfiguration>? configure = null)
    {
        var serializer = new DefaultJsonSerializer();
        Gateway = new FakeGateway(serializer, Log);
        Coordinator = new FakeShardCoordinator(Log);

        var configuration = new DefaultShardConfiguration
        {
            ConnectTimeout = TimeSpan.FromSeconds(5),
            HandshakeTimeout = TimeSpan.FromSeconds(5),

            // Keeps the reconnect backoff out of the way.
            MaximumReconnectDelay = TimeSpan.FromMilliseconds(20)
        };

        configure?.Invoke(configuration);

        ApiClient = new FakeGatewayApiClient(serializer, Coordinator);
        Shard = new DefaultShard(
            new ShardId(0, 1),
            Options.Create(configuration),
            Logs,
            ApiClient,
            new DefaultGatewayRateLimiter(Options.Create(new DefaultGatewayRateLimiterConfiguration()), NullLoggerFactory.Instance),
            new DefaultGatewayHeartbeater(Options.Create(new DefaultGatewayHeartbeaterConfiguration())),
            Gateway);
    }

    public void Start()
    {
        RunTask = Task.Run(() => Shard.RunAsync(null, _cts.Token));
    }

    public void Stop()
    {
        _cts.Cancel();
    }

    /// <summary>
    ///     Plays the gateway's side of the next connection up to the shard being ready on a new session.
    /// </summary>
    public async Task<FakeGatewayConnection> IdentifyAsync(string sessionId = "session-1", string? resumeGatewayUrl = ResumeGatewayUrl, int heartbeatInterval = 60_000)
    {
        var connection = await Gateway.NextConnectionAsync();
        connection.Hello(heartbeatInterval);
        await connection.NextSentAsync(GatewayPayloadOperation.Identify);
        connection.Ready(sessionId, resumeGatewayUrl);
        await TestWait.UntilAsync(() => Shard.State == ShardState.Ready && Shard.SessionId == sessionId, $"the shard is ready on {sessionId}");
        return connection;
    }

    /// <summary>
    ///     Plays the gateway's side of the next connection up to the shard having resumed its session.
    /// </summary>
    public async Task<(FakeGatewayConnection Connection, ResumeJsonModel Resume)> ResumeAsync(int sequence = 100)
    {
        var resumeCount = Shard.ResumeCount;
        var connection = await Gateway.NextConnectionAsync();
        connection.Hello();
        var payload = await connection.NextSentAsync(GatewayPayloadOperation.Resume);
        connection.Resumed(sequence);
        await TestWait.UntilAsync(() => Shard.State == ShardState.Ready && Shard.ResumeCount == resumeCount + 1, "the shard resumed");
        return (connection, (ResumeJsonModel) payload.D!);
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
        _cts.Dispose();
    }
}

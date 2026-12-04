using System;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Disqord.Gateway.Api.Models;
using Disqord.Serialization.Json;
using Disqord.Utilities.Threading;
using Disqord.WebSocket;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Qommon;

namespace Disqord.Gateway.Api.Default;

public class DefaultShard : IShard
{
    /// <inheritdoc/>
    public ShardId Id { get; }

    /// <inheritdoc/>
    public GatewayIntents Intents { get; }

    /// <inheritdoc/>
    public GatewayCapabilities Capabilities { get; }

    /// <inheritdoc/>
    public int LargeGuildThreshold { get; }

    /// <inheritdoc/>
    public UpdatePresenceJsonModel? Presence { get; set; }

    /// <inheritdoc/>
    public ILogger Logger { get; }

    /// <inheritdoc/>
    public IGatewayApiClient ApiClient { get; }

    /// <inheritdoc/>
    public IJsonSerializer Serializer { get; }

    /// <inheritdoc/>
    public IGatewayRateLimiter RateLimiter { get; }

    /// <inheritdoc/>
    public IGatewayHeartbeater Heartbeater { get; }

    /// <inheritdoc/>
    public IGateway Gateway { get; }

    /// <inheritdoc/>
    public string? SessionId { get; private set; }

    /// <inheritdoc/>
    public int? Sequence
    {
        get
        {
            var sequence = _sequence;
            return sequence != NoSequence
                ? sequence
                : null;
        }
        private set => _sequence = value ?? NoSequence;
    }

    /// <inheritdoc/>
    public Uri? ResumeUri { get; private set; }

    /// <inheritdoc/>
    public ShardState State
    {
        get
        {
            lock (_stateLock)
            {
                return _state;
            }
        }
    }

    /// <inheritdoc/>
    public CancellationToken StoppingToken { get; private set; }

    /// <inheritdoc/>
    public DateTimeOffset? LastConnectedAt => ToDateTimeOffset(Interlocked.Read(ref _lastConnectedTicks));

    /// <inheritdoc/>
    public DateTimeOffset? LastReadyAt => ToDateTimeOffset(Interlocked.Read(ref _lastReadyTicks));

    /// <inheritdoc/>
    public int ReconnectCount => Math.Max(Volatile.Read(ref _connectionGeneration) - 1, 0);

    /// <inheritdoc/>
    public int ResumeCount => _resumeCount;

    /// <inheritdoc/>
    public int? LastCloseCode
    {
        get
        {
            var closeCode = _lastCloseCode;
            return closeCode != NoCloseCode
                ? closeCode
                : null;
        }
    }

    private const int NoSequence = -1;
    private const int NoCloseCode = -1;
    private const long NoTicks = -1;

    // Any close status other than 1000 and 1001 lets Discord keep the session for a resume.
    private const int ResumableCloseStatus = 4000;
    private const int NormalCloseStatus = 1000;

    // The amount of connections in a row that have to fail before the resume gateway is given up on.
    private const int ResumeUriFailureLimit = 3;

    // How long a session has to stay ready for its connection to count as a healthy one.
    private static readonly TimeSpan HealthyDuration = TimeSpan.FromSeconds(10);

    private readonly TimeSpan _connectTimeout;
    private readonly TimeSpan _handshakeTimeout;
    private readonly TimeSpan _maximumReconnectDelay;

    private readonly object _stateLock = new();
    private readonly Cts _stoppedCts = new();
    private readonly CancellationToken _stoppedToken;
    private ShardState _state;
    private Tcs? _readyTcs;
    private int _readyGeneration;
    private volatile int _sequence = NoSequence;
    private ExceptionDispatchInfo? _stopExceptionInfo;

    // Cancelled to drop the current connection without stopping the shard.
    private Cts? _connectionCts;

    // Set by Reconnect(): whether the dropped connection's session should be resumed.
    private bool? _reconnectResumes;

    // Incremented with each connection, which is also when the rate-limiter is reset.
    private int _connectionGeneration;

    // The amount of payloads that passed the ready check of their session and are being sent.
    private int _readySends;

    private bool _holdsIdentifySlot;
    private long _lastConnectedTicks = NoTicks;
    private long _lastReadyTicks = NoTicks;
    private volatile int _resumeCount;
    private volatile int _lastCloseCode = NoCloseCode;

    public DefaultShard(
        ShardId id,
        IOptions<DefaultShardConfiguration> options,
        ILoggerFactory loggerFactory,
        IGatewayApiClient apiClient,
        IGatewayRateLimiter rateLimiter,
        IGatewayHeartbeater heartbeater,
        IGateway gateway)
    {
        Id = id;
        var configuration = options.Value;
        Intents = configuration.Intents;
        Capabilities = configuration.Capabilities;
        LargeGuildThreshold = configuration.LargeGuildThreshold;
        Presence = configuration.Presence;
        _connectTimeout = configuration.ConnectTimeout;
        _handshakeTimeout = configuration.HandshakeTimeout;
        _maximumReconnectDelay = configuration.MaximumReconnectDelay;
        _stoppedToken = _stoppedCts.Token;
        Logger = loggerFactory.CreateLogger($"Shard #{id.Index}");
        ApiClient = apiClient;
        Serializer = apiClient.Serializer;
        RateLimiter = rateLimiter;
        rateLimiter.Bind(this);
        Heartbeater = heartbeater;
        heartbeater.Bind(this);
        Gateway = gateway;
        gateway.Bind(this);
    }

    /// <inheritdoc/>
    public async Task SendAsync(GatewayPayloadJsonModel payload, CancellationToken cancellationToken = default)
    {
        Guard.IsNotNull(payload);

        if (!RequiresReady(payload.Op))
        {
            await InternalSendAsync(payload, null, cancellationToken).ConfigureAwait(false);
            return;
        }

        var minimumReadyGeneration = 0;
        while (true)
        {
            var readyGeneration = await InternalWaitForReadyAsync(minimumReadyGeneration, cancellationToken).ConfigureAwait(false);
            try
            {
                if (await InternalSendAsync(payload, readyGeneration, cancellationToken).ConfigureAwait(false))
                    return;

                Logger.LogDebug("The session ended before payload {0} could be sent. Retrying after the next ready session...", payload.Op);
            }
            catch (WebSocketClosedException ex) when (IsRecoverable(ex))
            {
                Logger.LogDebug(ex, "The connection was closed while sending payload: {0}. Retrying after the next ready session...", payload.Op);
            }

            minimumReadyGeneration = readyGeneration + 1;
        }
    }

    /// <summary>
    ///     Sends the payload, unless it is bound to a ready session that ended while it waited for the rate-limit.
    /// </summary>
    private async Task<bool> InternalSendAsync(GatewayPayloadJsonModel payload, int? readyGeneration, CancellationToken cancellationToken)
    {
        await RateLimiter.WaitAsync(payload.Op, cancellationToken).ConfigureAwait(false);

        // Read after the wait: a reconnect resets the rate-limiter, which is what lets the payloads queued up for it through,
        // and the slot such a payload took is one of the new connection.
        var connectionGeneration = Volatile.Read(ref _connectionGeneration);
        if (readyGeneration != null)
        {
            Interlocked.Increment(ref _readySends);
        }

        try
        {
            // Those payloads must not go out before the new session is ready,
            // as the gateway would close the connection for not being authenticated.
            if (readyGeneration != null && !IsReady(readyGeneration.Value))
            {
                ReleaseRateLimit(payload.Op, connectionGeneration);
                return false;
            }

            Logger.LogTrace("Sending payload: {0}.", payload.Op);
            await Gateway.SendAsync(payload, cancellationToken).ConfigureAwait(false);
            RateLimiter.NotifyCompletion(payload.Op);
            return true;
        }
        catch (Exception ex)
        {
            ReleaseRateLimit(payload.Op, connectionGeneration);

            if (ex is not OperationCanceledException and not WebSocketClosedException)
            {
                Logger.LogError(ex, "An exception occurred while sending payload: {0}.", payload.Op);
            }

            throw;
        }
        finally
        {
            if (readyGeneration != null)
            {
                Interlocked.Decrement(ref _readySends);
            }
        }
    }

    private void ReleaseRateLimit(GatewayPayloadOperation operation, int connectionGeneration)
    {
        // A slot taken on a previous connection is already back: the rate-limiter was reset since.
        if (connectionGeneration == Volatile.Read(ref _connectionGeneration))
        {
            RateLimiter.Release(operation);
        }
    }

    private static bool RequiresReady(GatewayPayloadOperation operation)
    {
        return operation is GatewayPayloadOperation.UpdatePresence
            or GatewayPayloadOperation.UpdateVoiceState
            or GatewayPayloadOperation.RequestMembers;
    }

    private static bool IsRecoverable(WebSocketClosedException exception)
    {
        return exception.CloseStatus == null || ((GatewayCloseCode) exception.CloseStatus.Value).IsRecoverable();
    }

    private bool IsReady(int readyGeneration)
    {
        lock (_stateLock)
        {
            return _state == ShardState.Ready && _readyGeneration == readyGeneration;
        }
    }

    /// <inheritdoc/>
    public Task WaitForReadyAsync(CancellationToken cancellationToken)
    {
        lock (_stateLock)
        {
            if (_stopExceptionInfo != null)
            {
                return Task.FromException(_stopExceptionInfo.SourceException);
            }

            if (_state == ShardState.Ready)
            {
                return Task.CompletedTask;
            }

            return (_readyTcs ??= new()).Task.WaitAsync(cancellationToken);
        }
    }

    private async Task<int> InternalWaitForReadyAsync(int minimumReadyGeneration, CancellationToken cancellationToken)
    {
        lock (_stateLock)
        {
            _stopExceptionInfo?.Throw();
        }

        using (var cts = Cts.Linked(cancellationToken, _stoppedToken))
        {
            while (true)
            {
                Task readyTask;
                lock (_stateLock)
                {
                    _stopExceptionInfo?.Throw();

                    if (_state == ShardState.Ready && _readyGeneration >= minimumReadyGeneration)
                    {
                        return _readyGeneration;
                    }

                    readyTask = (_readyTcs ??= new()).Task;
                }

                try
                {
                    await readyTask.WaitAsync(cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cts.Token.IsCancellationRequested)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    lock (_stateLock)
                    {
                        _stopExceptionInfo?.Throw();
                    }

                    throw;
                }
            }
        }
    }

    /// <inheritdoc/>
    public bool Reconnect(bool resume = true)
    {
        Cts? connectionCts;
        lock (_stateLock)
        {
            connectionCts = _connectionCts;
            if (connectionCts == null)
            {
                return false;
            }

            // A request that drops the session wins over one that keeps it.
            _reconnectResumes = resume && _reconnectResumes != false;
        }

        try
        {
            connectionCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The connection ended on its own in the meantime.
        }

        return true;
    }

    /// <inheritdoc/>
    public async Task RunAsync(Uri? initialUri, CancellationToken stoppingToken)
    {
        StoppingToken = stoppingToken;
        try
        {
            await InternalRunAsync(initialUri, stoppingToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            SessionId = null;
            ResumeUri = null;
            Sequence = null;
            OnStopped(ex);
            throw;
        }
    }

    private void OnStopped(Exception exception)
    {
        Tcs? readyTcs;
        lock (_stateLock)
        {
            // The first reason is the actual one, e.g. the disposal that follows a stop is not.
            _stopExceptionInfo ??= ExceptionDispatchInfo.Capture(exception);
            readyTcs = _readyTcs;
            _readyTcs = null;
        }

        // Nothing will make the shard ready anymore.
        if (exception is OperationCanceledException canceledException)
        {
            readyTcs?.Cancel(canceledException.CancellationToken);
        }
        else
        {
            readyTcs?.Throw(exception);
        }

        _stoppedCts.Cancel();
    }

    private async Task InternalConnectAsync(Uri? uri, CancellationToken connectionToken)
    {
        await SetStateAsync(ShardState.Connecting, StoppingToken).ConfigureAwait(false);

        if (SessionId == null)
        {
            // A shard that has to identify takes its turn before connecting,
            // so that it never keeps a connection open while waiting for it.
            await AcquireIdentifySlotAsync(connectionToken).ConfigureAwait(false);
        }

        Logger.LogDebug("Connecting to the gateway...");
        using (var cts = Cts.Linked(connectionToken))
        {
            cts.CancelAfter(_connectTimeout);
            try
            {
                // The payloads that passed the ready check of the previous session end with its closed connection first,
                // so that none of them is sent through the new one ahead of its handshake.
                while (Volatile.Read(ref _readySends) != 0)
                {
                    await Task.Delay(1, cts.Token).ConfigureAwait(false);
                }

                await Gateway.ConnectAsync(uri ?? new Uri(Discord.Gateway.DefaultUrl), cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (!connectionToken.IsCancellationRequested)
            {
                throw new WebSocketClosedException(null, "The connection attempt timed out.", ex);
            }
        }

        Logger.LogInformation("Successfully connected.");
        Interlocked.Exchange(ref _lastConnectedTicks, DateTimeOffset.UtcNow.UtcTicks);

        // Discord resets the rate-limit on reconnection
        Interlocked.Increment(ref _connectionGeneration);
        RateLimiter.Reset();

        await SetStateAsync(ShardState.Connected, StoppingToken).ConfigureAwait(false);
    }

    private async Task InternalRunAsync(Uri? uri, CancellationToken stoppingToken)
    {
        // The amount of connections in a row that ended before their session proved to be stable.
        var failures = 0;
        while (true)
        {
            stoppingToken.ThrowIfCancellationRequested();

            if (failures != 0)
            {
                if (failures >= ResumeUriFailureLimit && ResumeUri != null)
                {
                    // The session is kept: the default gateway either resumes it or invalidates it.
                    Logger.LogWarning("The resume gateway failed {0} times in a row, falling back to the default gateway.", failures);
                    ResumeUri = null;
                }

                var reconnectDelay = GetReconnectDelay(failures);
                Logger.LogInformation("Delaying the reconnect for {0}ms.", (int) reconnectDelay.TotalMilliseconds);
                await Task.Delay(reconnectDelay, stoppingToken).ConfigureAwait(false);
            }

            var connectionCts = Cts.Linked(stoppingToken);
            lock (_stateLock)
            {
                _connectionCts = connectionCts;
                _reconnectResumes = null;
            }

            var connectionToken = connectionCts.Token;
            var closeStatus = ResumableCloseStatus;
            var isConnected = false;
            var invalidatesSession = false;
            var identifyDelay = TimeSpan.Zero;
            var readyTimestamp = 0L;
            Exception? exception = null;
            try
            {
                await InternalConnectAsync(ResumeUri ?? uri, connectionToken).ConfigureAwait(false);
                isConnected = true;

                var isReady = false;
                var resuming = false;
                var breakReceive = false;
                while (!breakReceive)
                {
                    GatewayPayloadJsonModel payload;
                    if (isReady)
                    {
                        payload = await Gateway.ReceiveAsync(connectionToken).ConfigureAwait(false);
                    }
                    else
                    {
                        // Until the session is ready every payload is a part of the handshake and expected promptly.
                        // A ready session is watched over by the heartbeater instead.
                        connectionCts.CancelAfter(_handshakeTimeout);
                        try
                        {
                            payload = await Gateway.ReceiveAsync(connectionToken).ConfigureAwait(false);
                        }
                        finally
                        {
                            connectionCts.CancelAfter(Timeout.InfiniteTimeSpan);
                        }
                    }

                    Logger.LogTrace("Received payload: {0}.", payload.Op != GatewayPayloadOperation.Dispatch ? payload.Op : payload.T);
                    switch (payload.Op)
                    {
                        case GatewayPayloadOperation.Dispatch:
                        {
                            if (payload.S != null)
                            {
                                Sequence = payload.S;
                            }

                            switch (payload.T)
                            {
                                case "READY":
                                {
                                    Logger.LogInformation("Successfully identified. The gateway is ready.");

                                    // LINQ is faster here as we avoid double ToType()ing (later in the dispatch handler).
                                    var d = (payload.D as IJsonObject)!;
                                    SessionId = (d["session_id"] as IJsonValue)?.ToType<string>();
                                    var resumeGatewayUrl = d.TryGetValue("resume_gateway_url", out var resumeGatewayUrlNode)
                                        ? (resumeGatewayUrlNode as IJsonValue)?.ToType<string>()
                                        : null;

                                    ResumeUri = resumeGatewayUrl != null
                                        ? new Uri(resumeGatewayUrl)
                                        : null;

                                    Logger.LogTrace("Session ID: {SessionId}, Resume URI: {ResumeUri}.", SessionId, ResumeUri);

                                    isReady = true;
                                    readyTimestamp = Stopwatch.GetTimestamp();
                                    Interlocked.Exchange(ref _lastReadyTicks, DateTimeOffset.UtcNow.UtcTicks);
                                    await SetStateAsync(ShardState.Ready, stoppingToken).ConfigureAwait(false);

                                    var sessionId = SessionId!;
                                    await NotifyCoordinatorAsync(coordinator => coordinator.OnShardReady(Id, sessionId, stoppingToken), nameof(IShardCoordinator.OnShardReady)).ConfigureAwait(false);
                                    break;
                                }
                                case "RESUMED":
                                {
                                    isReady = true;
                                    resuming = false;
                                    readyTimestamp = Stopwatch.GetTimestamp();
                                    Interlocked.Exchange(ref _lastReadyTicks, DateTimeOffset.UtcNow.UtcTicks);
                                    _resumeCount++;
                                    await SetStateAsync(ShardState.Ready, stoppingToken).ConfigureAwait(false);

                                    Logger.LogInformation("The gateway resumed the session.");
                                    break;
                                }
                            }

                            var e = new GatewayDispatchReceivedEventArgs(payload.T!, payload.D!);
                            await ApiClient.DispatchReceivedEvent.InvokeSequential(this, e).ConfigureAwait(false);
                            break;
                        }
                        case GatewayPayloadOperation.Heartbeat:
                        {
                            Logger.LogDebug("The gateway requested a heartbeat.");
                            await Heartbeater.HeartbeatAsync(connectionToken).ConfigureAwait(false);
                            break;
                        }
                        case GatewayPayloadOperation.Reconnect:
                        {
                            Logger.LogInformation("The gateway requested a reconnect.");
                            await SetStateAsync(ShardState.Reconnecting, stoppingToken).ConfigureAwait(false);

                            breakReceive = true;
                            break;
                        }
                        case GatewayPayloadOperation.InvalidSession:
                        {
                            isReady = false;
                            var isResumable = payload.D?.ToType<bool>() ?? false;
                            if (isResumable && !resuming && SessionId != null)
                            {
                                // Resumed the same way as for a requested reconnect: over a new connection.
                                Logger.LogInformation("The gateway invalidated the session (resumable), reconnecting to resume it...");
                                await SetStateAsync(ShardState.Reconnecting, stoppingToken).ConfigureAwait(false);

                                breakReceive = true;
                                break;
                            }

                            // Discord asks to wait a random 1 to 5 seconds before identifying again.
                            // The wait and the identify gate both happen off the connection, so a new one is used for the identify.
                            identifyDelay = TimeSpan.FromMilliseconds(Random.Shared.Next(1000, 5001));
                            if (resuming)
                            {
                                Logger.LogInformation("The gateway did not resume the session, identifying in {0}ms...", (int) identifyDelay.TotalMilliseconds);
                            }
                            else if (SessionId == null)
                            {
                                Logger.LogWarning("Hit the identify rate-limit, retrying in {0}ms...", (int) identifyDelay.TotalMilliseconds);
                            }
                            else
                            {
                                Logger.LogInformation("The gateway invalidated the session (not resumable), identifying in {0}ms...", (int) identifyDelay.TotalMilliseconds);
                            }

                            invalidatesSession = true;
                            closeStatus = NormalCloseStatus;
                            breakReceive = true;
                            break;
                        }
                        case GatewayPayloadOperation.Hello:
                        {
                            Logger.LogInformation("The gateway said hello.");
                            var model = payload.D!.ToType<HelloJsonModel>()!;
                            var interval = TimeSpan.FromMilliseconds(model.HeartbeatInterval);
                            await Heartbeater.StartAsync(interval, connectionToken).ConfigureAwait(false);

                            if (SessionId == null)
                            {
                                await SetStateAsync(ShardState.Identifying, stoppingToken).ConfigureAwait(false);

                                Logger.LogInformation("Identifying...");
                                await IdentifyAsync(connectionToken).ConfigureAwait(false);
                            }
                            else
                            {
                                await SetStateAsync(ShardState.Resuming, stoppingToken).ConfigureAwait(false);

                                resuming = true;
                                Logger.LogInformation("Resuming...");
                                await ResumeAsync(connectionToken).ConfigureAwait(false);
                            }

                            break;
                        }
                        case GatewayPayloadOperation.HeartbeatAcknowledged:
                        {
                            try
                            {
                                await Heartbeater.AcknowledgeAsync().ConfigureAwait(false);
                            }
                            catch (Exception ex)
                            {
                                Logger.LogError(ex, "An exception occurred while acknowledging the heartbeat.");
                            }

                            break;
                        }
                        default:
                        {
                            Logger.LogWarning("Unknown gateway operation: {0}.", payload.Op);
                            break;
                        }
                    }
                }
            }
            catch (WebSocketClosedException ex)
            {
                exception = ex;
                if (ex.CloseStatus != null)
                {
                    _lastCloseCode = ex.CloseStatus.Value;
                    var closeCode = (GatewayCloseCode) ex.CloseStatus.Value;
                    if (!closeCode.IsRecoverable())
                    {
                        if (closeCode == GatewayCloseCode.ShardingRequired)
                        {
                            await NotifyCoordinatorAsync(coordinator => coordinator.OnShardSetInvalidated(stoppingToken), nameof(IShardCoordinator.OnShardSetInvalidated)).ConfigureAwait(false);

                            if (ApiClient.ShardCoordinator.HasDynamicShardSets)
                            {
                                Logger.LogWarning("The gateway was closed with code {0} indicating a new set of shards should be used.", closeCode);
                                throw;
                            }
                        }

                        Logger.LogCritical("The gateway was closed with code {0} indicating a non-recoverable connection - stopping.", closeCode);
                        throw;
                    }

                    Logger.LogWarning("The gateway was closed with code {0} and reason '{1}'.", closeCode, ex.CloseMessage);

                    // With these codes the session is gone, so a resume would only get it invalidated.
                    invalidatesSession = closeCode is GatewayCloseCode.NotAuthenticated
                        or GatewayCloseCode.InvalidSequence
                        or GatewayCloseCode.SessionTimedOut;
                }
                else if (isConnected)
                {
                    Logger.LogWarning(ex, "The gateway was closed with an exception.");
                }
                else
                {
                    Logger.LogError(ex, "An exception occurred while connecting to the gateway.");
                }
            }
            catch (OperationCanceledException ex) when (stoppingToken.IsCancellationRequested)
            {
                exception = ex;
                closeStatus = NormalCloseStatus;
                Logger.LogInformation("The gateway run was cancelled.");
                throw;
            }
            catch (OperationCanceledException ex) when (connectionToken.IsCancellationRequested)
            {
                exception = ex;
                bool? reconnectResumes;
                lock (_stateLock)
                {
                    reconnectResumes = _reconnectResumes;
                }

                if (reconnectResumes == null)
                {
                    Logger.LogWarning("The gateway did not continue the handshake in time, reconnecting...");
                }
                else
                {
                    Logger.LogInformation("Reconnecting as requested.");
                }
            }
            catch (Exception ex)
            {
                exception = ex;
                Logger.LogError(ex, "An exception occurred in the gateway connection. Reconnecting...");

                // A resume replays the payloads the session missed. If that is what keeps failing,
                // only a new session gets the shard past it.
                invalidatesSession = failures != 0;
            }
            finally
            {
                lock (_stateLock)
                {
                    _connectionCts = null;

                    // A new session that was requested while the connection lasted is given, whatever ended the connection.
                    if (_reconnectResumes == false)
                    {
                        invalidatesSession = true;
                    }
                }

                // The heartbeater goes first: it sends through the connection that is closed next.
                try
                {
                    await Heartbeater.StopAsync().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Logger.LogError(ex, "An exception occurred while stopping the heartbeater.");
                }

                try
                {
                    // A session that is given up on is not left for Discord to keep around.
                    await Gateway.CloseAsync(invalidatesSession ? NormalCloseStatus : closeStatus, null, default).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Logger.LogError(ex, "An exception occurred while closing the gateway connection.");
                }

                connectionCts.Dispose();
                await ReleaseIdentifySlotAsync().ConfigureAwait(false);

                if (isConnected)
                {
                    var disconnectException = exception;
                    var sessionId = SessionId;
                    await NotifyCoordinatorAsync(coordinator => coordinator.OnShardDisconnected(Id, disconnectException, sessionId, stoppingToken), nameof(IShardCoordinator.OnShardDisconnected)).ConfigureAwait(false);
                }

                if (invalidatesSession)
                {
                    await InvalidateSessionAsync(stoppingToken).ConfigureAwait(false);
                }

                await SetStateAsync(ShardState.Disconnected, stoppingToken).ConfigureAwait(false);
            }

            failures = readyTimestamp != 0 && Stopwatch.GetElapsedTime(readyTimestamp) >= HealthyDuration
                ? 0
                : failures + 1;

            if (identifyDelay != TimeSpan.Zero)
            {
                await Task.Delay(identifyDelay, stoppingToken).ConfigureAwait(false);
            }
        }
    }

    private TimeSpan GetReconnectDelay(int failures)
    {
        // Doubles from one second up to the maximum. The jitter keeps shards that failed together from retrying together.
        var delay = TimeSpan.FromSeconds(Math.Pow(2, Math.Min(failures - 1, 30)));
        if (delay > _maximumReconnectDelay)
        {
            delay = _maximumReconnectDelay;
        }

        return delay * (0.5 + Random.Shared.NextDouble() / 2);
    }

    private async ValueTask SetStateAsync(ShardState newState, CancellationToken stoppingToken)
    {
        ShardState oldState;
        Tcs? readyTcs = null;
        lock (_stateLock)
        {
            oldState = _state;
            _state = newState;
            if (newState == ShardState.Ready)
            {
                _readyGeneration++;
                readyTcs = _readyTcs;
                _readyTcs = null;
            }
        }

        readyTcs?.Complete();

        if (oldState == newState)
        {
            Debug.Fail("redundant state change");
            return;
        }

        try
        {
            await ApiClient.ShardCoordinator.OnShardStateUpdated(Id, oldState, newState, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        { }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An exception occurred while notifying the shard coordinator of the state change ({OldState} -> {NewState}).", oldState, newState);
        }
    }

    /// <summary>
    ///     Invokes a coordinator callback the shard must not fail because of.
    /// </summary>
    private async ValueTask NotifyCoordinatorAsync(Func<IShardCoordinator, ValueTask> callback, string methodName)
    {
        try
        {
            await callback(ApiClient.ShardCoordinator).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        { }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An exception occurred while invoking {CoordinatorMethodName} on the coordinator.", methodName);
        }
    }

    private async ValueTask InvalidateSessionAsync(CancellationToken stoppingToken)
    {
        var sessionId = SessionId;
        SessionId = null;
        ResumeUri = null;
        Sequence = null;
        if (sessionId != null)
        {
            await NotifyCoordinatorAsync(coordinator => coordinator.OnShardSessionInvalidated(Id, sessionId, stoppingToken), nameof(IShardCoordinator.OnShardSessionInvalidated)).ConfigureAwait(false);
        }
    }

    private async ValueTask AcquireIdentifySlotAsync(CancellationToken cancellationToken)
    {
        if (_holdsIdentifySlot)
            return;

        await ApiClient.ShardCoordinator.WaitToIdentifyShardAsync(Id, cancellationToken).ConfigureAwait(false);
        _holdsIdentifySlot = true;
    }

    private ValueTask ReleaseIdentifySlotAsync()
    {
        if (!_holdsIdentifySlot)
            return default;

        // Also reported when the identify did not get sent, as that is what gives the slot back.
        _holdsIdentifySlot = false;
        return NotifyCoordinatorAsync(coordinator => coordinator.OnShardIdentifySent(Id, StoppingToken), nameof(IShardCoordinator.OnShardIdentifySent));
    }

    private async ValueTask IdentifyAsync(CancellationToken cancellationToken)
    {
        await AcquireIdentifySlotAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await SendAsync(new GatewayPayloadJsonModel
            {
                Op = GatewayPayloadOperation.Identify,
                D = new IdentifyJsonModel
                {
                    Token = ApiClient.Token.RawValue,
                    Properties = new IdentifyJsonModel.PropertiesJsonModel
                    {
                        Os = OperatingSystem.IsWindows()
                            ? "windows"
                            : "unix",
                        Device = "Disqord",
                        Browser = "Disqord"
                    },
                    Intents = Intents,
                    Capabilities = Capabilities != GatewayCapabilities.None
                        ? Capabilities
                        : Optional<GatewayCapabilities>.Empty,
                    LargeThreshold = LargeGuildThreshold,
                    Shard = Id.Count > 1
                        ? new[]
                        {
                            Id.Index,
                            Id.Count
                        }
                        : Optional<int[]>.Empty,
                    Presence = Optional.FromNullable(Presence)
                }
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await ReleaseIdentifySlotAsync().ConfigureAwait(false);
        }
    }

    private Task ResumeAsync(CancellationToken cancellationToken)
    {
        return SendAsync(new GatewayPayloadJsonModel
        {
            Op = GatewayPayloadOperation.Resume,
            D = new ResumeJsonModel
            {
                Token = ApiClient.Token.RawValue,
                SessionId = SessionId!,
                Seq = Sequence
            }
        }, cancellationToken);
    }

    private static DateTimeOffset? ToDateTimeOffset(long ticks)
    {
        return ticks != NoTicks
            ? new DateTimeOffset(ticks, TimeSpan.Zero)
            : null;
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        OnStopped(new ObjectDisposedException(GetType().FullName, "The shard has been disposed."));
        _stoppedCts.Dispose();
        return Gateway.DisposeAsync();
    }
}

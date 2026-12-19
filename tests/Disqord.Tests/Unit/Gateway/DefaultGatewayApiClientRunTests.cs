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

namespace Disqord.Tests.Unit.Gateway;

[Parallelizable(ParallelScope.All)]
public class DefaultGatewayApiClientRunTests
{
    [Test]
    public async Task Run_ShardStopsBeforeBecomingReady_ThrowsInsteadOfWaitingForReady()
    {
        using var fixture = new Fixture();
        fixture.Coordinator.ShardSetProvider = _ => ShardSet.FromCount(2);
        var runTask = fixture.Run();
        var shard = await fixture.Factory.GetShardAsync(1);
        await shard.Started.WaitAsync(TestWait.Timeout);

        shard.Stop(new InvalidOperationException("The shard broke."));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => runTask.WaitAsync(TestWait.Timeout));
        var shards = fixture.Factory.Shards;
        Assert.Multiple(() =>
        {
            Assert.That(exception!.Message, Is.EqualTo("The shard broke."));
            Assert.That(shards, Has.Length.EqualTo(2));
            Assert.That(shards[1].Started.IsCompleted, Is.False, "The second shard waits for the first one to be ready.");
            Assert.That(shards.All(x => x.IsDisposed), Is.True);
        });
    }

    [Test]
    public async Task Run_ShardStopsAfterStartup_StopsItsSiblingsAndThrows()
    {
        using var fixture = new Fixture();
        fixture.Coordinator.ShardSetProvider = _ => ShardSet.FromCount(2);
        var runTask = fixture.Run();
        var first = await fixture.Factory.GetShardAsync(1);
        first.SetReady();
        var second = await fixture.Factory.GetShardAsync(2);
        await second.Started.WaitAsync(TestWait.Timeout);
        second.SetReady();
        await Task.Delay(100);
        Assert.That(runTask.IsCompleted, Is.False);

        second.Stop(new WebSocketClosedException(4004, "Authentication failed."));

        var exception = await Assert.ThrowsAsync<WebSocketClosedException>(() => runTask.WaitAsync(TestWait.Timeout));
        Assert.Multiple(() =>
        {
            Assert.That(exception!.CloseStatus, Is.EqualTo(4004));
            Assert.That(first.StoppingToken.IsCancellationRequested, Is.True);
            Assert.That(first.IsDisposed, Is.True);
            Assert.That(second.IsDisposed, Is.True);
        });
    }

    [Test]
    public async Task Run_ShardingRequiredWithDynamicShardSets_RunsANewShardSet()
    {
        using var fixture = new Fixture();
        fixture.Coordinator.HasDynamicShardSets = true;
        fixture.Coordinator.ShardSetProvider = request => ShardSet.FromCount(request);
        var runTask = fixture.Run();
        var oldShard = await fixture.Factory.GetShardAsync(1);
        oldShard.SetReady();
        await Task.Delay(100);

        oldShard.Stop(new WebSocketClosedException(4011, "Sharding required."));

        var newShards = new[]
        {
            await fixture.Factory.GetShardAsync(2),
            await fixture.Factory.GetShardAsync(3)
        };

        await newShards[0].Started.WaitAsync(TestWait.Timeout);
        Assert.Multiple(() =>
        {
            Assert.That(oldShard.IsDisposed, Is.True);
            Assert.That(fixture.Coordinator.ShardSetRequests, Is.EqualTo(2));
            Assert.That(newShards.Select(x => x.Id.Count), Is.All.EqualTo(2));
            Assert.That(fixture.ApiClient.Shards.Values, Is.EquivalentTo(newShards));
            Assert.That(runTask.IsCompleted, Is.False);
        });

        fixture.Stop();
        Assert.That(() => runTask.WaitAsync(TestWait.Timeout), Throws.InstanceOf<OperationCanceledException>());
        Assert.That(newShards.All(x => x.IsDisposed), Is.True);
    }

    [Test]
    public async Task Run_ShardingRequiredForConsecutiveShardSets_Throws()
    {
        using var fixture = new Fixture();
        fixture.Coordinator.HasDynamicShardSets = true;
        var runTask = fixture.Run();

        for (var i = 1; i <= 2; i++)
        {
            var shard = await fixture.Factory.GetShardAsync(i);
            await shard.Started.WaitAsync(TestWait.Timeout);
            shard.Stop(new WebSocketClosedException(4011, "Sharding required."));
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => runTask.WaitAsync(TestWait.Timeout));
        Assert.Multiple(() =>
        {
            Assert.That(fixture.Factory.Shards, Has.Length.EqualTo(2));
            Assert.That(fixture.Factory.Shards.All(x => x.IsDisposed), Is.True);
        });
    }

    [Test]
    public async Task Run_ShardingRequiredWithAStaticShardSet_Throws()
    {
        using var fixture = new Fixture();
        var runTask = fixture.Run();
        var shard = await fixture.Factory.GetShardAsync(1);
        shard.SetReady();

        shard.Stop(new WebSocketClosedException(4011, "Sharding required."));

        var exception = await Assert.ThrowsAsync<WebSocketClosedException>(() => runTask.WaitAsync(TestWait.Timeout));
        Assert.Multiple(() =>
        {
            Assert.That(exception!.CloseStatus, Is.EqualTo(4011));
            Assert.That(fixture.Coordinator.ShardSetRequests, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Run_ShardSetWithGatewayUri_ConnectsTheShardsToIt()
    {
        using var fixture = new Fixture();
        var gatewayUri = new Uri("wss://gateway.test");
        fixture.Coordinator.ShardSetProvider = _ => ShardSet.FromCount(1) with
        {
            GatewayUri = gatewayUri
        };

        var runTask = fixture.Run();
        var shard = await fixture.Factory.GetShardAsync(1);
        await shard.Started.WaitAsync(TestWait.Timeout);

        Assert.That(shard.RunUri, Is.EqualTo(gatewayUri));

        fixture.Stop();
        Assert.That(() => runTask.WaitAsync(TestWait.Timeout), Throws.InstanceOf<OperationCanceledException>());
    }

    private sealed class Fixture : IDisposable
    {
        public FakeShardCoordinator Coordinator { get; } = new(new CallLog());

        public ScriptedShardFactory Factory { get; } = new();

        public DefaultGatewayApiClient ApiClient { get; }

        private readonly CancellationTokenSource _cts = new();

        public Fixture()
        {
            ApiClient = new DefaultGatewayApiClient(
                Options.Create(new DefaultGatewayApiClientConfiguration()),
                NullLogger<DefaultGatewayApiClient>.Instance,
                Token.Bot(TestWait.BotToken),
                new DefaultJsonSerializer(),
                Coordinator,
                Factory);
        }

        public Task Run() => Task.Run(() => ApiClient.RunAsync(null, _cts.Token));

        public void Stop() => _cts.Cancel();

        public void Dispose() => _cts.Dispose();
    }

    private sealed class ScriptedShardFactory : IShardFactory
    {
        public IGatewayApiClient ApiClient => throw new NotSupportedException();

        public ScriptedShard[] Shards
        {
            get
            {
                lock (_shards)
                {
                    return _shards.ToArray();
                }
            }
        }

        private readonly List<ScriptedShard> _shards = new();

        public void Bind(IGatewayApiClient value)
        { }

        public IShard Create(ShardId id)
        {
            var shard = new ScriptedShard(id);
            lock (_shards)
            {
                _shards.Add(shard);
            }

            return shard;
        }

        /// <summary>
        ///     Gets the shard that was created as the given 1-based one.
        /// </summary>
        public async Task<ScriptedShard> GetShardAsync(int number)
        {
            await TestWait.UntilAsync(() => Shards.Length >= number, $"shard number {number} is created");
            return Shards[number - 1];
        }
    }

    /// <summary>
    ///     A shard that becomes ready and stops when the test says so.
    /// </summary>
    private sealed class ScriptedShard : IShard
    {
        public ShardId Id { get; }

        public Task Started => _startedTcs.Task;

        public Uri? RunUri { get; private set; }

        public bool IsDisposed { get; private set; }

        public CancellationToken StoppingToken { get; private set; }

        public ILogger Logger => NullLogger.Instance;

        private readonly TaskCompletionSource _startedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _readyTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _runTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ScriptedShard(ShardId id)
        {
            Id = id;
        }

        public void SetReady() => _readyTcs.TrySetResult();

        public void Stop(Exception exception)
        {
            // The actual shard fails whoever waits for it to be ready as well.
            _readyTcs.TrySetException(exception);
            _runTcs.TrySetException(exception);
        }

        public async Task RunAsync(Uri? initialUri, CancellationToken stoppingToken)
        {
            RunUri = initialUri;
            StoppingToken = stoppingToken;
            _startedTcs.TrySetResult();
            await using (stoppingToken.Register(() =>
            {
                _readyTcs.TrySetCanceled(stoppingToken);
                _runTcs.TrySetCanceled(stoppingToken);
            }))
            {
                await _runTcs.Task;
            }
        }

        public Task WaitForReadyAsync(CancellationToken cancellationToken) => _readyTcs.Task.WaitAsync(cancellationToken);

        public ValueTask DisposeAsync()
        {
            IsDisposed = true;
            return default;
        }

        public GatewayIntents Intents => throw new NotSupportedException();
        public GatewayCapabilities Capabilities => throw new NotSupportedException();
        public int LargeGuildThreshold => throw new NotSupportedException();
        public UpdatePresenceJsonModel? Presence { get; set; }
        public IGatewayApiClient ApiClient => throw new NotSupportedException();
        public IJsonSerializer Serializer => throw new NotSupportedException();
        public IGateway Gateway => throw new NotSupportedException();
        public IGatewayRateLimiter RateLimiter => throw new NotSupportedException();
        public IGatewayHeartbeater Heartbeater => throw new NotSupportedException();
        public string? SessionId => null;
        public int? Sequence => null;
        public Uri? ResumeUri => null;
        public ShardState State => ShardState.Disconnected;
        public DateTimeOffset? LastConnectedAt => null;
        public DateTimeOffset? LastReadyAt => null;
        public int ReconnectCount => 0;
        public int ResumeCount => 0;
        public int? LastCloseCode => null;
        public Task SendAsync(GatewayPayloadJsonModel payload, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public bool Reconnect(bool resume = true) => false;
    }
}

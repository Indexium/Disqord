using Disqord.Api;
using Disqord.Gateway.Api;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Disqord.Tests.Unit.Gateway;

[Parallelizable(ParallelScope.All)]
public class LocalDiscordShardCoordinatorTests
{
    private const int ShardCount = 4;

    // The shortest delay the coordinator accepts.
    private static readonly TimeSpan IdentifyDelay = TimeSpan.FromSeconds(5);

    [Test]
    public async Task WaitToIdentify_ShardsOfDifferentBuckets_IdentifyConcurrently()
    {
        var coordinator = await CreateCoordinatorAsync(maxConcurrency: 2);

        await coordinator.WaitToIdentifyShardAsync(Shard(0), default).AsTask().WaitAsync(TimeSpan.FromSeconds(1));
        await coordinator.WaitToIdentifyShardAsync(Shard(1), default).AsTask().WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Test]
    public async Task WaitToIdentify_ShardsOfTheSameBucket_IdentifyOneIdentifyDelayApart()
    {
        var coordinator = await CreateCoordinatorAsync(maxConcurrency: 2);
        await coordinator.WaitToIdentifyShardAsync(Shard(0), default);

        var waitTask = coordinator.WaitToIdentifyShardAsync(Shard(2), default).AsTask();
        await Task.Delay(200);
        Assert.That(waitTask.IsCompleted, Is.False, "The bucket is held until the identify of the first shard was sent.");

        await coordinator.OnShardIdentifySent(Shard(0), default);
        await Task.Delay(IdentifyDelay - TimeSpan.FromSeconds(1));
        Assert.That(waitTask.IsCompleted, Is.False, "The bucket stays closed for the identify delay.");

        await waitTask.WaitAsync(TimeSpan.FromSeconds(3));
    }

    [Test]
    public async Task WaitToIdentify_CancelledWhileWaiting_DoesNotTakeTheBucket()
    {
        var coordinator = await CreateCoordinatorAsync(maxConcurrency: 1);
        await coordinator.WaitToIdentifyShardAsync(Shard(0), default);
        using var cts = new CancellationTokenSource();
        var cancelledTask = coordinator.WaitToIdentifyShardAsync(Shard(1), cts.Token).AsTask();

        await cts.CancelAsync();
        Assert.That(async () => await cancelledTask, Throws.InstanceOf<OperationCanceledException>());

        // Not holding the bucket, the cancelled shard has nothing to give back either.
        await coordinator.OnShardIdentifySent(Shard(1), default);
        var waitTask = coordinator.WaitToIdentifyShardAsync(Shard(2), default).AsTask();
        await Task.Delay(200);
        Assert.That(waitTask.IsCompleted, Is.False);

        await coordinator.OnShardIdentifySent(Shard(0), default);
        await waitTask.WaitAsync(IdentifyDelay + TimeSpan.FromSeconds(3));
    }

    [Test]
    public async Task WaitToIdentify_AfterTheShardSetWasInvalidated_DoesNotDeadlock()
    {
        var coordinator = await CreateCoordinatorAsync(maxConcurrency: 1);

        // The shard set is invalidated between the shard taking the bucket and giving it back.
        await coordinator.WaitToIdentifyShardAsync(Shard(0), default);
        await coordinator.OnShardSetInvalidated(default);
        await coordinator.OnShardIdentifySent(Shard(0), default);
        await coordinator.GetShardSetAsync(default);

        await coordinator.WaitToIdentifyShardAsync(Shard(0), default).AsTask().WaitAsync(IdentifyDelay + TimeSpan.FromSeconds(3));
    }

    private static ShardId Shard(int index) => new(index, ShardCount);

    private static async Task<LocalDiscordShardCoordinator> CreateCoordinatorAsync(int maxConcurrency)
    {
        var coordinator = new LocalDiscordShardCoordinator(
            Options.Create(new LocalDiscordShardCoordinatorConfiguration
            {
                CustomShardSet = ShardSet.FromCount(ShardCount, maxConcurrency),
                IdentifyDelay = IdentifyDelay
            }),
            NullLogger<LocalDiscordShardCoordinator>.Instance);

        await coordinator.GetShardSetAsync(default);
        return coordinator;
    }
}

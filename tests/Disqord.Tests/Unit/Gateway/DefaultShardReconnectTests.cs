using Disqord.Gateway.Api;
using Disqord.Gateway.Api.Models;
using Disqord.WebSocket;

namespace Disqord.Tests.Unit.Gateway;

[Parallelizable(ParallelScope.All)]
public class DefaultShardReconnectTests
{
    [Test]
    public async Task Run_FirstConnection_TakesIdentifySlotBeforeConnectingAndBecomesReady()
    {
        await using var harness = new ShardHarness();
        harness.Start();

        var connection = await harness.Gateway.NextConnectionAsync();
        connection.Hello();
        var identify = await connection.NextSentAsync(GatewayPayloadOperation.Identify);
        connection.Ready("session-1", ShardHarness.ResumeGatewayUrl);
        await harness.Shard.WaitForReadyAsync(default).WaitAsync(TestWait.Timeout);
        await TestWait.UntilAsync(() => harness.Log.Count("Ready:session-1") == 1, "the coordinator was told the shard is ready");

        Assert.Multiple(() =>
        {
            Assert.That(((IdentifyJsonModel) identify.D!).Token, Is.EqualTo(TestWait.BotToken));
            Assert.That(harness.Shard.State, Is.EqualTo(ShardState.Ready));
            Assert.That(harness.Shard.SessionId, Is.EqualTo("session-1"));
            Assert.That(harness.Shard.Sequence, Is.EqualTo(1));
            Assert.That(harness.Shard.ResumeUri, Is.EqualTo(new Uri(ShardHarness.ResumeGatewayUrl)));
            Assert.That(harness.Shard.ReconnectCount, Is.Zero);
            Assert.That(harness.Shard.LastConnectedAt, Is.Not.Null);
            Assert.That(harness.Shard.LastReadyAt, Is.Not.Null);
            Assert.That(harness.Log.IndexOf("WaitToIdentify"), Is.LessThan(harness.Log.IndexOf("Connect")));
            Assert.That(harness.Log.IndexOf("Connect"), Is.LessThan(harness.Log.IndexOf("IdentifySent")));
            Assert.That(harness.Log.Count("WaitToIdentify"), Is.EqualTo(1));
            Assert.That(harness.Log.Count("IdentifySent"), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Run_IdentifySlotNotAvailable_DoesNotConnectUntilItIs()
    {
        await using var harness = new ShardHarness();
        harness.Coordinator.IdentifyGate = new SemaphoreSlim(0);
        harness.Start();

        await TestWait.UntilAsync(() => harness.Log.Count("WaitToIdentify") == 1, "the shard waits to identify");
        await Task.Delay(200);
        Assert.That(harness.Gateway.ConnectUris, Is.Empty);

        harness.Coordinator.IdentifyGate.Release();
        await harness.IdentifyAsync();
    }

    [Test]
    public async Task ConnectionClosedWithRecoverableCode_ResumesTheSessionOnTheResumeGateway()
    {
        await using var harness = new ShardHarness();
        harness.Start();
        var connection = await harness.IdentifyAsync();
        connection.Dispatch("MESSAGE_CREATE", 5);
        await TestWait.UntilAsync(() => harness.Shard.Sequence == 5, "the sequence is tracked");

        connection.Close(4000, "Unknown error.");
        var (resumedConnection, resume) = await harness.ResumeAsync(sequence: 6);

        Assert.Multiple(() =>
        {
            Assert.That(resumedConnection.Uri, Is.EqualTo(new Uri(ShardHarness.ResumeGatewayUrl)));
            Assert.That(resume.SessionId, Is.EqualTo("session-1"));
            Assert.That(resume.Seq, Is.EqualTo(5));
            Assert.That(resume.Token, Is.EqualTo(TestWait.BotToken));
            Assert.That(harness.Shard.Sequence, Is.EqualTo(6));
            Assert.That(harness.Shard.ReconnectCount, Is.EqualTo(1));
            Assert.That(harness.Shard.ResumeCount, Is.EqualTo(1));
            Assert.That(harness.Shard.LastCloseCode, Is.EqualTo(4000));
            Assert.That(harness.Log.Count("WaitToIdentify"), Is.EqualTo(1), "A resume must not take an identify slot.");
            Assert.That(harness.Log.Count("SessionInvalidated:session-1"), Is.Zero);
            Assert.That(harness.Log.Count("Disconnected:session-1"), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task ConnectionClosedWithoutCloseStatus_ResumesTheSession()
    {
        await using var harness = new ShardHarness();
        harness.Start();
        var connection = await harness.IdentifyAsync();

        connection.Close(null, "The connection was reset.");
        var (_, resume) = await harness.ResumeAsync();

        Assert.That(resume.SessionId, Is.EqualTo("session-1"));
    }

    [Test]
    public async Task GatewayRequestsReconnect_ResumesTheSession()
    {
        await using var harness = new ShardHarness();
        harness.Start();
        var connection = await harness.IdentifyAsync();

        connection.RequestReconnect();
        var (_, resume) = await harness.ResumeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(resume.SessionId, Is.EqualTo("session-1"));
            Assert.That(connection.CloseStatus, Is.EqualTo(4000), "A normal closure would have Discord drop the session.");
        });
    }

    [Test]
    public async Task HeartbeatNotAcknowledged_DropsTheConnectionAndResumes()
    {
        await using var harness = new ShardHarness();
        harness.Start();
        var connection = await harness.IdentifyAsync(heartbeatInterval: 100);

        // The heartbeats of this connection are never acknowledged.
        await connection.NextSentAsync(GatewayPayloadOperation.Heartbeat);
        var (_, resume) = await harness.ResumeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(resume.SessionId, Is.EqualTo("session-1"));
            Assert.That(connection.CloseStatus, Is.EqualTo(4000));
        });
    }

    [Test]
    public async Task HeartbeatCannotBeSent_DropsTheConnectionAndResumes()
    {
        await using var harness = new ShardHarness();

        // The socket takes no more data, as with a peer that is gone without the connection having noticed.
        harness.Gateway.Sending = (payload, cancellationToken) => payload.Op == GatewayPayloadOperation.Heartbeat
            ? Task.Delay(Timeout.Infinite, cancellationToken)
            : Task.CompletedTask;

        harness.Start();
        var connection = await harness.IdentifyAsync(heartbeatInterval: 100);
        var (_, resume) = await harness.ResumeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(resume.SessionId, Is.EqualTo("session-1"));
            Assert.That(connection.CloseStatus, Is.EqualTo(4000));
            Assert.That(harness.Logs.TimeOf("The heartbeat could not be sent in time"), Is.Not.Null);
        });
    }

    [Test]
    public async Task HeartbeatAcknowledged_KeepsTheConnection()
    {
        await using var harness = new ShardHarness();
        harness.Start();
        var connection = await harness.IdentifyAsync(heartbeatInterval: 50);

        for (var i = 0; i < 6; i++)
        {
            await connection.NextSentAsync(GatewayPayloadOperation.Heartbeat);
            connection.AcknowledgeHeartbeat();
        }

        Assert.Multiple(() =>
        {
            Assert.That(harness.Gateway.ConnectUris, Has.Length.EqualTo(1));
            Assert.That(harness.Shard.State, Is.EqualTo(ShardState.Ready));
            Assert.That(harness.Shard.Heartbeater.Latency, Is.Not.Null);
            Assert.That(harness.Shard.Heartbeater.LastSentAt, Is.Not.Null);
            Assert.That(harness.Shard.Heartbeater.LastAcknowledgedAt, Is.Not.Null);
        });
    }

    [Test]
    public async Task InvalidSessionResumable_ResumesOverANewConnection()
    {
        await using var harness = new ShardHarness();
        harness.Start();
        var connection = await harness.IdentifyAsync();

        connection.InvalidSession(resumable: true);
        var (resumedConnection, resume) = await harness.ResumeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(resume.SessionId, Is.EqualTo("session-1"));
            Assert.That(resumedConnection.Uri, Is.EqualTo(new Uri(ShardHarness.ResumeGatewayUrl)));
            Assert.That(connection.CloseStatus, Is.EqualTo(4000), "A normal closure would have Discord drop the session.");
            Assert.That(connection.SentOperations, Has.None.EqualTo(GatewayPayloadOperation.Resume));
            Assert.That(harness.Log.Count("SessionInvalidated:session-1"), Is.Zero);
        });
    }

    [Test]
    public async Task InvalidSessionNotResumable_IdentifiesOnANewConnection()
    {
        await using var harness = new ShardHarness();
        harness.Start();
        var connection = await harness.IdentifyAsync();

        connection.InvalidSession(resumable: false);
        await connection.Closed.WaitAsync(TestWait.Timeout);
        Assert.Multiple(() =>
        {
            Assert.That(connection.CloseStatus, Is.EqualTo(1000));
            Assert.That(harness.Shard.SessionId, Is.Null);
            Assert.That(harness.Shard.ResumeUri, Is.Null);
            Assert.That(harness.Shard.Sequence, Is.Null);
        });

        // Follows the 1 to 5 seconds Discord asks to wait for.
        var newConnection = await harness.IdentifyAsync("session-2");

        Assert.Multiple(() =>
        {
            Assert.That(newConnection.Uri, Is.EqualTo(new Uri(Discord.Gateway.DefaultUrl)));
            Assert.That(harness.Log.Count("SessionInvalidated:session-1"), Is.EqualTo(1));
            Assert.That(harness.Log.Count("WaitToIdentify"), Is.EqualTo(2));
            Assert.That(harness.Log.IndexOf("WaitToIdentify", 2), Is.LessThan(harness.Log.IndexOf("Connect", 2)));
            Assert.That(harness.Log.IndexOf("Disconnected:session-1"), Is.LessThan(harness.Log.IndexOf("SessionInvalidated:session-1")));
        });
    }

    [Test]
    public async Task ResumeRejectedWithInvalidSession_IdentifiesOnANewConnection()
    {
        await using var harness = new ShardHarness();
        harness.Start();
        var connection = await harness.IdentifyAsync();
        connection.Close(4000);

        var resumingConnection = await harness.Gateway.NextConnectionAsync();
        resumingConnection.Hello();
        await resumingConnection.NextSentAsync(GatewayPayloadOperation.Resume);

        // Even when flagged as resumable, a second resume of the same session would only loop.
        resumingConnection.InvalidSession(resumable: true);
        await resumingConnection.Closed.WaitAsync(TestWait.Timeout);
        await harness.IdentifyAsync("session-2");

        Assert.That(harness.Log.Count("SessionInvalidated:session-1"), Is.EqualTo(1));
    }

    [TestCase(4003)]
    [TestCase(4007)]
    [TestCase(4009)]
    public async Task ConnectionClosedWithSessionEndingCode_IdentifiesInsteadOfResuming(int closeStatus)
    {
        await using var harness = new ShardHarness();
        harness.Start();
        var connection = await harness.IdentifyAsync();

        connection.Close(closeStatus);
        var newConnection = await harness.IdentifyAsync("session-2");

        Assert.Multiple(() =>
        {
            Assert.That(newConnection.Uri, Is.EqualTo(new Uri(Discord.Gateway.DefaultUrl)));
            Assert.That(harness.Shard.LastCloseCode, Is.EqualTo(closeStatus));
            Assert.That(harness.Log.Count("SessionInvalidated:session-1"), Is.EqualTo(1));
            Assert.That(harness.Log.Count("WaitToIdentify"), Is.EqualTo(2));
        });
    }

    [TestCase(4004, false)]
    [TestCase(4011, true)]
    [TestCase(4014, false)]
    public async Task ConnectionClosedWithNonRecoverableCode_StopsTheShard(int closeStatus, bool invalidatesShardSet)
    {
        await using var harness = new ShardHarness();
        harness.Coordinator.HasDynamicShardSets = true;
        harness.Start();
        var connection = await harness.IdentifyAsync();
        connection.RequestReconnect();
        var resumingConnection = await harness.Gateway.NextConnectionAsync();
        var readyTask = harness.Shard.WaitForReadyAsync(default);

        resumingConnection.Close(closeStatus);

        var exception = await Assert.ThrowsAsync<WebSocketClosedException>(() => harness.RunTask.WaitAsync(TestWait.Timeout));
        await Assert.MultipleAsync(async () =>
        {
            Assert.That(exception!.CloseStatus, Is.EqualTo(closeStatus));
            Assert.That(harness.Log.Count("ShardSetInvalidated"), Is.EqualTo(invalidatesShardSet ? 1 : 0));
            Assert.That(harness.Shard.State, Is.EqualTo(ShardState.Disconnected));
            Assert.That(harness.Shard.SessionId, Is.Null);
            Assert.That(harness.Gateway.ConnectUris, Has.Length.EqualTo(2));

            // Whoever waits for the shard has to learn that it will not become ready.
            await Assert.ThrowsAsync<WebSocketClosedException>(() => readyTask.WaitAsync(TestWait.Timeout));
            await Assert.ThrowsAsync<WebSocketClosedException>(() => harness.Shard.WaitForReadyAsync(default).WaitAsync(TestWait.Timeout));
        });
    }

    [Test]
    public async Task UnexpectedExceptionInTheConnection_ReconnectsAndGivesUpOnTheSessionIfItRepeats()
    {
        await using var harness = new ShardHarness();
        harness.Start();
        var connection = await harness.IdentifyAsync();

        connection.Fail(new InvalidOperationException("Deserialization blew up."));
        var resumingConnection = await harness.Gateway.NextConnectionAsync();
        resumingConnection.Hello();
        await resumingConnection.NextSentAsync(GatewayPayloadOperation.Resume);

        // The replay of the resume fails as well, so the session is the problem.
        resumingConnection.Fail(new InvalidOperationException("Deserialization blew up again."));
        await harness.IdentifyAsync("session-2");

        Assert.Multiple(() =>
        {
            Assert.That(harness.RunTask.IsCompleted, Is.False);
            Assert.That(harness.Log.Count("SessionInvalidated:session-1"), Is.EqualTo(1));
            Assert.That(resumingConnection.CloseStatus, Is.EqualTo(1000));
        });
    }

    [Test]
    public async Task GatewaySilentDuringTheHandshake_Reconnects()
    {
        await using var harness = new ShardHarness(configuration => configuration.HandshakeTimeout = TimeSpan.FromMilliseconds(200));
        harness.Start();

        // Never says hello.
        var silentConnection = await harness.Gateway.NextConnectionAsync();
        await silentConnection.Closed.WaitAsync(TestWait.Timeout);

        // Says hello, but never answers the identify.
        var halfConnection = await harness.Gateway.NextConnectionAsync();
        halfConnection.Hello();
        await halfConnection.NextSentAsync(GatewayPayloadOperation.Identify);
        await halfConnection.Closed.WaitAsync(TestWait.Timeout);

        await harness.IdentifyAsync();

        // The timeout only applies to the handshake.
        await Task.Delay(600);
        Assert.Multiple(() =>
        {
            Assert.That(harness.Shard.State, Is.EqualTo(ShardState.Ready));
            Assert.That(harness.Gateway.ConnectUris, Has.Length.EqualTo(3));
            Assert.That(harness.Log.Count("WaitToIdentify"), Is.EqualTo(harness.Log.Count("IdentifySent")));
        });
    }

    [Test]
    public async Task ConnectAttemptHangs_TimesOutAndRetries()
    {
        await using var harness = new ShardHarness(configuration => configuration.ConnectTimeout = TimeSpan.FromMilliseconds(200));
        harness.Gateway.Connecting = (attempt, _, cancellationToken) => attempt == 1
            ? Task.Delay(Timeout.Infinite, cancellationToken)
            : Task.CompletedTask;

        harness.Start();
        await harness.IdentifyAsync();

        Assert.Multiple(() =>
        {
            Assert.That(harness.Gateway.ConnectUris, Has.Length.EqualTo(2));
            Assert.That(harness.RunTask.IsCompleted, Is.False);
        });
    }

    [Test]
    public async Task ResumeGatewayKeepsFailing_FallsBackToTheDefaultGatewayWithTheSession()
    {
        await using var harness = new ShardHarness();
        var resumeUri = new Uri(ShardHarness.ResumeGatewayUrl);
        harness.Gateway.Connecting = (_, uri, _) => uri == resumeUri
            ? Task.FromException(new WebSocketClosedException(null, "The resume gateway is unreachable."))
            : Task.CompletedTask;

        harness.Start();
        var connection = await harness.IdentifyAsync();
        connection.Close(4000);
        var (resumedConnection, resume) = await harness.ResumeAsync();

        var defaultUri = new Uri(Discord.Gateway.DefaultUrl);
        Assert.Multiple(() =>
        {
            Assert.That(harness.Gateway.ConnectUris, Is.EqualTo(new[] { defaultUri, resumeUri, resumeUri, defaultUri }));
            Assert.That(resumedConnection.Uri, Is.EqualTo(defaultUri));
            Assert.That(resume.SessionId, Is.EqualTo("session-1"));
            Assert.That(harness.Log.Count("WaitToIdentify"), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Reconnect_KeepingTheSession_Resumes()
    {
        await using var harness = new ShardHarness();
        Assert.That(harness.Shard.Reconnect(), Is.False, "There is nothing to reconnect before the shard runs.");

        harness.Start();
        var connection = await harness.IdentifyAsync();

        Assert.That(harness.Shard.Reconnect(), Is.True);
        var (_, resume) = await harness.ResumeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(resume.SessionId, Is.EqualTo("session-1"));
            Assert.That(connection.CloseStatus, Is.EqualTo(4000));
        });
    }

    [Test]
    public async Task Reconnect_DroppingTheSession_Identifies()
    {
        await using var harness = new ShardHarness();
        harness.Start();
        var connection = await harness.IdentifyAsync();

        Assert.That(harness.Shard.Reconnect(resume: false), Is.True);
        await harness.IdentifyAsync("session-2");

        Assert.Multiple(() =>
        {
            Assert.That(connection.CloseStatus, Is.EqualTo(1000));
            Assert.That(harness.Log.Count("SessionInvalidated:session-1"), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Reconnect_DroppingTheSessionAsTheGatewayClosesTheConnection_StillIdentifies()
    {
        await using var harness = new ShardHarness();
        harness.Start();
        var connection = await harness.IdentifyAsync();

        // Holds the shard in a dispatch, so that both the closure and the request are there by the time it gets back to the connection.
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.ApiClient.DispatchReceivedEvent.Add(async (_, e) =>
        {
            if (e.Name != "HOLD")
                return;

            entered.TrySetResult();
            await release.Task;
        });

        connection.Dispatch("HOLD", 2);
        await entered.Task.WaitAsync(TestWait.Timeout);
        connection.Close(4000);
        Assert.That(harness.Shard.Reconnect(resume: false), Is.True);
        release.SetResult();

        await harness.IdentifyAsync("session-2");

        Assert.Multiple(() =>
        {
            Assert.That(harness.Shard.LastCloseCode, Is.EqualTo(4000), "The closure is what ended the connection.");
            Assert.That(harness.Log.Count("SessionInvalidated:session-1"), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Send_QueuedForTheRateLimitWhenReconnecting_DoesNotKeepTheResumeFromBeingSent()
    {
        await using var harness = new ShardHarness();
        harness.Start();
        var connection = await harness.IdentifyAsync();

        static GatewayPayloadJsonModel CreatePayload() => new()
        {
            Op = GatewayPayloadOperation.UpdateVoiceState
        };

        while (harness.Shard.RateLimiter.GetRemainingRequests() != 0)
        {
            await harness.Shard.SendAsync(CreatePayload()).WaitAsync(TestWait.Timeout);
        }

        // More payloads than the rate-limit has slots: the reconnect resets it, which lets all of them at the slots of the new connection.
        var queuedTasks = Enumerable.Range(0, 150).Select(_ => harness.Shard.SendAsync(CreatePayload())).ToArray();
        _ = Task.WhenAll(queuedTasks).ContinueWith(static task => _ = task.Exception, TaskContinuationOptions.OnlyOnFaulted);
        await Task.Delay(100);
        Assert.That(queuedTasks.Count(x => x.IsCompleted), Is.Zero);

        connection.Close(4000);
        var (resumedConnection, _) = await harness.ResumeAsync();
        await TestWait.UntilAsync(() => queuedTasks.Count(x => x.IsCompletedSuccessfully) >= 100, "the queued payloads are sent after the resume");

        var sentOperations = resumedConnection.SentOperations;
        Assert.Multiple(() =>
        {
            Assert.That(harness.Gateway.ConnectUris, Has.Length.EqualTo(2), "The resume must not have needed another connection.");
            Assert.That(sentOperations[0], Is.EqualTo(GatewayPayloadOperation.Resume));
            Assert.That(connection.SentOperations.Count(x => x == GatewayPayloadOperation.UpdateVoiceState) + sentOperations.Count(x => x == GatewayPayloadOperation.UpdateVoiceState),
                Is.EqualTo(queuedTasks.Count(x => x.IsCompletedSuccessfully) + 115), "Each payload is sent exactly once.");
        });
    }

    [Test]
    public async Task Send_InFlightWhenTheConnectionEnds_IsNotSentThroughTheNextConnectionAheadOfItsHandshake()
    {
        await using var harness = new ShardHarness();
        harness.Start();
        var connection = await harness.IdentifyAsync();

        // Stalls the payload between the ready check of the shard and the socket.
        var stalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Gateway.Sending = async (payload, _) =>
        {
            if (payload.Op != GatewayPayloadOperation.UpdateVoiceState || stalled.Task.IsCompleted)
                return;

            stalled.TrySetResult();
            await release.Task;
        };

        var sendTask = harness.Shard.SendAsync(new GatewayPayloadJsonModel
        {
            Op = GatewayPayloadOperation.UpdateVoiceState
        });

        await stalled.Task.WaitAsync(TestWait.Timeout);
        connection.Close(4000);
        await connection.Closed.WaitAsync(TestWait.Timeout);
        await Task.Delay(300);
        Assert.That(harness.Gateway.ConnectUris, Has.Length.EqualTo(1), "The next connection waits for the payload to be out of the way.");

        release.SetResult();
        var (resumedConnection, _) = await harness.ResumeAsync();
        await sendTask.WaitAsync(TestWait.Timeout);

        Assert.Multiple(() =>
        {
            Assert.That(connection.SentOperations, Has.None.EqualTo(GatewayPayloadOperation.UpdateVoiceState));
            Assert.That(resumedConnection.SentOperations, Is.EqualTo(new[] { GatewayPayloadOperation.Resume, GatewayPayloadOperation.UpdateVoiceState }));
        });
    }

    [Test]
    public async Task Send_WhileReconnecting_IsSentOnceTheSessionIsReadyAgain()
    {
        await using var harness = new ShardHarness();
        harness.Start();
        var connection = await harness.IdentifyAsync();
        connection.Close(4000);
        await TestWait.UntilAsync(() => harness.Shard.State != ShardState.Ready, "the shard noticed the closure");

        var sendTask = harness.Shard.SendAsync(new GatewayPayloadJsonModel
        {
            Op = GatewayPayloadOperation.UpdatePresence
        });

        var resumingConnection = await harness.Gateway.NextConnectionAsync();
        resumingConnection.Hello();
        await resumingConnection.NextSentAsync(GatewayPayloadOperation.Resume);

        // Sent before the resume completes, the payload would have the gateway close the connection.
        await Task.Delay(200);
        Assert.That(sendTask.IsCompleted, Is.False);

        resumingConnection.Resumed(2);
        await resumingConnection.NextSentAsync(GatewayPayloadOperation.UpdatePresence);
        await sendTask.WaitAsync(TestWait.Timeout);
    }

    [Test]
    public async Task Stop_ClosesNormallyAndFailsWhoeverWaitsForReady()
    {
        await using var harness = new ShardHarness();
        harness.Start();
        var connection = await harness.IdentifyAsync();
        connection.Close(4000);
        var resumingConnection = await harness.Gateway.NextConnectionAsync();
        var readyTask = harness.Shard.WaitForReadyAsync(default);
        var sendTask = harness.Shard.SendAsync(new GatewayPayloadJsonModel
        {
            Op = GatewayPayloadOperation.UpdatePresence
        });

        harness.Stop();

        Assert.That(() => harness.RunTask.WaitAsync(TestWait.Timeout), Throws.InstanceOf<OperationCanceledException>());
        Assert.Multiple(() =>
        {
            Assert.That(resumingConnection.CloseStatus, Is.EqualTo(1000));
            Assert.That(harness.Shard.State, Is.EqualTo(ShardState.Disconnected));
            Assert.That(harness.Shard.SessionId, Is.Null);
            Assert.That(() => readyTask.WaitAsync(TestWait.Timeout), Throws.InstanceOf<OperationCanceledException>());
            Assert.That(() => sendTask.WaitAsync(TestWait.Timeout), Throws.InstanceOf<OperationCanceledException>());
            Assert.That(harness.Shard.Reconnect(), Is.False);
        });
    }
}

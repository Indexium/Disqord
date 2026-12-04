using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Disqord.Gateway;
using Microsoft.Extensions.Logging;
using Qommon.Collections;

namespace Disqord.Hosting;

public partial class DiscordClientMasterService
{
    public DiscordClientService[] ReadyServices { get; }

    public DiscordClientService[] ApplicationCommandPermissionsUpdatedServices { get; }

    public DiscordClientService[] AutoModerationRuleCreatedServices { get; }

    public DiscordClientService[] AutoModerationRuleUpdatedServices { get; }

    public DiscordClientService[] AutoModerationRuleDeletedServices { get; }

    public DiscordClientService[] AutoModerationActionExecutedServices { get; }

    public DiscordClientService[] ChannelCreatedServices { get; }

    public DiscordClientService[] ChannelUpdatedServices { get; }

    public DiscordClientService[] ChannelDeletedServices { get; }

    public DiscordClientService[] ThreadCreatedServices { get; }

    public DiscordClientService[] ThreadUpdatedServices { get; }

    public DiscordClientService[] ThreadDeletedServices { get; }

    public DiscordClientService[] ThreadsSynchronizedServices { get; }

    public DiscordClientService[] CurrentThreadMemberUpdatedServices { get; }

    public DiscordClientService[] ThreadMembersUpdatedServices { get; }

    public DiscordClientService[] ChannelPinsUpdatedServices { get; }

    public DiscordClientService[] EntitlementCreatedServices { get; }

    public DiscordClientService[] EntitlementUpdatedServices { get; }

    public DiscordClientService[] EntitlementDeletedServices { get; }

    public DiscordClientService[] GuildAvailableServices { get; }

    public DiscordClientService[] JoinedGuildServices { get; }

    public DiscordClientService[] GuildUpdatedServices { get; }

    public DiscordClientService[] GuildUnavailableServices { get; }

    public DiscordClientService[] LeftGuildServices { get; }

    public DiscordClientService[] AuditLogCreatedServices { get; }

    public DiscordClientService[] BanCreatedServices { get; }

    public DiscordClientService[] BanDeletedServices { get; }

    public DiscordClientService[] EmojisUpdatedServices { get; }

    public DiscordClientService[] StickersUpdatedServices { get; }

    public DiscordClientService[] IntegrationsUpdatedServices { get; }

    public DiscordClientService[] MemberJoinedServices { get; }

    public DiscordClientService[] MemberUpdatedServices { get; }

    public DiscordClientService[] MemberLeftServices { get; }

    public DiscordClientService[] RoleCreatedServices { get; }

    public DiscordClientService[] RoleUpdatedServices { get; }

    public DiscordClientService[] RoleDeletedServices { get; }

    public DiscordClientService[] GuildEventCreatedServices { get; }

    public DiscordClientService[] GuildEventUpdatedServices { get; }

    public DiscordClientService[] GuildEventDeletedServices { get; }

    public DiscordClientService[] GuildEventMemberAddedServices { get; }

    public DiscordClientService[] GuildEventMemberRemovedServices { get; }

    public DiscordClientService[] IntegrationCreatedServices { get; }

    public DiscordClientService[] IntegrationUpdatedServices { get; }

    public DiscordClientService[] IntegrationDeletedServices { get; }

    public DiscordClientService[] InteractionReceivedServices { get; }

    public DiscordClientService[] InviteCreatedServices { get; }

    public DiscordClientService[] InviteDeletedServices { get; }

    public DiscordClientService[] MessageReceivedServices { get; }

    public DiscordClientService[] MessageUpdatedServices { get; }

    public DiscordClientService[] MessageDeletedServices { get; }

    public DiscordClientService[] MessagesDeletedServices { get; }

    public DiscordClientService[] ReactionAddedServices { get; }

    public DiscordClientService[] ReactionRemovedServices { get; }

    public DiscordClientService[] ReactionsClearedServices { get; }

    public DiscordClientService[] PresenceUpdatedServices { get; }

    public DiscordClientService[] StageCreatedServices { get; }

    public DiscordClientService[] StageUpdatedServices { get; }

    public DiscordClientService[] StageDeletedServices { get; }

    public DiscordClientService[] PollVoteAddedServices { get; }

    public DiscordClientService[] PollVoteRemovedServices { get; }

    public DiscordClientService[] TypingStartedServices { get; }

    public DiscordClientService[] CurrentUserUpdatedServices { get; }

    public DiscordClientService[] VoiceStateUpdatedServices { get; }

    public DiscordClientService[] VoiceServerUpdatedServices { get; }

    public DiscordClientService[] WebhooksUpdatedServices { get; }

    private DiscordClientMasterService(
        DiscordClientBase client,
        IEnumerable<DiscordClientService> services,
        IServiceProvider serviceProvider)
    {
        Client = client;

        var servicesArray = services.GetArray();
        foreach (var service in servicesArray)
        {
            service._logger ??= (serviceProvider.GetService(typeof(ILogger<>).MakeGenericType(service.GetType())) as ILogger)!;
            service._client ??= client;
        }

        var serviceMap = BuildOverriddenServiceMap(servicesArray);

        ReadyServices = GetServices(serviceMap, nameof(DiscordClientService.OnReady));
        ApplicationCommandPermissionsUpdatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnApplicationCommandPermissionsUpdated));
        AutoModerationRuleCreatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnAutoModerationRuleCreated));
        AutoModerationRuleUpdatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnAutoModerationRuleUpdated));
        AutoModerationRuleDeletedServices = GetServices(serviceMap, nameof(DiscordClientService.OnAutoModerationRuleDeleted));
        AutoModerationActionExecutedServices = GetServices(serviceMap, nameof(DiscordClientService.OnAutoModerationActionExecuted));
        ChannelCreatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnChannelCreated));
        ChannelUpdatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnChannelUpdated));
        ChannelDeletedServices = GetServices(serviceMap, nameof(DiscordClientService.OnChannelDeleted));
        ThreadCreatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnThreadCreated));
        ThreadUpdatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnThreadUpdated));
        ThreadDeletedServices = GetServices(serviceMap, nameof(DiscordClientService.OnThreadDeleted));
        ThreadsSynchronizedServices = GetServices(serviceMap, nameof(DiscordClientService.OnThreadsSynchronized));
        CurrentThreadMemberUpdatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnCurrentThreadMemberUpdated));
        ThreadMembersUpdatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnThreadMembersUpdated));
        ChannelPinsUpdatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnChannelPinsUpdated));
        EntitlementCreatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnEntitlementCreated));
        EntitlementUpdatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnEntitlementUpdated));
        EntitlementDeletedServices = GetServices(serviceMap, nameof(DiscordClientService.OnEntitlementDeleted));
        GuildAvailableServices = GetServices(serviceMap, nameof(DiscordClientService.OnGuildAvailable));
        JoinedGuildServices = GetServices(serviceMap, nameof(DiscordClientService.OnJoinedGuild));
        GuildUpdatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnGuildUpdated));
        GuildUnavailableServices = GetServices(serviceMap, nameof(DiscordClientService.OnGuildUnavailable));
        LeftGuildServices = GetServices(serviceMap, nameof(DiscordClientService.OnLeftGuild));
        AuditLogCreatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnAuditLogCreated));
        BanCreatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnBanCreated));
        BanDeletedServices = GetServices(serviceMap, nameof(DiscordClientService.OnBanDeleted));
        EmojisUpdatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnEmojisUpdated));
        StickersUpdatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnStickersUpdated));
        IntegrationsUpdatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnIntegrationsUpdated));
        MemberJoinedServices = GetServices(serviceMap, nameof(DiscordClientService.OnMemberJoined));
        MemberUpdatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnMemberUpdated));
        MemberLeftServices = GetServices(serviceMap, nameof(DiscordClientService.OnMemberLeft));
        RoleCreatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnRoleCreated));
        RoleUpdatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnRoleUpdated));
        RoleDeletedServices = GetServices(serviceMap, nameof(DiscordClientService.OnRoleDeleted));
        GuildEventCreatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnGuildEventCreated));
        GuildEventUpdatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnGuildEventUpdated));
        GuildEventDeletedServices = GetServices(serviceMap, nameof(DiscordClientService.OnGuildEventDeleted));
        GuildEventMemberAddedServices = GetServices(serviceMap, nameof(DiscordClientService.OnGuildEventMemberAdded));
        GuildEventMemberRemovedServices = GetServices(serviceMap, nameof(DiscordClientService.OnGuildEventMemberRemoved));
        IntegrationCreatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnIntegrationCreated));
        IntegrationUpdatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnIntegrationUpdated));
        IntegrationDeletedServices = GetServices(serviceMap, nameof(DiscordClientService.OnIntegrationDeleted));
        InteractionReceivedServices = GetServices(serviceMap, nameof(DiscordClientService.OnInteractionReceived));
        InviteCreatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnInviteCreated));
        InviteDeletedServices = GetServices(serviceMap, nameof(DiscordClientService.OnInviteDeleted));
        MessageReceivedServices = GetServices(serviceMap, nameof(DiscordClientService.OnMessageReceived));
        MessageUpdatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnMessageUpdated));
        MessageDeletedServices = GetServices(serviceMap, nameof(DiscordClientService.OnMessageDeleted));
        MessagesDeletedServices = GetServices(serviceMap, nameof(DiscordClientService.OnMessagesDeleted));
        ReactionAddedServices = GetServices(serviceMap, nameof(DiscordClientService.OnReactionAdded));
        ReactionRemovedServices = GetServices(serviceMap, nameof(DiscordClientService.OnReactionRemoved));
        ReactionsClearedServices = GetServices(serviceMap, nameof(DiscordClientService.OnReactionsCleared));
        StageCreatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnStageCreated));
        StageUpdatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnStageUpdated));
        StageDeletedServices = GetServices(serviceMap, nameof(DiscordClientService.OnStageDeleted));
        PollVoteAddedServices = GetServices(serviceMap, nameof(DiscordClientService.OnPollVoteAdded));
        PollVoteRemovedServices = GetServices(serviceMap, nameof(DiscordClientService.OnPollVoteRemoved));
        PresenceUpdatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnPresenceUpdated));
        TypingStartedServices = GetServices(serviceMap, nameof(DiscordClientService.OnTypingStarted));
        CurrentUserUpdatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnCurrentUserUpdated));
        VoiceStateUpdatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnVoiceStateUpdated));
        VoiceServerUpdatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnVoiceServerUpdated));
        WebhooksUpdatedServices = GetServices(serviceMap, nameof(DiscordClientService.OnWebhooksUpdated));

        if (ReadyServices.Length > 0) Client.Ready += HandleReady;
        if (ApplicationCommandPermissionsUpdatedServices.Length > 0) Client.ApplicationCommandPermissionsUpdated += HandleApplicationCommandPermissionsUpdated;
        if (AutoModerationRuleCreatedServices.Length > 0) Client.AutoModerationRuleCreated += HandleAutoModerationRuleCreated;
        if (AutoModerationRuleUpdatedServices.Length > 0) Client.AutoModerationRuleUpdated += HandleAutoModerationRuleUpdated;
        if (AutoModerationRuleDeletedServices.Length > 0) Client.AutoModerationRuleDeleted += HandleAutoModerationRuleDeleted;
        if (AutoModerationActionExecutedServices.Length > 0) Client.AutoModerationActionExecuted += HandleAutoModerationActionExecuted;
        if (ChannelCreatedServices.Length > 0) Client.ChannelCreated += HandleChannelCreated;
        if (ChannelUpdatedServices.Length > 0) Client.ChannelUpdated += HandleChannelUpdated;
        if (ChannelDeletedServices.Length > 0) Client.ChannelDeleted += HandleChannelDeleted;
        if (ThreadCreatedServices.Length > 0) Client.ThreadCreated += HandleThreadCreated;
        if (ThreadUpdatedServices.Length > 0) Client.ThreadUpdated += HandleThreadUpdated;
        if (ThreadDeletedServices.Length > 0) Client.ThreadDeleted += HandleThreadDeleted;
        if (ThreadsSynchronizedServices.Length > 0) Client.ThreadsSynchronized += HandleThreadsSynchronized;
        if (CurrentThreadMemberUpdatedServices.Length > 0) Client.CurrentThreadMemberUpdated += HandleCurrentThreadMemberUpdated;
        if (ThreadMembersUpdatedServices.Length > 0) Client.ThreadMembersUpdated += HandleThreadMembersUpdated;
        if (ChannelPinsUpdatedServices.Length > 0) Client.ChannelPinsUpdated += HandleChannelPinsUpdated;
        if (EntitlementCreatedServices.Length > 0) Client.EntitlementCreated += HandleEntitlementCreated;
        if (EntitlementUpdatedServices.Length > 0) Client.EntitlementUpdated += HandleEntitlementUpdated;
        if (EntitlementDeletedServices.Length > 0) Client.EntitlementDeleted += HandleEntitlementDeleted;
        if (GuildAvailableServices.Length > 0) Client.GuildAvailable += HandleGuildAvailable;
        if (JoinedGuildServices.Length > 0) Client.JoinedGuild += HandleJoinedGuild;
        if (GuildUpdatedServices.Length > 0) Client.GuildUpdated += HandleGuildUpdated;
        if (GuildUnavailableServices.Length > 0) Client.GuildUnavailable += HandleGuildUnavailable;
        if (LeftGuildServices.Length > 0) Client.LeftGuild += HandleLeftGuild;
        if (AuditLogCreatedServices.Length > 0) Client.AuditLogCreated += HandleAuditLogCreated;
        if (BanCreatedServices.Length > 0) Client.BanCreated += HandleBanCreated;
        if (BanDeletedServices.Length > 0) Client.BanDeleted += HandleBanDeleted;
        if (EmojisUpdatedServices.Length > 0) Client.EmojisUpdated += HandleEmojisUpdated;
        if (StickersUpdatedServices.Length > 0) Client.StickersUpdated += HandleStickersUpdated;
        if (IntegrationsUpdatedServices.Length > 0) Client.IntegrationsUpdated += HandleIntegrationsUpdated;
        if (MemberJoinedServices.Length > 0) Client.MemberJoined += HandleMemberJoined;
        if (MemberUpdatedServices.Length > 0) Client.MemberUpdated += HandleMemberUpdated;
        if (MemberLeftServices.Length > 0) Client.MemberLeft += HandleMemberLeft;
        if (RoleCreatedServices.Length > 0) Client.RoleCreated += HandleRoleCreated;
        if (RoleUpdatedServices.Length > 0) Client.RoleUpdated += HandleRoleUpdated;
        if (RoleDeletedServices.Length > 0) Client.RoleDeleted += HandleRoleDeleted;
        if (GuildEventCreatedServices.Length > 0) Client.GuildEventCreated += HandleGuildEventCreated;
        if (GuildEventUpdatedServices.Length > 0) Client.GuildEventUpdated += HandleGuildEventUpdated;
        if (GuildEventDeletedServices.Length > 0) Client.GuildEventDeleted += HandleGuildEventDeleted;
        if (GuildEventMemberAddedServices.Length > 0) Client.GuildEventMemberAdded += HandleGuildEventMemberAdded;
        if (GuildEventMemberRemovedServices.Length > 0) Client.GuildEventMemberRemoved += HandleGuildEventMemberRemoved;
        if (IntegrationCreatedServices.Length > 0) Client.IntegrationCreated += HandleIntegrationCreated;
        if (IntegrationUpdatedServices.Length > 0) Client.IntegrationUpdated += HandleIntegrationUpdated;
        if (IntegrationDeletedServices.Length > 0) Client.IntegrationDeleted += HandleIntegrationDeleted;
        if (InteractionReceivedServices.Length > 0) Client.InteractionReceived += HandleInteractionReceived;
        if (InviteCreatedServices.Length > 0) Client.InviteCreated += HandleInviteCreated;
        if (InviteDeletedServices.Length > 0) Client.InviteDeleted += HandleInviteDeleted;
        if (MessageReceivedServices.Length > 0) Client.MessageReceived += HandleMessageReceived;
        if (MessageUpdatedServices.Length > 0) Client.MessageUpdated += HandleMessageUpdated;
        if (MessageDeletedServices.Length > 0) Client.MessageDeleted += HandleMessageDeleted;
        if (MessagesDeletedServices.Length > 0) Client.MessagesDeleted += HandleMessagesDeleted;
        if (ReactionAddedServices.Length > 0) Client.ReactionAdded += HandleReactionAdded;
        if (ReactionRemovedServices.Length > 0) Client.ReactionRemoved += HandleReactionRemoved;
        if (ReactionsClearedServices.Length > 0) Client.ReactionsCleared += HandleReactionsCleared;
        if (PresenceUpdatedServices.Length > 0) Client.PresenceUpdated += HandlePresenceUpdated;
        if (StageCreatedServices.Length > 0) Client.StageCreated += HandleStageCreated;
        if (StageUpdatedServices.Length > 0) Client.StageUpdated += HandleStageUpdated;
        if (StageDeletedServices.Length > 0) Client.StageDeleted += HandleStageDeleted;
        if (PollVoteAddedServices.Length > 0) Client.PollVoteAdded += HandlePollVoteAdded;
        if (PollVoteRemovedServices.Length > 0) Client.PollVoteRemoved += HandlePollVoteRemoved;
        if (TypingStartedServices.Length > 0) Client.TypingStarted += HandleTypingStarted;
        if (CurrentUserUpdatedServices.Length > 0) Client.CurrentUserUpdated += HandleCurrentUserUpdated;
        if (VoiceStateUpdatedServices.Length > 0) Client.VoiceStateUpdated += HandleVoiceStateUpdated;
        if (VoiceServerUpdatedServices.Length > 0) Client.VoiceServerUpdated += HandleVoiceServerUpdated;
        if (WebhooksUpdatedServices.Length > 0) Client.WebhooksUpdated += HandleWebhooksUpdated;
    }

    public async Task HandleReady(object? sender, ReadyEventArgs e)
    {
        foreach (var service in ReadyServices)
            await ExecuteAsync((service, e) => service.OnReady(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleApplicationCommandPermissionsUpdated(object? sender, ApplicationCommandPermissionsUpdatedEventArgs e)
    {
        foreach (var service in ApplicationCommandPermissionsUpdatedServices)
            await ExecuteAsync((sender, e) => sender.OnApplicationCommandPermissionsUpdated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleAutoModerationRuleCreated(object? sender, AutoModerationRuleCreatedEventArgs e)
    {
        foreach (var service in AutoModerationRuleCreatedServices)
            await ExecuteAsync((service, e) => service.OnAutoModerationRuleCreated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleAutoModerationRuleUpdated(object? sender, AutoModerationRuleUpdatedEventArgs e)
    {
        foreach (var service in AutoModerationRuleUpdatedServices)
            await ExecuteAsync((service, e) => service.OnAutoModerationRuleUpdated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleAutoModerationRuleDeleted(object? sender, AutoModerationRuleDeletedEventArgs e)
    {
        foreach (var service in AutoModerationRuleDeletedServices)
            await ExecuteAsync((service, e) => service.OnAutoModerationRuleDeleted(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleAutoModerationActionExecuted(object? sender, AutoModerationActionExecutedEventArgs e)
    {
        foreach (var service in AutoModerationActionExecutedServices)
            await ExecuteAsync((service, e) => service.OnAutoModerationActionExecuted(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleChannelCreated(object? sender, ChannelCreatedEventArgs e)
    {
        foreach (var service in ChannelCreatedServices)
            await ExecuteAsync((service, e) => service.OnChannelCreated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleChannelUpdated(object? sender, ChannelUpdatedEventArgs e)
    {
        foreach (var service in ChannelUpdatedServices)
            await ExecuteAsync((service, e) => service.OnChannelUpdated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleChannelDeleted(object? sender, ChannelDeletedEventArgs e)
    {
        foreach (var service in ChannelDeletedServices)
            await ExecuteAsync((service, e) => service.OnChannelDeleted(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleThreadCreated(object? sender, ThreadCreatedEventArgs e)
    {
        foreach (var service in ThreadCreatedServices)
            await ExecuteAsync((service, e) => service.OnThreadCreated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleThreadUpdated(object? sender, ThreadUpdatedEventArgs e)
    {
        foreach (var service in ThreadUpdatedServices)
            await ExecuteAsync((service, e) => service.OnThreadUpdated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleThreadDeleted(object? sender, ThreadDeletedEventArgs e)
    {
        foreach (var service in ThreadDeletedServices)
            await ExecuteAsync((service, e) => service.OnThreadDeleted(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleThreadsSynchronized(object? sender, ThreadsSynchronizedEventArgs e)
    {
        foreach (var service in ThreadsSynchronizedServices)
            await ExecuteAsync((service, e) => service.OnThreadsSynchronized(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleCurrentThreadMemberUpdated(object? sender, CurrentThreadMemberUpdatedEventArgs e)
    {
        foreach (var service in CurrentThreadMemberUpdatedServices)
            await ExecuteAsync((service, e) => service.OnCurrentThreadMemberUpdated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleThreadMembersUpdated(object? sender, ThreadMembersUpdatedEventArgs e)
    {
        foreach (var service in ThreadMembersUpdatedServices)
            await ExecuteAsync((service, e) => service.OnThreadMembersUpdated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleChannelPinsUpdated(object? sender, ChannelPinsUpdatedEventArgs e)
    {
        foreach (var service in ChannelPinsUpdatedServices)
            await ExecuteAsync((service, e) => service.OnChannelPinsUpdated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleEntitlementCreated(object? sender, EntitlementCreatedEventArgs e)
    {
        foreach (var service in EntitlementCreatedServices)
            await ExecuteAsync((service, e) => service.OnEntitlementCreated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleEntitlementUpdated(object? sender, EntitlementUpdatedEventArgs e)
    {
        foreach (var service in EntitlementUpdatedServices)
            await ExecuteAsync((service, e) => service.OnEntitlementUpdated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleEntitlementDeleted(object? sender, EntitlementDeletedEventArgs e)
    {
        foreach (var service in EntitlementDeletedServices)
            await ExecuteAsync((service, e) => service.OnEntitlementDeleted(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleGuildAvailable(object? sender, GuildAvailableEventArgs e)
    {
        foreach (var service in GuildAvailableServices)
            await ExecuteAsync((service, e) => service.OnGuildAvailable(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleJoinedGuild(object? sender, JoinedGuildEventArgs e)
    {
        foreach (var service in JoinedGuildServices)
            await ExecuteAsync((service, e) => service.OnJoinedGuild(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleGuildUpdated(object? sender, GuildUpdatedEventArgs e)
    {
        foreach (var service in GuildUpdatedServices)
            await ExecuteAsync((service, e) => service.OnGuildUpdated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleGuildUnavailable(object? sender, GuildUnavailableEventArgs e)
    {
        foreach (var service in GuildUnavailableServices)
            await ExecuteAsync((service, e) => service.OnGuildUnavailable(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleLeftGuild(object? sender, LeftGuildEventArgs e)
    {
        foreach (var service in LeftGuildServices)
            await ExecuteAsync((service, e) => service.OnLeftGuild(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleAuditLogCreated(object? sender, AuditLogCreatedEventArgs e)
    {
        foreach (var service in AuditLogCreatedServices)
            await ExecuteAsync((service, e) => service.OnAuditLogCreated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleBanCreated(object? sender, BanCreatedEventArgs e)
    {
        foreach (var service in BanCreatedServices)
            await ExecuteAsync((service, e) => service.OnBanCreated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleBanDeleted(object? sender, BanDeletedEventArgs e)
    {
        foreach (var service in BanDeletedServices)
            await ExecuteAsync((service, e) => service.OnBanDeleted(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleEmojisUpdated(object? sender, EmojisUpdatedEventArgs e)
    {
        foreach (var service in EmojisUpdatedServices)
            await ExecuteAsync((service, e) => service.OnEmojisUpdated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleStickersUpdated(object? sender, StickersUpdatedEventArgs e)
    {
        foreach (var service in StickersUpdatedServices)
            await ExecuteAsync((service, e) => service.OnStickersUpdated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleIntegrationsUpdated(object? sender, IntegrationsUpdatedEventArgs e)
    {
        foreach (var service in IntegrationsUpdatedServices)
            await ExecuteAsync((service, e) => service.OnIntegrationsUpdated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleMemberJoined(object? sender, MemberJoinedEventArgs e)
    {
        foreach (var service in MemberJoinedServices)
            await ExecuteAsync((service, e) => service.OnMemberJoined(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleMemberUpdated(object? sender, MemberUpdatedEventArgs e)
    {
        foreach (var service in MemberUpdatedServices)
            await ExecuteAsync((service, e) => service.OnMemberUpdated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleMemberLeft(object? sender, MemberLeftEventArgs e)
    {
        foreach (var service in MemberLeftServices)
            await ExecuteAsync((service, e) => service.OnMemberLeft(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleRoleCreated(object? sender, RoleCreatedEventArgs e)
    {
        foreach (var service in RoleCreatedServices)
            await ExecuteAsync((service, e) => service.OnRoleCreated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleRoleUpdated(object? sender, RoleUpdatedEventArgs e)
    {
        foreach (var service in RoleUpdatedServices)
            await ExecuteAsync((service, e) => service.OnRoleUpdated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleRoleDeleted(object? sender, RoleDeletedEventArgs e)
    {
        foreach (var service in RoleDeletedServices)
            await ExecuteAsync((service, e) => service.OnRoleDeleted(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleGuildEventCreated(object? sender, GuildEventCreatedEventArgs e)
    {
        foreach (var service in GuildEventCreatedServices)
            await ExecuteAsync((service, e) => service.OnGuildEventCreated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleGuildEventUpdated(object? sender, GuildEventUpdatedEventArgs e)
    {
        foreach (var service in GuildEventUpdatedServices)
            await ExecuteAsync((service, e) => service.OnGuildEventUpdated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleGuildEventDeleted(object? sender, GuildEventDeletedEventArgs e)
    {
        foreach (var service in GuildEventDeletedServices)
            await ExecuteAsync((service, e) => service.OnGuildEventDeleted(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleGuildEventMemberAdded(object? sender, GuildEventMemberAddedEventArgs e)
    {
        foreach (var service in GuildEventMemberAddedServices)
            await ExecuteAsync((service, e) => service.OnGuildEventMemberAdded(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleGuildEventMemberRemoved(object? sender, GuildEventMemberRemovedEventArgs e)
    {
        foreach (var service in GuildEventMemberRemovedServices)
            await ExecuteAsync((service, e) => service.OnGuildEventMemberRemoved(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleIntegrationCreated(object? sender, IntegrationCreatedEventArgs e)
    {
        foreach (var service in IntegrationCreatedServices)
            await ExecuteAsync((service, e) => service.OnIntegrationCreated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleIntegrationUpdated(object? sender, IntegrationUpdatedEventArgs e)
    {
        foreach (var service in IntegrationUpdatedServices)
            await ExecuteAsync((service, e) => service.OnIntegrationUpdated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleIntegrationDeleted(object? sender, IntegrationDeletedEventArgs e)
    {
        foreach (var service in IntegrationDeletedServices)
            await ExecuteAsync((service, e) => service.OnIntegrationDeleted(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleInteractionReceived(object? sender, InteractionReceivedEventArgs e)
    {
        foreach (var service in InteractionReceivedServices)
            await ExecuteAsync((service, e) => service.OnInteractionReceived(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleInviteCreated(object? sender, InviteCreatedEventArgs e)
    {
        foreach (var service in InviteCreatedServices)
            await ExecuteAsync((service, e) => service.OnInviteCreated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleInviteDeleted(object? sender, InviteDeletedEventArgs e)
    {
        foreach (var service in InviteDeletedServices)
            await ExecuteAsync((service, e) => service.OnInviteDeleted(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleMessageReceived(object? sender, MessageReceivedEventArgs e)
    {
        foreach (var service in MessageReceivedServices)
            await ExecuteAsync((service, e) => service.OnMessageReceived(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleMessageUpdated(object? sender, MessageUpdatedEventArgs e)
    {
        foreach (var service in MessageUpdatedServices)
            await ExecuteAsync((service, e) => service.OnMessageUpdated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleMessageDeleted(object? sender, MessageDeletedEventArgs e)
    {
        foreach (var service in MessageDeletedServices)
            await ExecuteAsync((service, e) => service.OnMessageDeleted(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleMessagesDeleted(object? sender, MessagesDeletedEventArgs e)
    {
        foreach (var service in MessagesDeletedServices)
            await ExecuteAsync((service, e) => service.OnMessagesDeleted(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleReactionAdded(object? sender, ReactionAddedEventArgs e)
    {
        foreach (var service in ReactionAddedServices)
            await ExecuteAsync((service, e) => service.OnReactionAdded(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleReactionRemoved(object? sender, ReactionRemovedEventArgs e)
    {
        foreach (var service in ReactionRemovedServices)
            await ExecuteAsync((service, e) => service.OnReactionRemoved(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleReactionsCleared(object? sender, ReactionsClearedEventArgs e)
    {
        foreach (var service in ReactionsClearedServices)
            await ExecuteAsync((service, e) => service.OnReactionsCleared(e), service, e).ConfigureAwait(false);
    }

    public async Task HandlePresenceUpdated(object? sender, PresenceUpdatedEventArgs e)
    {
        foreach (var service in PresenceUpdatedServices)
            await ExecuteAsync((service, e) => service.OnPresenceUpdated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleStageCreated(object? sender, StageCreatedEventArgs e)
    {
        foreach (var service in StageCreatedServices)
            await ExecuteAsync((service, e) => service.OnStageCreated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleStageUpdated(object? sender, StageUpdatedEventArgs e)
    {
        foreach (var service in StageUpdatedServices)
            await ExecuteAsync((service, e) => service.OnStageUpdated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleStageDeleted(object? sender, StageDeletedEventArgs e)
    {
        foreach (var service in StageDeletedServices)
            await ExecuteAsync((service, e) => service.OnStageDeleted(e), service, e).ConfigureAwait(false);
    }

    public async Task HandlePollVoteAdded(object? sender, PollVoteAddedEventArgs e)
    {
        foreach (var service in PollVoteAddedServices)
            await ExecuteAsync((service, e) => service.OnPollVoteAdded(e), service, e).ConfigureAwait(false);
    }

    public async Task HandlePollVoteRemoved(object? sender, PollVoteRemovedEventArgs e)
    {
        foreach (var service in PollVoteRemovedServices)
            await ExecuteAsync((service, e) => service.OnPollVoteRemoved(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleTypingStarted(object? sender, TypingStartedEventArgs e)
    {
        foreach (var service in TypingStartedServices)
            await ExecuteAsync((service, e) => service.OnTypingStarted(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleCurrentUserUpdated(object? sender, CurrentUserUpdatedEventArgs e)
    {
        foreach (var service in CurrentUserUpdatedServices)
            await ExecuteAsync((service, e) => service.OnCurrentUserUpdated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleVoiceStateUpdated(object? sender, VoiceStateUpdatedEventArgs e)
    {
        foreach (var service in VoiceStateUpdatedServices)
            await ExecuteAsync((service, e) => service.OnVoiceStateUpdated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleVoiceServerUpdated(object? sender, VoiceServerUpdatedEventArgs e)
    {
        foreach (var service in VoiceServerUpdatedServices)
            await ExecuteAsync((service, e) => service.OnVoiceServerUpdated(e), service, e).ConfigureAwait(false);
    }

    public async Task HandleWebhooksUpdated(object? sender, WebhooksUpdatedEventArgs e)
    {
        foreach (var service in WebhooksUpdatedServices)
            await ExecuteAsync((service, e) => service.OnWebhooksUpdated(e), service, e).ConfigureAwait(false);
    }
}

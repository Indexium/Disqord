using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Disqord.Hosting;

[EditorBrowsable(EditorBrowsableState.Never)]
public partial class DiscordClientMasterService : IHostedService
{
    public ILogger<DiscordClientMasterService> Logger { get; } = null!;

    public DiscordClientBase Client { get; }

    public DiscordClientMasterService(
        ILogger<DiscordClientMasterService> logger,
        DiscordClientBase client,
        IEnumerable<DiscordClientService> services,
        IServiceProvider serviceProvider)
        : this(client, services, serviceProvider)
    {
        Logger = logger;
    }

    internal static bool IsOverridden(DiscordClientService service, string name, params Type[] types)
    {
        var serviceType = service.GetType();
        var method = serviceType.GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic, null, types, null);
        return method != null && method.DeclaringType != null && method.DeclaringType != method.GetBaseDefinition().DeclaringType;
    }

    private static Dictionary<string, List<DiscordClientService>> BuildOverriddenServiceMap(DiscordClientService[] services)
    {
        var map = new Dictionary<string, List<DiscordClientService>>(StringComparer.Ordinal);
        if (services.Length == 0)
            return map;

        var typeOverrides = new Dictionary<Type, List<string>>();
        foreach (var service in services)
        {
            var serviceType = service.GetType();
            if (!typeOverrides.TryGetValue(serviceType, out var methodNames))
            {
                methodNames = new List<string>();
                var methods = serviceType.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic);
                for (var i = 0; i < methods.Length; i++)
                {
                    var method = methods[i];
                    if (method.DeclaringType == typeof(DiscordClientService) || method.DeclaringType == typeof(object))
                        continue;

                    if (method.GetBaseDefinition().DeclaringType == typeof(DiscordClientService))
                    {
                        methodNames.Add(method.Name);
                    }
                }

                typeOverrides[serviceType] = methodNames;
            }

            for (var i = 0; i < methodNames.Count; i++)
            {
                var name = methodNames[i];
                if (!map.TryGetValue(name, out var list))
                {
                    list = new List<DiscordClientService>();
                    map[name] = list;
                }

                list.Add(service);
            }
        }

        foreach (var list in map.Values)
        {
            if (list.Count > 1)
            {
                list.Sort(static (a, b) => b.Priority.CompareTo(a.Priority));
            }
        }

        return map;
    }

    private static DiscordClientService[] GetServices(Dictionary<string, List<DiscordClientService>> map, string name)
    {
        return map.TryGetValue(name, out var list)
            ? list.ToArray()
            : Array.Empty<DiscordClientService>();
    }

    private async ValueTask ExecuteAsync<TEventArgs>(Func<DiscordClientService, TEventArgs, ValueTask> factory,
        DiscordClientService service, TEventArgs e)
        where TEventArgs : notnull
    {
        try
        {
            await factory(service, e).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An exception occurred while executing {0}.{1}().", service.GetType().Name, "On" + e.GetType().Name.Replace("EventArgs", ""));
        }
    }

    public Task StartAsync(CancellationToken cancellationToken)
        => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken)
        => Task.CompletedTask;
}

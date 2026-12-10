using Jellyfin.Plugin.DownloadProgress.Clients;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.DownloadProgress;

/// <summary>Registers the plugin's services.</summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection
            .AddHttpClient(ServiceHttp.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            });

        serviceCollection.AddSingleton<IConfigProvider, PluginConfigProvider>();
        serviceCollection.AddSingleton<SecretStore>();
        serviceCollection.AddSingleton<ServiceHttp>();
        serviceCollection.AddSingleton<ConnectionTester>();
        serviceCollection.AddSingleton<Placeholders.TargetedRefresh>();
    }
}

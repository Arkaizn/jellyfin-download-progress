using Jellyfin.Plugin.DownloadProgress.Clients;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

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
            })
            .RemoveAllLoggers(); // the default request logging would print full URLs, SABnzbd's apikey included

        serviceCollection.AddSingleton<IConfigProvider, PluginConfigProvider>();
        serviceCollection.AddSingleton<SecretStore>();
        serviceCollection.AddSingleton<ServiceHttp>();
        serviceCollection.AddSingleton<ConnectionTester>();
        serviceCollection.AddSingleton<Placeholders.TargetedRefresh>();
        serviceCollection.TryAddSingleton(TimeProvider.System);
        serviceCollection.AddSingleton<IServiceApi, ServiceApi>();
        serviceCollection.AddSingleton<Tracking.IJellyfinIndex, Placeholders.LibraryIndex>();
        serviceCollection.AddSingleton<Tracking.SnapshotGatherer>();
        serviceCollection.AddSingleton<Tracking.TrackingStore>();
        serviceCollection.AddSingleton<Tracking.UnpackEstimator>();
        serviceCollection.AddSingleton<Tracking.ViewerRegistry>();
        serviceCollection.AddSingleton<Tracking.TrackingService>();
        serviceCollection.AddSingleton<Tracking.AdminActions>();
        serviceCollection.AddSingleton<Placeholders.PlaceholderMarker>();
        serviceCollection.AddSingleton<Placeholders.PlaceholderWriter>();
        serviceCollection.AddSingleton<Placeholders.PlaceholderManager>();
        serviceCollection.AddHostedService(sp => sp.GetRequiredService<Placeholders.PlaceholderManager>());
        serviceCollection
            .AddHttpClient(Placeholders.PlaceholderWriter.PosterClientName, c => c.Timeout = TimeSpan.FromSeconds(15))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllLoggers();
        serviceCollection.AddHostedService(sp => sp.GetRequiredService<Tracking.TrackingService>());
        serviceCollection.AddSingleton<Webhooks.IWebhookSink>(sp => sp.GetRequiredService<Tracking.TrackingService>());
    }
}

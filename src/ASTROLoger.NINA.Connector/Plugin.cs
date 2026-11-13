using ASTROLoger.NINA.Connector.Events;
using ASTROLoger.NINA.Connector.Settings;
using NINA.Plugin;
using NINA.Plugin.Interfaces;
using System.ComponentModel.Composition;

namespace ASTROLoger.NINA.Connector;

[Export(typeof(IPluginManifest))]
public sealed class Plugin : PluginBase
{
    [Import]
    public PluginSettings Settings { get; set; } = null!;

    [Import]
    public ImageEventCollector ImageEvents { get; set; } = null!;

    [Import]
    public EventDeliveryService Delivery { get; set; } = null!;

    [Import]
    public SessionStatusCollector Sessions { get; set; } = null!;

    public override Task Initialize()
    {
        Settings.Initialize();
        Delivery.Initialize();
        ImageEvents.Initialize();
        Sessions.Initialize();
        return Task.CompletedTask;
    }

    public override async Task Teardown()
    {
        await Sessions.DisposeAsync();
        ImageEvents.Dispose();
        await Delivery.DisposeAsync();
        Settings.Dispose();
    }
}

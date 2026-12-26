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
    public SnapshotServer Server { get; set; } = null!;

    [Import]
    public SessionStatusCollector Sessions { get; set; } = null!;

    public override async Task Initialize()
    {
        Settings.Initialize();
        ImageEvents.Initialize();
        Sessions.Initialize();
        await Server.InitializeAsync(Settings);
    }

    public override async Task Teardown()
    {
        await Server.DisposeAsync().ConfigureAwait(false);
        await Sessions.DisposeAsync().ConfigureAwait(false);
        ImageEvents.Dispose();
        Settings.Dispose();
    }
}

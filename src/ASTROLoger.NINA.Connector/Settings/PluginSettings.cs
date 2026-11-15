using NINA.Core.Utility;
using NINA.Profile;
using NINA.Profile.Interfaces;
using System.ComponentModel.Composition;

namespace ASTROLoger.NINA.Connector.Settings;

[Export(typeof(PluginSettings))]
[PartCreationPolicy(CreationPolicy.Shared)]
public sealed class PluginSettings : BaseINPC, IDisposable
{
    private readonly IProfileService profiles;
    private readonly PluginOptionsAccessor options;
    private bool initialized;
    private string activeAddresses = "Server is not running.";
    private string serverStatus = "";

    [ImportingConstructor]
    public PluginSettings(IProfileService profiles)
    {
        this.profiles = profiles;
        options = new PluginOptionsAccessor(profiles, Guid.Parse(new Plugin().Identifier));
    }

    public void Initialize()
    {
        if (initialized) return;
        profiles.ProfileChanged += OnProfileChanged;
        initialized = true;
        RaisePropertyChanged(nameof(PreferredPort));
        RaisePropertyChanged(nameof(ActiveAddresses));
        RaisePropertyChanged(nameof(ServerStatus));
    }

    public string PreferredPort
    {
        get => options.GetValueString(nameof(PreferredPort), "1889");
        set { options.SetValueString(nameof(PreferredPort), value?.Trim() ?? string.Empty); RaisePropertyChanged(); }
    }

    public string ActiveAddresses => activeAddresses;
    public string ServerStatus => serverStatus;

    public void SetServerInfo(string addresses, string status)
    {
        activeAddresses = addresses;
        serverStatus = status;
        RaisePropertyChanged(nameof(ActiveAddresses));
        RaisePropertyChanged(nameof(ServerStatus));
    }

    private void OnProfileChanged(object? sender, EventArgs args)
    {
        RaisePropertyChanged(nameof(PreferredPort));
    }

    public void Dispose()
    {
        if (!initialized) return;
        profiles.ProfileChanged -= OnProfileChanged;
        initialized = false;
    }
}

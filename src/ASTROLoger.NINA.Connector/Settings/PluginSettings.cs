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
        RaisePropertyChanged(nameof(Enabled));
        RaisePropertyChanged(nameof(BaseUrl));
        RaisePropertyChanged(nameof(EventPath));
    }

    public bool Enabled
    {
        get => options.GetValueBoolean(nameof(Enabled), false);
        set { options.SetValueBoolean(nameof(Enabled), value); RaisePropertyChanged(); }
    }

    public string BaseUrl
    {
        get => options.GetValueString(nameof(BaseUrl), "http://127.0.0.1:8000");
        set { options.SetValueString(nameof(BaseUrl), value?.Trim() ?? string.Empty); RaisePropertyChanged(); }
    }

    public string EventPath
    {
        get => options.GetValueString(nameof(EventPath), "/api/v1/plugins/nina/events");
        set { options.SetValueString(nameof(EventPath), value?.Trim() ?? string.Empty); RaisePropertyChanged(); }
    }

    private void OnProfileChanged(object? sender, EventArgs args)
    {
        RaisePropertyChanged(nameof(Enabled));
        RaisePropertyChanged(nameof(BaseUrl));
        RaisePropertyChanged(nameof(EventPath));
    }

    public void Dispose()
    {
        if (!initialized) return;
        profiles.ProfileChanged -= OnProfileChanged;
        initialized = false;
    }
}

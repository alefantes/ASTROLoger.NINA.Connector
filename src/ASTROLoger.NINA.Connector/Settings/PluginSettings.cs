using NINA.Core.Utility;
using NINA.Profile;
using NINA.Profile.Interfaces;
using System.ComponentModel.Composition;

namespace ASTROLoger.NINA.Connector.Settings;

[Export(typeof(PluginSettings))]
[PartCreationPolicy(CreationPolicy.Shared)]
public sealed class PluginSettings : BaseINPC, IDisposable
{
    private const string SafeServerDefaultsApplied = nameof(SafeServerDefaultsApplied);
    private readonly IProfileService profiles;
    private readonly PluginOptionsAccessor options;
    private bool initialized;
    private string activeAddresses = "Server is not running.";
    private string serverStatus = "";

    public event EventHandler? EnabledChanged;

    [ImportingConstructor]
    public PluginSettings(IProfileService profiles)
    {
        this.profiles = profiles;
        options = new PluginOptionsAccessor(profiles, Guid.Parse(new Plugin().Identifier));
    }

    public void Initialize()
    {
        if (initialized) return;
        ApplySafeServerDefaults();
        profiles.ProfileChanged += OnProfileChanged;
        initialized = true;
        RaisePropertyChanged(nameof(Enabled));
        RaisePropertyChanged(nameof(AllowLanAccess));
        RaisePropertyChanged(nameof(PreferredPort));
        RaisePropertyChanged(nameof(ActiveAddresses));
        RaisePropertyChanged(nameof(ServerStatus));
    }

    public bool Enabled
    {
        get => options.GetValueBoolean(nameof(Enabled), false);
        set
        {
            if (Enabled == value) return;
            options.SetValueBoolean(nameof(Enabled), value);
            RaisePropertyChanged();
            EnabledChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool AllowLanAccess
    {
        get => options.GetValueBoolean(nameof(AllowLanAccess), false);
        set
        {
            if (AllowLanAccess == value) return;
            options.SetValueBoolean(nameof(AllowLanAccess), value);
            RaisePropertyChanged();
            EnabledChanged?.Invoke(this, EventArgs.Empty);
        }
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
        ApplySafeServerDefaults();
        RaisePropertyChanged(nameof(Enabled));
        RaisePropertyChanged(nameof(AllowLanAccess));
        RaisePropertyChanged(nameof(PreferredPort));
        EnabledChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ApplySafeServerDefaults()
    {
        if (options.GetValueBoolean(SafeServerDefaultsApplied, false)) return;

        // Earlier versions could leave the server enabled in an existing profile.
        options.SetValueBoolean(nameof(Enabled), false);
        options.SetValueBoolean(nameof(AllowLanAccess), false);
        options.SetValueBoolean(SafeServerDefaultsApplied, true);
    }

    public void Dispose()
    {
        if (!initialized) return;
        profiles.ProfileChanged -= OnProfileChanged;
        initialized = false;
    }
}

using NINA.Core.Utility;
using NINA.Equipment.Equipment;
using NINA.Equipment.Interfaces;
using NINA.Equipment.Interfaces.ViewModel;
using NINA.WPF.Base.Interfaces.ViewModel;
using System.Reflection;
using System.Windows;

namespace ASTROLoger.NINA.Connector.Events;

internal static class EquipmentCatalogReader
{
    private static readonly Dictionary<(Type Type, string Name), PropertyInfo?> properties = new();
    private static readonly HashSet<string> reportedIssues = new();

    public static IEquipmentVM? GetEquipmentVM()
    {
        try
        {
            var mainWindowModel = Application.Current?.MainWindow?.DataContext;
            var value = GetPropertyValue(mainWindowModel, "EquipmentVM");
            if (value is null or IEquipmentVM) return value as IEquipmentVM;
            LogOnce("equipment-root-type", "ASTROLoger Connector found an unexpected N.I.N.A. EquipmentVM type");
            return null;
        }
        catch (Exception ex)
        {
            LogOnce("equipment-root-error", "ASTROLoger Connector could not access N.I.N.A. equipment choices", ex);
            return null;
        }
    }

    public static EquipmentDevicePayload ReadGroup(object? equipment, string viewModelProperty,
        DeviceInfo? info, IReadOnlyList<FilterPayload>? filters = null)
    {
        IReadOnlyList<EquipmentCatalogDevicePayload>? devices = null;
        string? selectedId = null;
        var connectedId = info?.Connected == true ? info.DeviceId : null;
        try
        {
            var deviceModel = GetPropertyValue(equipment, viewModelProperty);
            var chooserValue = GetPropertyValue(deviceModel, "DeviceChooserVM");
            var chooser = chooserValue as IDeviceChooserVM;
            if (chooserValue is not null && chooser is null)
                LogOnce($"{viewModelProperty}-chooser-type", $"ASTROLoger Connector found an unexpected {viewModelProperty} chooser type");
            if (chooser is not null)
            {
                var selected = chooser.SelectedDevice;
                selectedId = selected is null or DummyDevice ? null : selected.Id;
                var choices = chooser.Devices?.ToArray();
                if (choices is { Length: > 0 })
                {
                    devices = choices
                        .Where(device => device is not null and not DummyDevice)
                        .Select(device => ReadDevice(device, selectedId, connectedId, info?.Connected == true))
                        .ToArray();
                }
            }
        }
        catch (Exception ex)
        {
            LogOnce($"{viewModelProperty}-error", $"ASTROLoger Connector could not read {viewModelProperty} choices", ex);
        }

        return new EquipmentDevicePayload(info?.Connected, filters, devices, selectedId, connectedId);
    }

    private static object? GetPropertyValue(object? source, string name)
    {
        if (source is null) return null;
        var type = source.GetType();
        PropertyInfo? property;
        lock (properties)
        {
            if (!properties.TryGetValue((type, name), out property))
            {
                property = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
                properties[(type, name)] = property;
            }
        }
        if (property is null)
        {
            LogOnce($"{type.FullName}.{name}", $"ASTROLoger Connector cannot find N.I.N.A. equipment property {type.FullName}.{name}");
            return null;
        }
        return property.GetValue(source);
    }

    private static void LogOnce(string key, string message, Exception? error = null)
    {
        lock (reportedIssues)
        {
            if (!reportedIssues.Add(key)) return;
        }
        if (error is null) Logger.Warning(message);
        else Logger.Error(message, error);
    }

    private static EquipmentCatalogDevicePayload ReadDevice(IDevice device, string? selectedId,
        string? connectedId, bool isGroupConnected)
    {
        var id = device.Id ?? string.Empty;
        var name = device.Name ?? string.Empty;
        var displayName = device.DisplayName ?? name;
        var activeId = !string.IsNullOrEmpty(connectedId) ? connectedId : selectedId;
        var isConnected = isGroupConnected && activeId is not null &&
            string.Equals(id, activeId, StringComparison.Ordinal);
        return new EquipmentCatalogDevicePayload(id, name, displayName, device.Category,
            device is not OfflineDevice,
            selectedId is not null && string.Equals(id, selectedId, StringComparison.Ordinal),
            isConnected);
    }
}

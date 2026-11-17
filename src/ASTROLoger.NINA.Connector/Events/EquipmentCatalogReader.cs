using NINA.Equipment.Equipment;
using NINA.Equipment.Interfaces;
using NINA.Equipment.Interfaces.ViewModel;
using NINA.WPF.Base.Interfaces.ViewModel;
using System.Diagnostics;
using System.Windows;

namespace ASTROLoger.NINA.Connector.Events;

internal static class EquipmentCatalogReader
{
    public static IEquipmentVM? GetEquipmentVM()
    {
        try
        {
            var mainWindowModel = Application.Current?.MainWindow?.DataContext;
            return mainWindowModel?.GetType().GetProperty("EquipmentVM")?.GetValue(mainWindowModel) as IEquipmentVM;
        }
        catch (Exception ex)
        {
            Trace.TraceError("ASTROLoger Connector could not access N.I.N.A. equipment choices: {0}", ex.GetType().Name);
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
            var deviceModel = equipment?.GetType().GetProperty(viewModelProperty)?.GetValue(equipment);
            var chooser = deviceModel?.GetType().GetProperty("DeviceChooserVM")?.GetValue(deviceModel) as IDeviceChooserVM;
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
            Trace.TraceError("ASTROLoger Connector could not read {0} choices: {1}", viewModelProperty, ex.GetType().Name);
        }

        return new EquipmentDevicePayload(info?.Connected, filters, devices, selectedId, connectedId);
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

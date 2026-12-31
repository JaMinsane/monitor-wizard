using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace MonitorWizard.Services;

/// <param name="Id">VID_xxxx&amp;PID_xxxx, the same whichever port the device is on.</param>
public sealed record UsbDevice(string Id, string Name)
{
    public override string ToString() => $"{Name} ({Id})";
}

public static partial class UsbDevices
{
    private static readonly Guid UsbDeviceInterface = new("A5DCBF10-6530-11D2-901F-00C04FB951ED");

    public static bool IsConnected(string deviceId)
    {
        var interfaceClass = UsbDeviceInterface;

        // The list can grow between the two calls, so retry when the buffer is too small.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (CM_Get_Device_Interface_List_Size(out var length, ref interfaceClass, null, 0) != 0)
            {
                break;
            }

            var buffer = new char[length];

            if (CM_Get_Device_Interface_List(ref interfaceClass, null, buffer, length, 0) == 0)
            {
                return new string(buffer).Contains(deviceId, StringComparison.OrdinalIgnoreCase);
            }
        }

        throw new InvalidOperationException(Localizer.Get("UsbListFailed"));
    }

    /// <summary>Lists connected USB devices with the most descriptive name each one offers.</summary>
    public static List<UsbDevice> GetConnected()
    {
        var genericName = Localizer.Get("UsbDeviceGeneric");

        using var searcher = new ManagementObjectSearcher(
            "SELECT Name, PNPDeviceID FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'USB%' OR PNPDeviceID LIKE 'HID%'");

        return searcher.Get()
            .Cast<ManagementObject>()
            .Select(device => (
                Id: VidPid().Match(device["PNPDeviceID"] as string ?? string.Empty).Value.ToUpperInvariant(),
                Name: device["Name"] as string ?? string.Empty))
            .Where(device => device.Id.Length > 0 && !device.Id.StartsWith("VID_0000", StringComparison.Ordinal))
            .GroupBy(device => device.Id)
            .Where(group => !group.Any(device => device.Name.Contains("Hub", StringComparison.OrdinalIgnoreCase)))
            .Select(group => new UsbDevice(
                group.Key,
                group.Select(device => device.Name).FirstOrDefault(name => !GenericName().IsMatch(name)) ?? genericName))
            .OrderBy(device => device.Name == genericName)
            .ThenBy(device => device.Name)
            .ToList();
    }

    [GeneratedRegex("VID_[0-9A-F]{4}&PID_[0-9A-F]{4}", RegexOptions.IgnoreCase)]
    private static partial Regex VidPid();

    [GeneratedRegex("^$|^(USB|HID)[ -]|^(HID|Microsoft)|^System", RegexOptions.IgnoreCase)]
    private static partial Regex GenericName();

    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_List_SizeW", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_Interface_List_Size(
        out uint length, ref Guid interfaceClass, string? deviceId, uint flags);

    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_ListW", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_Interface_List(
        ref Guid interfaceClass, string? deviceId, [Out] char[] buffer, uint length, uint flags);
}

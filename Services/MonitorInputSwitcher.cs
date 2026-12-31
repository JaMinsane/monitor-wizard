using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace MonitorWizard.Services;

/// <summary>A connected monitor. DeviceId is unique; HardwareId identifies the model.</summary>
public sealed record ConnectedMonitor(string DeviceId, string HardwareId, string Name, bool IsPrimary);

public sealed record MonitorDisplayInfo(
    ConnectedMonitor Monitor,
    uint? Brightness,
    uint? Contrast,
    uint? Sharpness,
    byte? ActiveInput,
    IReadOnlyList<byte> SupportedInputs);

public sealed record MonitorDisplaySettings(
    ConnectedMonitor Monitor,
    uint? Brightness,
    uint? Contrast,
    uint? Sharpness,
    byte? ActiveInput);

public sealed record ApplySettingsResult(bool Success, string Message);

/// <summary>
/// Talks to monitors over DDC/CI. Calls block, so run them off the UI thread.
/// </summary>
public sealed partial class MonitorInputSwitcher
{
    private const byte BrightnessVcpCode = 0x10;
    private const byte ContrastVcpCode = 0x12;
    private const byte InputSourceVcpCode = 0x60;
    private const byte SharpnessVcpCode = 0x87;
    private const int VcpNotSupportedError = unchecked((int)0xC0262584);

    // The Samsung drops more than half of the messages, in bursts of a few seconds.
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(200);

    // One conversation at a time per monitor; different monitors can run in parallel.
    private readonly ConcurrentDictionary<string, object> _monitorLocks = new();
    private readonly ConcurrentDictionary<string, IReadOnlyList<byte>> _supportedInputs = new();

    public IReadOnlyList<ConnectedMonitor> GetMonitors()
    {
        var identities = GetMonitorIdentitiesByDeviceId();

        return EnumerateDisplays()
            .Select(display =>
            {
                var hardwareId = GetMonitorHardwareId(NormalizeMonitorDeviceId(display.DeviceId));
                return new ConnectedMonitor(
                    display.DeviceId,
                    hardwareId,
                    GetDisplayName(hardwareId, display.DeviceId, identities),
                    IsPrimaryMonitor(display.Handle));
            })
            .ToList();
    }

    public MonitorDisplayInfo GetDisplay(ConnectedMonitor monitor)
    {
        var elapsed = Stopwatch.StartNew();

        return new MonitorDisplayInfo(
            monitor,
            ReadPercentage(BrightnessVcpCode),
            ReadPercentage(ContrastVcpCode),
            ReadPercentage(SharpnessVcpCode),
            (byte?)(Read(InputSourceVcpCode) & 0xFF),
            GetSupportedInputs(monitor));

        uint? ReadPercentage(byte vcpCode) => Read(vcpCode) is { } value ? Math.Min(value, 100) : null;

        uint? Read(byte vcpCode)
        {
            while (true)
            {
                var (value, canRetry) = WithMonitor(monitor.DeviceId, handle => ReadVcp(handle, vcpCode), (null, true));

                if (value is not null || !canRetry || elapsed.Elapsed > ReadTimeout)
                {
                    return value;
                }

                Thread.Sleep(RetryDelay);
            }
        }
    }

    /// <summary>Returns the active input, or null when the monitor does not answer.</summary>
    public byte? ReadInput(ConnectedMonitor monitor) => WithMonitor(monitor.DeviceId, ReadInput, null);

    /// <summary>
    /// Sends the input change. True only means the command was sent: some monitors accept it
    /// and stay where they were, so confirm with <see cref="ReadInput(ConnectedMonitor)"/>.
    /// </summary>
    public bool SendInput(ConnectedMonitor monitor, byte input) =>
        WithMonitor(
            monitor.DeviceId,
            handle => NativeMethods.SetVCPFeature(handle, InputSourceVcpCode, input),
            false);

    public IReadOnlyList<byte> GetSupportedInputs(ConnectedMonitor monitor) =>
        _supportedInputs.GetOrAdd(monitor.HardwareId, _ =>
        {
            var inputs = WithMonitor(monitor.DeviceId, ReadSupportedInputs, []);
            return inputs.Count > 0 ? inputs : InputSources.GetDefaults(monitor.HardwareId);
        });

    public ApplySettingsResult ApplySettings(MonitorDisplaySettings settings)
    {
        var applied = new List<string>();
        var failed = new List<string>();

        // The input goes last: after it changes, the monitor may stop answering for a while.
        Apply(Localizer.Get("SettingBrightness"), BrightnessVcpCode, settings.Brightness);
        Apply(Localizer.Get("SettingContrast"), ContrastVcpCode, settings.Contrast);
        Apply(Localizer.Get("SettingSharpness"), SharpnessVcpCode, settings.Sharpness);
        Apply(Localizer.Get("SettingInput"), InputSourceVcpCode, settings.ActiveInput);

        return new ApplySettingsResult(failed.Count == 0, BuildApplyMessage(applied, failed));

        void Apply(string name, byte vcpCode, uint? value)
        {
            if (value is not { } newValue)
            {
                return;
            }

            var elapsed = Stopwatch.StartNew();
            bool sent;

            while (!(sent = WithMonitor(
                settings.Monitor.DeviceId,
                handle => NativeMethods.SetVCPFeature(handle, vcpCode, newValue),
                false)) && elapsed.Elapsed < WriteTimeout)
            {
                Thread.Sleep(RetryDelay);
            }

            (sent ? applied : failed).Add(name);
        }
    }

    private T WithMonitor<T>(string deviceId, Func<IntPtr, T> action, T missing)
    {
        lock (_monitorLocks.GetOrAdd(deviceId, _ => new object()))
        {
            // Open a fresh handle every time: they go stale when the display layout changes.
            var display = EnumerateDisplays().FirstOrDefault(candidate => candidate.DeviceId == deviceId);

            if (display.DeviceId is null ||
                !NativeMethods.GetNumberOfPhysicalMonitorsFromHMONITOR(display.Handle, out var count) ||
                count == 0)
            {
                return missing;
            }

            var physicalMonitors = new NativeMethods.PhysicalMonitor[count];

            if (!NativeMethods.GetPhysicalMonitorsFromHMONITOR(display.Handle, count, physicalMonitors))
            {
                return missing;
            }

            try
            {
                return action(physicalMonitors[0].Handle);
            }
            finally
            {
                NativeMethods.DestroyPhysicalMonitors(count, physicalMonitors);
            }
        }
    }

    private static List<(IntPtr Handle, string DeviceId)> EnumerateDisplays()
    {
        var handles = new List<IntPtr>();

        NativeMethods.EnumDisplayMonitors(
            IntPtr.Zero,
            IntPtr.Zero,
            (monitorHandle, _, _, _) =>
            {
                handles.Add(monitorHandle);
                return true;
            },
            IntPtr.Zero);

        return handles
            .Select(handle => (Handle: handle, DeviceId: GetMonitorDeviceId(handle)))
            .Where(display => !string.IsNullOrWhiteSpace(display.DeviceId))
            .Select(display => (display.Handle, display.DeviceId!))
            .ToList();
    }

    private static byte? ReadInput(IntPtr monitorHandle)
    {
        // Only the low byte is the input; the Dell reports extra data in the high byte.
        return (byte?)(ReadVcp(monitorHandle, InputSourceVcpCode).Value & 0xFF);
    }

    private static (uint? Value, bool CanRetry) ReadVcp(IntPtr monitorHandle, byte vcpCode)
    {
        return NativeMethods.GetVCPFeatureAndVCPFeatureReply(monitorHandle, vcpCode, out _, out var value, out _)
            ? (value, false)
            : (null, Marshal.GetLastPInvokeError() != VcpNotSupportedError);
    }

    private static IReadOnlyList<byte> ReadSupportedInputs(IntPtr monitorHandle)
    {
        if (!NativeMethods.GetCapabilitiesStringLength(monitorHandle, out var length) || length == 0)
        {
            return [];
        }

        var capabilities = new byte[length];

        if (!NativeMethods.CapabilitiesRequestAndCapabilitiesReply(monitorHandle, capabilities, length))
        {
            return [];
        }

        // Example: "...vcp(02 04 14(05 08) 60(01 0F 11 ) AA(01))..."
        var match = InputCapabilities().Match(Encoding.ASCII.GetString(capabilities));

        return match.Groups[1].Value
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(code => byte.Parse(code, NumberStyles.HexNumber, CultureInfo.InvariantCulture))
            .ToList();
    }

    [GeneratedRegex(@"\b60\s*\(((?:\s*[0-9A-Fa-f]{2})+)\s*\)")]
    private static partial Regex InputCapabilities();

    private static string? GetMonitorDeviceId(IntPtr displayHandle)
    {
        var monitorInfo = new NativeMethods.MonitorInfoEx
        {
            Size = Marshal.SizeOf<NativeMethods.MonitorInfoEx>()
        };

        if (!NativeMethods.GetMonitorInfo(displayHandle, ref monitorInfo))
        {
            return null;
        }

        var displayDevice = new NativeMethods.DisplayDevice
        {
            Size = Marshal.SizeOf<NativeMethods.DisplayDevice>()
        };

        return NativeMethods.EnumDisplayDevices(monitorInfo.DeviceName, 0, ref displayDevice, 0)
            ? displayDevice.DeviceId
            : null;
    }

    private static bool IsPrimaryMonitor(IntPtr displayHandle)
    {
        var monitorInfo = new NativeMethods.MonitorInfoEx
        {
            Size = Marshal.SizeOf<NativeMethods.MonitorInfoEx>()
        };

        return NativeMethods.GetMonitorInfo(displayHandle, ref monitorInfo) &&
            (monitorInfo.Flags & NativeMethods.MonitorInfoPrimary) == NativeMethods.MonitorInfoPrimary;
    }

    private static string BuildApplyMessage(IReadOnlyCollection<string> appliedSettings, IReadOnlyCollection<string> failedSettings)
    {
        if (failedSettings.Count > 0)
        {
            return Localizer.Format("ApplyFailed", string.Join(", ", failedSettings));
        }

        return appliedSettings.Count == 0
            ? Localizer.Get("NoChangesTitle")
            : Localizer.Format("ApplyDone", string.Join(", ", appliedSettings));
    }

    private static Dictionary<string, MonitorIdentity> GetMonitorIdentitiesByDeviceId()
    {
        var identities = new Dictionary<string, MonitorIdentity>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\wmi",
                "SELECT InstanceName, ManufacturerName, UserFriendlyName, ProductCodeID FROM WmiMonitorID");

            foreach (ManagementObject monitor in searcher.Get().Cast<ManagementObject>())
            {
                var instanceName = monitor["InstanceName"] as string;

                if (string.IsNullOrWhiteSpace(instanceName))
                {
                    continue;
                }

                var deviceId = NormalizeMonitorDeviceId(instanceName);

                if (string.IsNullOrWhiteSpace(deviceId))
                {
                    continue;
                }

                var manufacturerCode = DecodeWmiString(monitor["ManufacturerName"]);
                var manufacturer = GetManufacturerName(manufacturerCode);
                var model = DecodeWmiString(monitor["UserFriendlyName"]);
                var productCode = DecodeWmiString(monitor["ProductCodeID"]);

                AddMonitorIdentityAliases(
                    identities,
                    deviceId,
                    new MonitorIdentity(manufacturer, model, productCode));
            }
        }
        catch (ManagementException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        return identities;
    }

    private static string GetDisplayName(
        string fallbackDescription,
        string? monitorDeviceId,
        IReadOnlyDictionary<string, MonitorIdentity> identities)
    {
        if (!string.IsNullOrWhiteSpace(monitorDeviceId) &&
            TryGetMonitorIdentity(monitorDeviceId, identities, out var identity))
        {
            if (!string.IsNullOrWhiteSpace(identity.Model))
            {
                // Some models already include the brand, such as "DELL P2419H".
                if (identity.Model.StartsWith(identity.Manufacturer + " ", StringComparison.OrdinalIgnoreCase))
                {
                    return identity.Manufacturer + identity.Model[identity.Manufacturer.Length..];
                }

                return string.IsNullOrWhiteSpace(identity.Manufacturer)
                    ? identity.Model
                    : $"{identity.Manufacturer} {identity.Model}";
            }

            if (!string.IsNullOrWhiteSpace(identity.Manufacturer) &&
                !string.IsNullOrWhiteSpace(identity.ProductCode))
            {
                return $"{identity.Manufacturer} {identity.ProductCode}";
            }

            if (!string.IsNullOrWhiteSpace(identity.Manufacturer))
            {
                return identity.Manufacturer;
            }
        }

        return fallbackDescription;
    }

    private static string NormalizeMonitorDeviceId(string deviceId)
    {
        var normalized = deviceId
            .Replace(@"\\?\", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace('#', '\\')
            .Replace("DISPLAY\\", @"MONITOR\", StringComparison.OrdinalIgnoreCase);

        var suffixIndex = normalized.IndexOf("_0", StringComparison.OrdinalIgnoreCase);

        if (suffixIndex > 0)
        {
            normalized = normalized[..suffixIndex];
        }

        suffixIndex = normalized.IndexOf("\\{", StringComparison.OrdinalIgnoreCase);

        if (suffixIndex > 0)
        {
            normalized = normalized[..suffixIndex];
        }

        return normalized.Trim('\\');
    }

    private static void AddMonitorIdentityAliases(
        IDictionary<string, MonitorIdentity> identities,
        string deviceId,
        MonitorIdentity identity)
    {
        var normalized = NormalizeMonitorDeviceId(deviceId);

        if (!string.IsNullOrWhiteSpace(normalized))
        {
            identities[normalized] = identity;
        }

        var hardwareId = GetMonitorHardwareId(normalized);

        if (!string.IsNullOrWhiteSpace(hardwareId))
        {
            identities[hardwareId] = identity;
        }
    }

    private static bool TryGetMonitorIdentity(
        string deviceId,
        IReadOnlyDictionary<string, MonitorIdentity> identities,
        out MonitorIdentity identity)
    {
        var normalized = NormalizeMonitorDeviceId(deviceId);

        if (identities.TryGetValue(normalized, out identity!))
        {
            return true;
        }

        var hardwareId = GetMonitorHardwareId(normalized);

        if (!string.IsNullOrWhiteSpace(hardwareId) &&
            identities.TryGetValue(hardwareId, out identity!))
        {
            return true;
        }

        identity = default!;
        return false;
    }

    private static string GetMonitorHardwareId(string normalizedDeviceId)
    {
        var parts = normalizedDeviceId.Split('\\', StringSplitOptions.RemoveEmptyEntries);

        return parts.Length >= 2
            ? parts[1]
            : string.Empty;
    }

    private static string DecodeWmiString(object value)
    {
        if (value is not ushort[] data)
        {
            return string.Empty;
        }

        var chars = data
            .TakeWhile(character => character != 0)
            .Select(character => (char)character)
            .ToArray();

        return new string(chars).Trim();
    }

    private static string GetManufacturerName(string manufacturerCode)
    {
        return ManufacturerNames.TryGetValue(manufacturerCode, out var manufacturerName)
            ? manufacturerName
            : manufacturerCode;
    }

    private sealed record MonitorIdentity(string Manufacturer, string Model, string ProductCode);

    private static readonly Dictionary<string, string> ManufacturerNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ACR"] = "Acer",
        ["AOC"] = "AOC",
        ["APP"] = "Apple",
        ["ASU"] = "ASUS",
        ["AUS"] = "ASUS",
        ["BNQ"] = "BenQ",
        ["DEL"] = "Dell",
        ["GSM"] = "LG",
        ["HWP"] = "HP",
        ["LEN"] = "Lenovo",
        ["MSI"] = "MSI",
        ["PHL"] = "Philips",
        ["SAM"] = "Samsung",
        ["SEC"] = "Samsung",
        ["SNY"] = "Sony",
        ["VSC"] = "ViewSonic"
    };

    private static partial class NativeMethods
    {
        internal const uint MonitorInfoPrimary = 0x00000001;

        internal delegate bool MonitorEnumProc(
            IntPtr monitorHandle,
            IntPtr deviceContextHandle,
            IntPtr rect,
            IntPtr data);

        [StructLayout(LayoutKind.Sequential)]
        internal struct Rect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct MonitorInfoEx
        {
            public int Size;
            public Rect Monitor;
            public Rect Work;
            public uint Flags;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct DisplayDevice
        {
            public int Size;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceString;

            public uint StateFlags;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceId;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceKey;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct PhysicalMonitor
        {
            public IntPtr Handle;

            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string Description;
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool EnumDisplayMonitors(
            IntPtr deviceContextHandle,
                IntPtr clippingRect,
                MonitorEnumProc callback,
                IntPtr data);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetMonitorInfo(
            IntPtr monitorHandle,
            ref MonitorInfoEx monitorInfo);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool EnumDisplayDevices(
            string deviceName,
            uint deviceNumber,
            ref DisplayDevice displayDevice,
            uint flags);

        [DllImport("dxva2.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(
            IntPtr monitorHandle,
            out uint numberOfPhysicalMonitors);

        [DllImport("dxva2.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetPhysicalMonitorsFromHMONITOR(
            IntPtr monitorHandle,
            uint physicalMonitorArraySize,
            [Out] PhysicalMonitor[] physicalMonitorArray);

        [DllImport("dxva2.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool DestroyPhysicalMonitors(
            uint physicalMonitorArraySize,
            [In] PhysicalMonitor[] physicalMonitorArray);

        [DllImport("dxva2.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetVCPFeature(
            IntPtr monitorHandle,
            byte vcpCode,
            uint newValue);

        [DllImport("dxva2.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetVCPFeatureAndVCPFeatureReply(
            IntPtr monitorHandle,
            byte vcpCode,
            out uint vcpCodeType,
            out uint currentValue,
            out uint maximumValue);

        [DllImport("dxva2.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetCapabilitiesStringLength(
            IntPtr monitorHandle,
            out uint length);

        [DllImport("dxva2.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CapabilitiesRequestAndCapabilitiesReply(
            IntPtr monitorHandle,
            [Out] byte[] capabilities,
            uint length);
    }
}

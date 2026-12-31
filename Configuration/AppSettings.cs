using System.Text.Json;
using System.Text.Json.Serialization;

namespace MonitorWizard.Configuration;

/// <summary>The computer a monitor can be showing.</summary>
public enum SetupTarget
{
    Pc,
    Laptop
}

/// <summary>Which input each computer is plugged into, for one monitor model.</summary>
public sealed class MonitorProfile
{
    public string HardwareId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public byte? PcInput { get; set; }

    public byte? LaptopInput { get; set; }

    public byte? GetInput(SetupTarget target) => target == SetupTarget.Pc ? PcInput : LaptopInput;

    public void SetInput(SetupTarget target, byte input)
    {
        if (target == SetupTarget.Pc)
        {
            PcInput = input;
        }
        else
        {
            LaptopInput = input;
        }
    }
}

public sealed class AppSettings
{
    /// <summary>App language, or empty to follow Windows.</summary>
    public string Language { get; set; } = string.Empty;

    public string PcName { get; set; } = "PC";

    public string LaptopName { get; set; } = "Mac";

    public bool AutoSwitchEnabled { get; set; } = true;

    public bool DebugFileLogging { get; set; } = true;

    /// <summary>USB device that moves with the physical USB switch, as VID_xxxx&amp;PID_xxxx.</summary>
    public string UsbDeviceId { get; set; } = "VID_17A0&PID_0310";

    public string UsbDeviceName { get; set; } = "Samson Meteor Mic";

    public List<MonitorProfile> Monitors { get; set; } =
    [
        new() { HardwareId = "SAM1016", Name = "Samsung LU28R55", PcInput = 0x0F, LaptopInput = 0x05 },
        new() { HardwareId = "DELD0DA", Name = "Dell P2419H", PcInput = 0x11, LaptopInput = 0x0F }
    ];

    public string GetName(SetupTarget target) => target == SetupTarget.Pc ? PcName : LaptopName;

    public MonitorProfile? FindProfile(string hardwareId) =>
        Monitors.FirstOrDefault(monitor => monitor.HardwareId.Equals(hardwareId, StringComparison.OrdinalIgnoreCase));

    public MonitorProfile GetOrAddProfile(string hardwareId, string name)
    {
        var profile = FindProfile(hardwareId);

        if (profile is null)
        {
            profile = new MonitorProfile { HardwareId = hardwareId, Name = name };
            Monitors.Add(profile);
        }

        return profile;
    }
}

// Source-generated so it keeps working in trimmed Release builds.
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class AppSettingsJsonContext : JsonSerializerContext;

/// <summary>Loads and saves the settings file in %LOCALAPPDATA%\MonitorWizard.</summary>
public sealed class SettingsStore
{
    public static string DataFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MonitorWizard");

    private static readonly string FilePath = Path.Combine(DataFolder, "settings.json");

    public SettingsStore()
    {
        Current = Load();
    }

    public AppSettings Current { get; }

    /// <summary>Problem found while loading, to be logged once the log exists.</summary>
    public string? LoadError { get; private set; }

    public event Action? Changed;

    public void Save()
    {
        Directory.CreateDirectory(DataFolder);

        // Write to a side file first so a crash cannot leave a half-written settings file.
        var temporaryPath = FilePath + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(Current, AppSettingsJsonContext.Default.AppSettings));
        File.Move(temporaryPath, FilePath, overwrite: true);

        Changed?.Invoke();
    }

    private AppSettings Load()
    {
        if (!File.Exists(FilePath))
        {
            return new AppSettings();
        }

        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(FilePath), AppSettingsJsonContext.Default.AppSettings)
                ?? new AppSettings();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            LoadError = ex.Message;

            try
            {
                File.Copy(FilePath, FilePath + ".bad", overwrite: true);
            }
            catch (Exception copyError) when (copyError is IOException or UnauthorizedAccessException)
            {
                // Keeping a copy is best effort.
            }

            return new AppSettings();
        }
    }
}

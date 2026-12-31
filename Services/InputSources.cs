namespace MonitorWizard.Services;

/// <summary>
/// Names for the DDC/CI input codes (VCP 0x60). Monitors do not agree on them:
/// the Dell uses 0x11 for HDMI, while the Samsung uses 0x05.
/// </summary>
public static class InputSources
{
    private static readonly Dictionary<byte, string> Names = new()
    {
        [0x01] = "VGA",
        [0x02] = "VGA 2",
        [0x03] = "DVI",
        [0x04] = "DVI 2",
        [0x05] = "HDMI",
        [0x06] = "HDMI 2",
        [0x0F] = "DisplayPort",
        [0x10] = "DisplayPort 2",
        [0x11] = "HDMI",
        [0x12] = "HDMI 2",
        [0x1B] = "USB-C"
    };

    public static string GetName(byte input) =>
        Names.TryGetValue(input, out var name) ? name : Localizer.Format("UnknownInput", $"0x{input:X2}");

    /// <summary>Likely inputs for monitors that do not report their own list.</summary>
    public static IReadOnlyList<byte> GetDefaults(string hardwareId) =>
        hardwareId.StartsWith("SAM", StringComparison.OrdinalIgnoreCase)
            ? [0x0F, 0x05, 0x06]
            : [0x0F, 0x10, 0x11, 0x12, 0x1B];

    public static List<InputOption> ToOptions(IEnumerable<byte> inputs, params byte?[] alsoInclude) =>
        inputs
            .Concat(alsoInclude.OfType<byte>())
            .Distinct()
            .Order()
            .Select(input => new InputOption(input))
            .ToList();
}

public sealed record InputOption(byte Input)
{
    // Get-only: the XAML compiler cannot handle init-only properties.
    public byte Input { get; } = Input;

    public override string ToString() => $"{InputSources.GetName(Input)} (0x{Input:X2})";
}

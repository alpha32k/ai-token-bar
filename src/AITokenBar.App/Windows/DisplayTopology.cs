using System.Drawing;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Screen = System.Windows.Forms.Screen;

namespace AITokenBar.App.Windows;

public readonly record struct DisplayArea(
    string Id, string DeviceName, Rectangle Bounds, Rectangle WorkArea, bool IsPrimary);

public static class DisplayTopology
{
    private const uint GetDeviceInterfaceName = 1;

    public static IReadOnlyList<DisplayArea> GetDisplays() =>
        Screen.AllScreens
            .Select(screen => new DisplayArea(GetDisplayId(screen.DeviceName), screen.DeviceName,
                screen.Bounds, screen.WorkingArea, screen.Primary))
            .OrderByDescending(display => display.IsPrimary)
            .ThenBy(display => display.DeviceName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public static DisplayArea Select(IReadOnlyList<DisplayArea> displays, string? savedId)
    {
        if (displays.Count == 0)
            throw new ArgumentException("At least one display is required.", nameof(displays));

        DisplayArea? primary = null;
        DisplayArea? deviceNameMatch = null;
        foreach (var display in displays)
        {
            if (string.Equals(display.Id, savedId, StringComparison.OrdinalIgnoreCase))
                return display;
            if (string.Equals(display.DeviceName, savedId, StringComparison.OrdinalIgnoreCase))
                deviceNameMatch ??= display;
            if (display.IsPrimary)
                primary ??= display;
        }

        return deviceNameMatch ?? primary ?? displays[0];
    }

    public static int GetLeft(DisplayArea display, int physicalWindowWidth, double horizontalPosition)
    {
        var width = Math.Max(physicalWindowWidth, 0);
        var (minLeft, maxLeft) = GetLeftLimits(display, width);
        var position = double.IsNaN(horizontalPosition) ? 0.5 : Math.Clamp(horizontalPosition, 0, 1);
        // Save a center relative to the whole monitor so changing widths preserves the anchor.
        var left = display.Bounds.Left + position * display.Bounds.Width - width / 2.0;
        return (int)Math.Round(Math.Clamp(left, minLeft, maxLeft));
    }

    public static double GetPosition(DisplayArea display, int physicalNotchWidth, double desiredCenterX)
    {
        if (display.Bounds.Width <= 0 || double.IsNaN(desiredCenterX))
            return 0.5;

        var width = Math.Max(physicalNotchWidth, 0);
        var (minLeft, maxLeft) = GetLeftLimits(display, width);
        var halfWidth = width / 2.0;
        var centerX = Math.Clamp(desiredCenterX, minLeft + halfWidth, maxLeft + halfWidth);
        return Math.Clamp((centerX - display.Bounds.Left) / display.Bounds.Width, 0, 1);
    }

    private static (int MinLeft, int MaxLeft) GetLeftLimits(DisplayArea display, int width)
    {
        var usable = Rectangle.Intersect(display.Bounds, display.WorkArea);
        if (usable.Width <= 0 || usable.Height <= 0)
            usable = display.Bounds;
        return (usable.Left, usable.Left + Math.Max(0, usable.Width - width));
    }

    private static string GetDisplayId(string deviceName)
    {
        var monitor = new DisplayDevice { Size = (uint)Marshal.SizeOf<DisplayDevice>() };
        if (!EnumDisplayDevicesW(deviceName, 0, ref monitor, GetDeviceInterfaceName) ||
            string.IsNullOrWhiteSpace(monitor.DeviceId))
            return deviceName;

        // Store a repeatable fingerprint of the Windows monitor interface, omitting its raw path.
        var identifier = Encoding.Unicode.GetBytes(monitor.DeviceId.ToUpperInvariant());
        return Convert.ToHexString(SHA256.HashData(identifier));
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevicesW(string device, uint deviceIndex, ref DisplayDevice displayDevice, uint flags);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public uint Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string? DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string? DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string? DeviceId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string? DeviceKey;
    }
}

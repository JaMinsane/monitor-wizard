using System.ComponentModel;
using System.Runtime.InteropServices;

namespace MonitorWizard.Services;

/// <summary>
/// Raises <see cref="DevicesChanged"/> when any USB device is plugged or unplugged.
/// Windows calls back directly, so nothing is polled. The event comes on a system thread.
/// </summary>
public sealed class UsbDeviceWatcher : IDisposable
{
    private readonly NativeMethods.NotifyCallback _callback;
    private IntPtr _registration;

    public UsbDeviceWatcher()
    {
        _callback = (_, _, _, _, _) =>
        {
            DevicesChanged?.Invoke();
            return 0;
        };

        var filter = new NativeMethods.NotifyFilter
        {
            Size = Marshal.SizeOf<NativeMethods.NotifyFilter>(),
            InterfaceClass = new Guid("A5DCBF10-6530-11D2-901F-00C04FB951ED")
        };

        var result = NativeMethods.CM_Register_Notification(ref filter, IntPtr.Zero, _callback, out _registration);

        if (result != 0)
        {
            throw new Win32Exception(Localizer.Format("UsbNotificationsFailed", result));
        }
    }

    public event Action? DevicesChanged;

    public void Dispose()
    {
        if (_registration != IntPtr.Zero)
        {
            NativeMethods.CM_Unregister_Notification(_registration);
            _registration = IntPtr.Zero;
        }
    }

    private static class NativeMethods
    {
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        internal delegate uint NotifyCallback(
            IntPtr registration, IntPtr context, int action, IntPtr eventData, uint eventDataSize);

        // CM_NOTIFY_FILTER: four DWORDs and a union whose largest member is WCHAR[200].
        [StructLayout(LayoutKind.Explicit, Size = 416)]
        internal struct NotifyFilter
        {
            [FieldOffset(0)]
            public int Size;

            // Offsets 4 to 12 stay zero: no flags, and filter type "device interface".
            [FieldOffset(16)]
            public Guid InterfaceClass;
        }

        [DllImport("cfgmgr32.dll")]
        internal static extern uint CM_Register_Notification(
            ref NotifyFilter filter, IntPtr context, NotifyCallback callback, out IntPtr registration);

        [DllImport("cfgmgr32.dll")]
        internal static extern uint CM_Unregister_Notification(IntPtr registration);
    }
}

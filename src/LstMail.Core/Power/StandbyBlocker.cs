using System.ComponentModel;
using System.Runtime.InteropServices;

namespace LstMail.Core.Power;

/// <summary>
/// Verhindert per Power-Request (PowerRequestSystemRequired), dass Windows bei Leerlauf in den
/// Standby wechselt. Sichtbar mit "powercfg /requests". Der Request ist an das Handle gebunden
/// (nicht an einen Thread) und damit fuer Dienste geeignet.
/// </summary>
public sealed partial class StandbyBlocker : IDisposable
{
    private const uint PowerRequestContextVersion = 0;
    private const uint PowerRequestContextSimpleString = 0x1;
    private const int PowerRequestSystemRequired = 1;

    private IntPtr _request = IntPtr.Zero;
    private IntPtr _reasonString = IntPtr.Zero;

    public bool IsActive => _request != IntPtr.Zero;

    public void Enable(string reason)
    {
        if (IsActive)
            return;

        _reasonString = Marshal.StringToHGlobalUni(reason);
        var context = new ReasonContext
        {
            Version = PowerRequestContextVersion,
            Flags = PowerRequestContextSimpleString,
            SimpleReasonString = _reasonString,
        };

        var handle = PowerCreateRequest(ref context);
        if (handle == IntPtr.Zero || handle == new IntPtr(-1))
        {
            var error = Marshal.GetLastPInvokeError();
            FreeReason();
            throw new Win32Exception(error, "PowerCreateRequest ist fehlgeschlagen.");
        }

        if (!PowerSetRequest(handle, PowerRequestSystemRequired))
        {
            var error = Marshal.GetLastPInvokeError();
            CloseHandle(handle);
            FreeReason();
            throw new Win32Exception(error, "PowerSetRequest ist fehlgeschlagen.");
        }

        _request = handle;
    }

    public void Disable()
    {
        if (_request != IntPtr.Zero)
        {
            PowerClearRequest(_request, PowerRequestSystemRequired);
            CloseHandle(_request);
            _request = IntPtr.Zero;
        }
        FreeReason();
    }

    public void Dispose() => Disable();

    private void FreeReason()
    {
        if (_reasonString != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_reasonString);
            _reasonString = IntPtr.Zero;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ReasonContext
    {
        public uint Version;
        public uint Flags;
        public IntPtr SimpleReasonString;
        // Platzhalter fuer den Rest der Union (Detailed-Variante), damit die Struktur
        // die native Groesse hat.
        public IntPtr Reserved1;
        public IntPtr Reserved2;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial IntPtr PowerCreateRequest(ref ReasonContext context);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PowerSetRequest(IntPtr powerRequest, int requestType);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PowerClearRequest(IntPtr powerRequest, int requestType);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);
}

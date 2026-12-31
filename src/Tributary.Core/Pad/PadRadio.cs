using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
namespace Tributary.Pad;

/// <summary>
/// The Bluetooth side of the controller. When it is switched off, Windows may keep its entry, and whoever has it open keeps it. Only the
/// connection shows then whether it is there. When the PC ends the connection, the entry goes, and everybody loses the controller.
/// </summary>
static unsafe partial class PadRadio
{
    /// <summary>Every wireless DualSense that Windows has an entry for, also while it is switched off. As Device Manager shows them.</summary>
    public static string[] Known()
    {
        if (CM_Get_Device_ID_List_SizeW(out int n, "HID", 1) != 0 || n < 2) return []; var b = new char[n]; fixed (char* p = b) if (CM_Get_Device_ID_ListW("HID", p, n, 1) != 0) return [];
        return [.. new string(b).Split('\0', StringSplitOptions.RemoveEmptyEntries).Where(PadLink.Ours).Select(x => x.ToUpperInvariant())];
    }
    /// <summary>Whether the connection is up. True when Windows doesn't say, because then only trying helps.</summary>
    public static bool Linked(string instance)
    {
        ulong a = AddressOf(instance); if (a == 0) return true; using var r = Radio(); if (r == null) return true;
        var i = stackalloc byte[Info]; new Span<byte>(i, Info).Clear(); *(int*)i = Info; *(ulong*)(i + 8) = a; return BluetoothGetDeviceInfo(r, i) != 0 || *(int*)(i + 20) != 0;
    }
    /// <summary>Ends the connection, which switches the controller off. It stays paired, and its PS button brings it back.</summary>
    public static bool Drop(string instance)
    {
        ulong a = AddressOf(instance); if (a == 0) return false; using var r = Radio(); return r != null && DeviceIoControl(r, Disconnect, &a, 8, null, 0, out _, 0);
    }

    /// <summary>The address at the end of a Bluetooth entry, or 0.</summary>
    public static ulong Address(string entry)
    {
        int end = entry.LastIndexOf('_'); return entry.StartsWith("BTHENUM", StringComparison.OrdinalIgnoreCase) && end > 12 && ulong.TryParse(entry.AsSpan(end - 12, 12), NumberStyles.AllowHexSpecifier, null, out ulong a) ? a : 0;
    }
    static ulong AddressOf(string instance)
    {
        if (instance == "" || CM_Locate_DevNodeW(out int d, instance, 0) != 0 || CM_Get_Parent(out int up, d, 0) != 0) return 0; var b = stackalloc char[256]; return CM_Get_Device_IDW(up, b, 256, 0) == 0 ? Address(new string(b)) : 0;
    }
    static SafeFileHandle? Radio() { int size = 4; var find = BluetoothFindFirstRadio(&size, out var r); if (find == 0) { r.Dispose(); return null; } BluetoothFindRadioClose(find); return r; }

    const int Info = 560, Disconnect = 0x41000C;
    [LibraryImport("cfgmgr32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int CM_Get_Device_ID_List_SizeW(out int size, string filter, int flags);
    [LibraryImport("cfgmgr32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int CM_Get_Device_ID_ListW(string filter, char* to, int size, int flags);
    [LibraryImport("cfgmgr32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int CM_Locate_DevNodeW(out int node, string id, int flags);
    [LibraryImport("cfgmgr32.dll")] private static partial int CM_Get_Parent(out int parent, int node, int flags);
    [LibraryImport("cfgmgr32.dll")] private static partial int CM_Get_Device_IDW(int node, char* to, int size, int flags);
    [LibraryImport("bthprops.cpl")] private static partial IntPtr BluetoothFindFirstRadio(int* size, out SafeFileHandle radio);
    [LibraryImport("bthprops.cpl")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool BluetoothFindRadioClose(IntPtr find);
    [LibraryImport("bthprops.cpl")] private static partial int BluetoothGetDeviceInfo(SafeFileHandle radio, byte* info);
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeviceIoControl(SafeFileHandle h, int code, void* give, int size, void* take, int room, out int got, IntPtr o);
}

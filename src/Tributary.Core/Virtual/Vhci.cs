using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
namespace Tributary.Virtual;

/// <summary>
/// Talks to the usbip-win2 driver directly: which devices are plugged in, and unplugging one. Starting its command line tool
/// for this is slower, and Windows refuses to start new programs while it shuts down, which is when unplugging matters most.
/// </summary>
public static unsafe partial class Vhci
{
    static readonly Guid Interface = new("B4030C06-DC5F-4FCC-87EB-E5515A0935C0");
    const uint Unplug = 0x22E004, List = 0x22E008; const int DeviceBytes = 1132, MaxDevices = 255;
    [LibraryImport("cfgmgr32.dll")] private static partial int CM_Get_Device_Interface_List_SizeW(out int len, in Guid cls, IntPtr id, uint flags);
    [LibraryImport("cfgmgr32.dll")] private static partial int CM_Get_Device_Interface_ListW(in Guid cls, IntPtr id, char* list, int len, uint flags);
    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)] private static partial SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr sec, uint create, uint flags, IntPtr template);
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeviceIoControl(SafeFileHandle h, uint code, byte[] input, int inBytes, byte[]? output, int outBytes, out int got, IntPtr overlapped);

    /// <summary>The devices of one kind that are connected now, as paths to open.</summary>
    internal static string[] Interfaces(in Guid kind)
    {
        if (CM_Get_Device_Interface_List_SizeW(out int n, kind, 0, 0) != 0 || n < 2) return []; var b = new char[n]; fixed (char* p = b) if (CM_Get_Device_Interface_ListW(kind, 0, p, n, 0) != 0) return [];
        return new string(b).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }
    static SafeFileHandle? Open()
    {
        if (Interfaces(Interface) is not [var path, ..]) return null; var h = CreateFileW(path, 0xC0000000, 3, 0, 3, 0x80, 0); if (!h.IsInvalid) return h; h.Dispose(); return null;
    }
    /// <summary>Everything the driver has plugged in: its port number, and where the device came from. Null when the driver doesn't answer.</summary>
    public static List<(int Port, string BusId, string Service)>? Plugged()
    {
        using var h = Open(); if (h == null) return null; var b = new byte[4 + DeviceBytes * MaxDevices]; BinaryPrimitives.WriteInt32LittleEndian(b, 4 + DeviceBytes);
        return DeviceIoControl(h, List, b, 4, b, b.Length, out int got, 0) && got >= 4 ? Parse(b.AsSpan(0, got)) : null;
    }
    public static List<(int Port, string BusId, string Service)> Parse(ReadOnlySpan<byte> b)
    {
        static string Text(ReadOnlySpan<byte> s) { int n = s.IndexOf((byte)0); return Encoding.ASCII.GetString(n < 0 ? s : s[..n]); }
        var r = new List<(int, string, string)>(); for (int o = 4; o + DeviceBytes <= b.Length; o += DeviceBytes) r.Add((BinaryPrimitives.ReadInt32LittleEndian(b[o..]), Text(b.Slice(o + 8, 32)), Text(b.Slice(o + 40, 32)))); return r;
    }
    /// <summary>Unplugs one device. To the driver, zero and below mean "all devices", so those never leave this method.</summary>
    public static bool Detach(int port)
    {
        if (port < 1) return false; using var h = Open(); if (h == null) return false; var b = new byte[8]; BinaryPrimitives.WriteInt32LittleEndian(b, 8); BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), port);
        return DeviceIoControl(h, Unplug, b, 8, null, 0, out _, 0);
    }
}

using System.Buffers.Binary;
using System.Text;
namespace Tributary.Virtual;

/// <summary>What every virtual USB device has in common: who it says it is, and the requests Windows asks each device.</summary>
public abstract class UsbDevice(int number, ushort vendor, ushort product)
{
    /// <summary>Apps and Windows remember a device by its number, so it never changes.</summary>
    public readonly int Number = number; public readonly string BusId = $"1-{number}"; public readonly ushort Vendor = vendor, Product = product;
    public abstract int Interfaces { get; } /* 480 Mbit/s instead of 12. */ public virtual bool HighSpeed => false;
    /// <summary>Device descriptor, configuration descriptor, and the texts they point to by number. The first text is never used.</summary>
    protected abstract byte[] Device { get; } protected abstract byte[] Config { get; } protected abstract string[] Texts { get; }
    /// <summary>The setting each interface is switched to.</summary>
    protected readonly byte[] Alt = new byte[8]; byte _configured;

    /// <summary>Answers a control request. Null means the request is not supported and the endpoint stalls.</summary>
    public byte[]? Control(ReadOnlySpan<byte> setup, ReadOnlySpan<byte> body)
    {
        byte type = setup[0], req = setup[1]; int value = BinaryPrimitives.ReadUInt16LittleEndian(setup[2..]), index = BinaryPrimitives.ReadUInt16LittleEndian(setup[4..]), len = BinaryPrimitives.ReadUInt16LittleEndian(setup[6..]);
        byte[]? r = (type, req) switch
        {
            (0x80, 6) => (value >> 8) switch { 1 => Device, 2 when (value & 255) == 0 => Config, 3 => Text(value & 255), _ => null },
            (0x80, 8) => [_configured], (0x80 or 0x81 or 0x82, 0) => [0, 0], (0x81, 10) when index < Interfaces => [Alt[index]],
            (0x00, 9) => Configure((byte)value), (0x01, 11) when index < Interfaces && value < 2 => Switch(index, (byte)value),
            (0x00 or 0x01 or 0x02, 1 or 3) => [], _ => Own(type, req, value, index, body)
        };
        return r != null && r.Length > len ? r[..len] : r;
    }
    /// <summary>Requests that only this kind of device knows.</summary>
    protected virtual byte[]? Own(byte type, byte req, int value, int index, ReadOnlySpan<byte> body) => null;
    /// <summary>Windows has finished asking what this device is and switched it on.</summary>
    public bool Configured => _configured != 0; public long ConfiguredAt { get; private set; }
    byte[] Configure(byte v) { _configured = v; ConfiguredAt = Environment.TickCount64; Array.Clear(Alt); return []; }
    byte[] Switch(int face, byte v) { Alt[face] = v; return []; }
    byte[]? Text(int i)
    {
        if (i == 0) return [4, 3, 9, 4]; if (i >= Texts.Length) return null;
        var t = Encoding.Unicode.GetBytes(Texts[i]); return [(byte)(t.Length + 2), 3, .. t];
    }
    public void Unplugged() { _configured = 0; Array.Clear(Alt); }
}

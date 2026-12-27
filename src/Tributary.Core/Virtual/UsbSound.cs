using System.Buffers.Binary;
using System.Text;
namespace Tributary.Virtual;

/// <summary>
/// One virtual USB sound card: speakers and a microphone, or a microphone alone. USB Audio Class 1, full speed, 48 kHz,
/// 24-bit, stereo, so Windows' own usbaudio.sys drives it and no driver of ours has to run in the kernel.
/// </summary>
public sealed class UsbSound
{
    public const int SamplesPerMs = 48, FrameBytes = 6, PacketBytes = SamplesPerMs * FrameBytes, OutEndpoint = 1, InEndpoint = 2;
    public readonly string Key, Name, BusId; public readonly int Number; public readonly bool Speakers;
    readonly byte[] _device, _config; readonly string[] _strings; readonly byte[] _alt = new byte[3]; byte _configured;

    public UsbSound(string key, string name, int number, bool speakers)
    {
        Key = key; Name = name; Number = number; Speakers = speakers; BusId = $"1-{number}"; _strings = ["", "Tributary", name, $"TRIB{number:D4}"];
        // 1209 is the pid.codes vendor id; 0001-0010 are its product ids for private use.
        _device = [18, 1, 0, 2, 0, 0, 0, 64, 0x09, 0x12, (byte)number, 0, 0, 1, 1, 2, 3, 1]; _config = Build(speakers);
    }
    public ushort Vendor => 0x1209; public ushort Product => (ushort)Number; public int Interfaces => Speakers ? 3 : 2;

    static byte[] Build(bool speakers)
    {
        var b = new List<byte>(); void Add(params byte[] x) { b.Add((byte)(x.Length + 1)); b.AddRange(x); }
        byte streams = (byte)(speakers ? 2 : 1); int ac = 8 + streams + streams * (12 + 9);
        Add(2, 0, 0, (byte)(streams + 1), 1, 0, 0x80, 50);
        Add(4, 0, 0, 0, 1, 1, 0, 0);
        byte[] head = [0x24, 1, 0, 1, (byte)ac, (byte)(ac >> 8), streams]; Add([.. head, .. Enumerable.Range(1, streams).Select(i => (byte)i)]);
        if (speakers)
        {
            Add(0x24, 2, 1, 0x01, 0x01, 0, 2, 3, 0, 0, 0);   // from the PC
            Add(0x24, 3, 2, 0x01, 0x03, 0, 1, 0);            // to "speakers"
        }
        Add(0x24, 2, 3, 0x01, 0x02, 0, 2, 3, 0, 0, 0);       // from a "microphone"
        Add(0x24, 3, 4, 0x01, 0x01, 0, 3, 0);                // to the PC
        if (speakers) Stream(1, 1, OutEndpoint, 0x09);
        Stream(streams, 4, 0x80 | InEndpoint, 0x05);
        void Stream(byte face, byte terminal, int endpoint, byte type)
        {
            Add(4, face, 0, 0, 1, 2, 0, 0); Add(4, face, 1, 1, 1, 2, 0, 0);
            Add(0x24, 1, terminal, 1, 1, 0);
            Add(0x24, 2, 1, 2, 3, 24, 1, 0x80, 0xBB, 0);     // PCM, 2 channels, 3 bytes, 24 bits, 48000 Hz
            Add(5, (byte)endpoint, type, unchecked((byte)PacketBytes), PacketBytes >> 8, 1, 0, 0);
            Add(0x25, 1, 0, 0, 0, 0);
        }
        b[2] = (byte)b.Count; b[3] = (byte)(b.Count >> 8); return [.. b];
    }

    /// <summary>Answers a control request. Null means the request is not supported and the endpoint stalls.</summary>
    public byte[]? Control(ReadOnlySpan<byte> setup)
    {
        byte type = setup[0], req = setup[1]; int value = BinaryPrimitives.ReadUInt16LittleEndian(setup[2..]), index = BinaryPrimitives.ReadUInt16LittleEndian(setup[4..]), len = BinaryPrimitives.ReadUInt16LittleEndian(setup[6..]);
        byte[]? r = (type, req) switch
        {
            (0x80, 6) => (value >> 8) switch { 1 => _device, 2 when (value & 255) == 0 => _config, 3 => Text(value & 255), _ => null },
            (0x80, 8) => [_configured], (0x80 or 0x81 or 0x82, 0) => [0, 0], (0x81, 10) when index < Interfaces => [_alt[index]],
            (0x00, 9) => Configure((byte)value), (0x01, 11) when index < Interfaces && value < 2 => Alt(index, (byte)value),
            (0x00 or 0x01 or 0x02, 1 or 3) => [], _ => null
        };
        return r != null && r.Length > len ? r[..len] : r;
    }
    /// <summary>Windows has finished asking what this device is and switched it on.</summary>
    public bool Configured => _configured != 0; public long ConfiguredAt { get; private set; }
    byte[] Configure(byte v) { _configured = v; ConfiguredAt = Environment.TickCount64; Array.Clear(_alt); return []; }
    byte[] Alt(int face, byte v) { _alt[face] = v; return []; }
    byte[]? Text(int i)
    {
        if (i == 0) return [4, 3, 9, 4]; if (i >= _strings.Length) return null;
        var t = Encoding.Unicode.GetBytes(_strings[i]); return [(byte)(t.Length + 2), 3, .. t];
    }
    public void Unplugged() { _configured = 0; Array.Clear(_alt); }
    /// <summary>True while an app records from the microphone.</summary>
    public bool Recording => _alt[Speakers ? 2 : 1] != 0;
    public bool Playing => Speakers && _alt[1] != 0;

    public static void Encode(ReadOnlySpan<float> l, ReadOnlySpan<float> r, Span<byte> d)
    {
        for (int i = 0, o = 0; i < l.Length; i++, o += 6) { Put(d[o..], l[i]); Put(d[(o + 3)..], r[i]); }
        static void Put(Span<byte> d, float v) { int x = (int)MathF.Round(Math.Clamp(v, -1f, 1f) * 8388607f); d[0] = (byte)x; d[1] = (byte)(x >> 8); d[2] = (byte)(x >> 16); }
    }
}

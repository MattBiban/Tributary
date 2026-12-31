namespace Tributary.Virtual;

/// <summary>
/// One virtual USB sound card: speakers and a microphone, or a microphone alone. USB Audio Class 1, full speed, 48 kHz,
/// 24-bit, stereo, so Windows' own usbaudio.sys drives it and no driver of ours has to run in the kernel.
/// </summary>
public sealed class UsbSound : UsbDevice
{
    public const int SamplesPerMs = 48, FrameBytes = 6, PacketBytes = SamplesPerMs * FrameBytes, OutEndpoint = 1, InEndpoint = 2;
    public readonly string Key, Name; public readonly bool Speakers;
    protected override byte[] Device { get; } protected override byte[] Config { get; } protected override string[] Texts { get; }

    // 1209 is the pid.codes vendor id; 0001-0010 are its product ids for private use.
    public UsbSound(string key, string name, int number, bool speakers) : base(number, 0x1209, (ushort)number)
    {
        Key = key; Name = name; Speakers = speakers; Texts = ["", "Tributary", name, $"TRIB{number:D4}"];
        Device = [18, 1, 0, 2, 0, 0, 0, 64, 0x09, 0x12, (byte)number, 0, 0, 1, 1, 2, 3, 1]; Config = Build(speakers);
    }
    public override int Interfaces => Speakers ? 3 : 2;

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

    /// <summary>True while an app records from the microphone.</summary>
    public bool Recording => Alt[Speakers ? 2 : 1] != 0;
    public bool Playing => Speakers && Alt[1] != 0;

    public static void Encode(ReadOnlySpan<float> l, ReadOnlySpan<float> r, Span<byte> d)
    {
        for (int i = 0, o = 0; i < l.Length; i++, o += 6) { Put(d[o..], l[i]); Put(d[(o + 3)..], r[i]); }
        static void Put(Span<byte> d, float v) { int x = (int)MathF.Round(Math.Clamp(v, -1f, 1f) * 8388607f); d[0] = (byte)x; d[1] = (byte)(x >> 8); d[2] = (byte)(x >> 16); }
    }
}

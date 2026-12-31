using System.Buffers.Binary;
namespace Tributary.Pad;

/// <summary>
/// What a DualSense says over Bluetooth, and the same thing as it would say it over a cable. Pure functions.
/// Sony doesn't publish this. The layout is known from DS5Dongle and vDS, and was checked against a real controller.
/// </summary>
public static class PadFormat
{
    /// <summary>Bytes of a Bluetooth report in either direction, of the state a controller sends, of the state it takes, of a microphone frame, and of the report that switches the microphone.</summary>
    public const int Report = 78, StateIn = 63, StateOut = 47, Frame = 71, Switch = 142;
    const int Signed = Report - 4; const byte FromPad = 0xA1, ToThePad = 0xA2;
    public enum Kind { None, Buttons, Microphone }

    /// <summary>
    /// Both kinds have the same number and a valid checksum, and only the flags tell them apart. Taking one for the other presses
    /// random buttons in a game, so buttons need their own flag and the microphone's must be off. None is a broken or foreign report.
    /// </summary>
    public static Kind Look(ReadOnlySpan<byte> report)
    {
        if (report.Length < Report || report[0] != 0x31 || BinaryPrimitives.ReadUInt32LittleEndian(report[Signed..]) != Crc(FromPad, report[..Signed])) return Kind.None;
        return (report[1] & 2) != 0 ? Kind.Microphone : (report[1] & 1) != 0 ? Kind.Buttons : Kind.None;
    }
    /// <summary>The state in a report, as it follows the number 1 over USB. Empty for everything that isn't buttons.</summary>
    public static ReadOnlySpan<byte> Buttons(ReadOnlySpan<byte> report) => Look(report) == Kind.Buttons ? report.Slice(2, StateIn) : [];
    /// <summary>The Opus frame in a report, 10 ms of sound. Empty for everything that isn't the microphone.</summary>
    public static ReadOnlySpan<byte> Microphone(ReadOnlySpan<byte> report) => Look(report) == Kind.Microphone ? report.Slice(3, Frame) : [];
    /// <summary>The controller counts its microphone frames, so a lost one shows.</summary>
    public static byte FrameNumber(ReadOnlySpan<byte> report) => report[2];

    /// <summary>Lets go of everything: sticks centred, nothing pressed, touched or turning. Battery and clocks stay.</summary>
    public static void Rest(Span<byte> state) { state[..4].Fill(128); state[4..6].Clear(); state[7] = 8; state[8..10].Clear(); state[15..21].Clear(); state[32] |= 128; state[36] |= 128; }

    /// <summary>
    /// Takes the state out of a game's USB report, without what belongs to the microphone, the volumes and muting. A flag says which fields
    /// a report changes, so both go. Returns false for reports that aren't meant for this.
    /// </summary>
    public static bool State(ReadOnlySpan<byte> usb, Span<byte> state)
    {
        if (usb.Length < 2 || usb[0] != 2) return false; usb = usb[1..Math.Min(usb.Length, 1 + StateOut)]; state[..StateOut].Clear(); usb.CopyTo(state);
        state[0] &= 0x0F; state[1] &= 0x7C; state[4..10].Clear(); state[37] = 0; return true;
    }

    /* Flag byte, flag, and the fields it stands for. */
    static readonly (byte At, byte Flag, byte From, byte Count)[] Parts = [(0, 4, 10, 11), (0, 8, 21, 11), (1, 4, 44, 3), (1, 8, 0, 0), (1, 16, 43, 1), (1, 32, 39, 1), (1, 64, 36, 1), (38, 1, 42, 1), (38, 2, 41, 1)];
    /// <summary>
    /// Puts a newer state over one that still waits to be sent. Triggers and lights of the waiting one stay unless the newer one changes them.
    /// Rumble always goes by the newer one, because leaving it out is how a game ends it.
    /// </summary>
    public static void Merge(Span<byte> waiting, ReadOnlySpan<byte> newer)
    {
        Span<byte> s = stackalloc byte[StateOut]; newer[..StateOut].CopyTo(s);
        foreach (var p in Parts) if ((waiting[p.At] & p.Flag) != 0 && (newer[p.At] & p.Flag) == 0) { s[p.At] |= p.Flag; waiting.Slice(p.From, p.Count).CopyTo(s[p.From..]); }
        s.CopyTo(waiting);
    }
    /// <summary>Packs a state for Bluetooth. The number counts reports and keeps four bits.</summary>
    public static void ToPad(ReadOnlySpan<byte> state, int number, Span<byte> bluetooth)
    {
        var r = bluetooth[..Report]; r.Clear(); r[0] = 0x31; r[1] = (byte)(number << 4); r[2] = 0x10; state[..StateOut].CopyTo(r[3..]); BinaryPrimitives.WriteUInt32LittleEndian(r[Signed..], Crc(ToThePad, r[..Signed]));
    }

    /// <summary>Asks the controller to send its microphone, or to stop. It answers with frames right away.</summary>
    public static void MicSwitch(bool on, int number, Span<byte> bluetooth)
    {
        var r = bluetooth[..Switch]; r.Clear(); r[0] = 0x32; r[1] = (byte)(number << 4); r[2] = 0x91; r[3] = 1; r[4] = (byte)(on ? 3 : 2); BinaryPrimitives.WriteUInt32LittleEndian(r[(Switch - 4)..], Crc(ToThePad, r[..(Switch - 4)]));
    }

    static readonly uint[] Table = [.. Enumerable.Range(0, 256).Select(i => { uint c = (uint)i; for (int k = 0; k < 8; k++) c = (c >> 1) ^ (0xEDB88320 & (0 - (c & 1))); return c; })];
    /// <summary>The usual CRC-32 over a report, with the byte in front that Bluetooth puts there: which way it goes.</summary>
    static uint Crc(byte way, ReadOnlySpan<byte> b) { uint c = Table[(byte)(0xFF ^ way)] ^ 0x00FFFFFF; foreach (var x in b) c = Table[(byte)(c ^ x)] ^ (c >> 8); return ~c; }
}

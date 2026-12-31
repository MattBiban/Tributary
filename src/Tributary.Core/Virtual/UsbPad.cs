using Tributary.Pad;
namespace Tributary.Virtual;

public delegate void PadReport(ReadOnlySpan<byte> report);

/// <summary>
/// The virtual controller: a DualSense on a cable, as Windows and games see it, with everything but its sound card. Descriptors as
/// documented by vDS (MIT). It shows the newest state it was given, and answers feature reports from a copy. What a program writes to
/// those is refused, so nothing can test or reprogram the real controller through here.
/// </summary>
public sealed class UsbPad(int number) : UsbDevice(number, 0x054C, 0x0CE6)
{
    public const int InEndpoint = 4, OutEndpoint = 3, ReportBytes = 1 + PadFormat.StateIn;
    /* Sticks, triggers, hat and 15 buttons, then 52 bytes only Sony names. After that the game's report, and the feature reports. */
    static readonly byte[] Reports = Convert.FromHexString("05010905A1018501093009310932093509330934150026FF007508950681020600FF09209501810205010939150025073500463B016514750495018142650005091901290F150025017501950F81020600FF0921950D81020600FF0922150026FF0075089534810285020923952F9102850509339528B10285080934952FB102850909249513B102850A0925951AB102850B09419529B102850C09429529B10285200926953FB102852109279504B10285220940953FB10285800928953FB10285810929953FB1028582092A9509B1028583092B953FB1028584092C953FB1028585092D9502B10285A0092E9501B10285E0092F953FB10285F00930953FB10285F10931953FB10285F20932950FB10285F40935953FB10285F509369503B102C0");
    static readonly byte[] Hid = [9, 0x21, 0x11, 1, 0, 1, 0x22, (byte)Reports.Length, (byte)(Reports.Length >> 8)];
    protected override byte[] Device { get; } = [18, 1, 0, 2, 0, 0, 0, 64, 0x4C, 0x05, 0xE6, 0x0C, 0, 1, 1, 2, 0, 1];
    protected override byte[] Config { get; } = [9, 2, 41, 0, 1, 1, 0, 0xC0, 250, 9, 4, 0, 0, 2, 3, 0, 0, 0, .. Hid, 7, 5, 0x80 | InEndpoint, 3, ReportBytes, 0, 6, 7, 5, OutEndpoint, 3, ReportBytes, 0, 6];
    protected override string[] Texts { get; } = ["", "Sony Interactive Entertainment", "DualSense Wireless Controller"];
    public override int Interfaces => 1; public override bool HighSpeed => true;

    readonly object _lock = new(); readonly byte[] _report = Resting(); byte _count; long _version;
    static byte[] Resting() { var r = new byte[ReportBytes]; r[0] = 1; PadFormat.Rest(r.AsSpan(1)); return r; }
    /// <summary>What the real controller says about itself, by report number, each with that number in front.</summary>
    public volatile IReadOnlyDictionary<byte, byte[]> Features = new Dictionary<byte, byte[]>();
    /// <summary>A game wants rumble, triggers or lights. Runs on the thread that serves the device, so it must not wait.</summary>
    public event PadReport? Written;
    /// <summary>There is a newer state.</summary>
    internal event Action? News;

    /// <summary>The state of the real controller, 63 bytes. Reports are counted here, because over Bluetooth that number stands still.</summary>
    public void Feed(ReadOnlySpan<byte> state) { lock (_lock) { state[..PadFormat.StateIn].CopyTo(_report.AsSpan(1)); Count(); } News?.Invoke(); }
    /// <summary>The real controller is away: nothing stays pressed.</summary>
    public void Release() { lock (_lock) { PadFormat.Rest(_report.AsSpan(1)); Count(); } News?.Invoke(); }
    void Count() { _report[7] = ++_count; _version++; }
    /// <summary>Copies the state of now, and says which one it is.</summary>
    internal long Now(Span<byte> to) { lock (_lock) { _report.CopyTo(to); return _version; } }
    internal long Version { get { lock (_lock) return _version; } }
    public byte[] Now() { var r = new byte[ReportBytes]; Now(r); return r; }
    internal void Write(ReadOnlySpan<byte> usb) => Written?.Invoke(usb);

    protected override byte[]? Own(byte type, byte req, int value, int index, ReadOnlySpan<byte> body)
    {
        int kind = value >> 8; byte id = (byte)value; const int input = 1, output = 2, feature = 3;
        switch (type, req)
        {
            case (0x81, 6): return kind == 0x21 ? Hid : kind == 0x22 ? Reports : null;
            case (0x21, 10): return []; case (0xA1, 2): return [0]; // How often to repeat an unchanged report: never.
            case (0xA1, 1): return kind == input && id == 1 ? Now() : kind == feature && Features.TryGetValue(id, out var f) ? f : null;
            case (0x21, 9) when kind == output && id == 2: Write(body); return [];
            default: return null;
        }
    }
}

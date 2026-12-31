using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using Tributary.Virtual;
namespace Tributary.Tests;

/// <summary>Speaks the client side of USB/IP, the way the Windows driver does.</summary>
sealed class UsbIpClient : IDisposable
{
    readonly TcpClient _c = new(); readonly NetworkStream _s; uint _seq; public readonly int Status; /* What the server says about the device. */ public readonly byte[] About = new byte[312];
    public UsbIpClient(VirtualHub hub, string bus)
    {
        _c.Connect("127.0.0.1", hub.TcpPort); _c.NoDelay = true; _s = _c.GetStream(); _s.ReadTimeout = 5000; var q = new byte[40]; q[0] = 1; q[1] = 0x11; q[2] = 0x80; q[3] = 3; Encoding.ASCII.GetBytes(bus, q.AsSpan(8)); _s.Write(q);
        var h = new byte[8]; _s.ReadExactly(h); Status = h[7]; if (Status == 0) _s.ReadExactly(About);
    }
    static void Put(byte[] b, int o, int v) => BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(o), v); static int Get(byte[] b, int o) => BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(o));
    public uint Submit(bool isIn, int ep, int len, int packets, byte[]? body = null, byte[]? setup = null, int each = 288)
    {
        var b = new byte[48 + (body?.Length ?? 0) + Math.Max(0, packets) * 16]; Put(b, 0, 1); Put(b, 4, (int)++_seq); Put(b, 12, isIn ? 1 : 0); Put(b, 16, ep); Put(b, 24, len); Put(b, 32, packets); setup?.CopyTo(b, 40); body?.CopyTo(b, 48);
        for (int i = 0; i < packets; i++) { int o = 48 + (body?.Length ?? 0) + i * 16; Put(b, o, i * each); Put(b, o + 4, each); } _s.Write(b); return _seq;
    }
    public void Unlink(uint victim) { var b = new byte[48]; Put(b, 0, 2); Put(b, 4, (int)++_seq); Put(b, 20, (int)victim); _s.Write(b); }
    public (int cmd, uint seq, int status, byte[] data) Reply(Func<uint, bool> isIn)
    {
        var h = new byte[48]; _s.ReadExactly(h); int cmd = Get(h, 0), n = Get(h, 24), p = Get(h, 32); uint seq = (uint)Get(h, 4); if (cmd != 3) return (cmd, seq, Get(h, 20), []);
        var d = new byte[isIn(seq) ? n : 0]; _s.ReadExactly(d); if (p > 0) _s.ReadExactly(new byte[p * 16]); return (cmd, seq, Get(h, 20), d);
    }
    public (int status, byte[] data) Control(byte type, byte req, int value, int index, int len, byte[]? body = null) { bool isIn = (type & 128) != 0; Submit(isIn, 0, len, -1, body, [type, req, (byte)value, (byte)(value >> 8), (byte)index, (byte)(index >> 8), (byte)len, (byte)(len >> 8)]); var r = Reply(_ => isIn); return (r.status, r.data); }
    /// <summary>Nothing arrives for this long.</summary>
    public bool Silent(int ms) { Thread.Sleep(ms); return !_s.DataAvailable; }
    public void Dispose() => _c.Dispose();
}

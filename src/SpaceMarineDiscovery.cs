using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;

// Normal discovery reads only the outgoing diagnostic requests. Autoselect
// can also observe replies on the same sockets, without saving a capture.
internal sealed class SpaceMarineDiscovery : IDisposable
{
    private readonly IntPtr module;
    private IntPtr handle = new IntPtr(-1);
    private readonly Open open;
    private readonly Recv recv;
    private readonly Shutdown shutdown;
    private readonly Close close;
    private Thread worker;
    private Timer timer;
    private ManualResetEvent timerStopped;
    private volatile bool stopping;
    private bool disposed;
    private readonly SpaceMarineEchoCache cache;
    private readonly SpaceMarineUdpOwnership ownership;
    private readonly SpaceMarineEchoObservation observation;
    [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Ansi)] private delegate IntPtr Open(string filter, int layer, short priority, ulong flags);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.Bool)] private delegate bool Recv(IntPtr h, [Out] byte[] packet, uint capacity, out uint length, [Out] byte[] address);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.Bool)] private delegate bool Shutdown(IntPtr h, int how);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.Bool)] private delegate bool Close(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr LoadLibraryEx(string file, IntPtr reserved, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] private static extern IntPtr GetProcAddress(IntPtr module, string name);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool FreeLibrary(IntPtr module);
    private T Function<T>(string name) { return (T)(object)Marshal.GetDelegateForFunctionPointer(GetProcAddress(module, name), typeof(T)); }
    private SpaceMarineDiscovery(string library, SpaceMarineEchoCache cache, SpaceMarineUdpOwnership ownership,
        SpaceMarineEchoObservation observation)
    {
        this.cache = cache;
        this.ownership = ownership;
        this.observation = observation;
        module = LoadLibraryEx(library, IntPtr.Zero, 0x1100);
        if (module == IntPtr.Zero) throw new InvalidOperationException("Не удалось открыть библиотеку локальной UDP-диагностики.");
        try
        {
            open = Function<Open>("WinDivertOpen"); recv = Function<Recv>("WinDivertRecv");
            shutdown = Function<Shutdown>("WinDivertShutdown"); close = Function<Close>("WinDivertClose");
            // SNIFF | RECV_ONLY | NO_INSTALL. The main filter owns the driver.
            const string request = "(outbound and udp.DstPort == 50000)";
            const string response = "(inbound and udp.SrcPort == 50000)";
            var direction = observation == null ? request : "(" + request + " or " + response + ")";
            handle = open("!impostor and !loopback and ip and udp and udp.PayloadLength == 36 and " + direction, 0, 29000, 0x15);
            if (handle == new IntPtr(-1)) throw new InvalidOperationException("Недоступен локальный сбор адресов UDP-диагностики.");
            timer = new Timer(_ => cache.Flush(), null, 3000, 3000);
            worker = new Thread(Observe) { IsBackground = true, Name = "Space Marine UDP discovery" }; worker.Start();
        }
        catch { if (timer != null) timer.Dispose(); if (handle != new IntPtr(-1) && close != null) close(handle); FreeLibrary(module); throw; }
    }
    internal static SpaceMarineDiscovery TryStart(string library, SpaceMarineEchoCache cache,
        SpaceMarineUdpOwnership ownership = null, SpaceMarineEchoObservation observation = null)
    {
        try { return new SpaceMarineDiscovery(library, cache, ownership ?? new SpaceMarineUdpOwnership(), observation); }
        catch (InvalidOperationException) { return null; }
        catch (ArgumentException) { return null; }
    }
    internal bool Observing { get { return worker != null && worker.IsAlive && !stopping; } }
    private void Observe()
    {
        var packet = new byte[65535]; var address = new byte[80];
        try
        {
            while (!stopping)
            {
                uint length; if (!recv(handle, packet, (uint)packet.Length, out length, address)) break;
                // WinDivert 2.2 WINDIVERT_ADDRESS: Outbound is flag bit 17 after Timestamp.
                var outgoing = (address[10] & 2) != 0;
                var owner = ownership.GameOwner(packet, (int)length, outgoing);
                if (owner == 0) continue;
                if (observation != null) observation.Observe(packet, (int)length, outgoing, owner);
                if (outgoing)
                {
                    IPAddress remote;
                    if (TryRequest(packet, (int)length, out remote)) cache.Remember(remote);
                }
            }
        }
        catch (Exception) { } // Optional discovery must never terminate the launcher.
        finally { cache.Flush(); }
    }
    internal static void ProcessPacket(byte[] packet, int length, Func<int> owner, SpaceMarineEchoCache cache)
    {
        IPAddress remote;
        if (TryRequest(packet, length, out remote) && owner() != 0) cache.Remember(remote);
    }
    internal static bool TryRequest(byte[] packet, int length, out IPAddress remote)
    {
        remote = null;
        int header;
        byte[] payload;
        if (!TryDatagram(packet, length, true, out header, out payload)) return false;
        remote = new IPAddress(new[] { packet[16], packet[17], packet[18], packet[19] });
        return SpaceMarineEchoCache.Valid(remote);
    }

    internal static bool TryDatagram(byte[] packet, int length, bool outgoing, out int header, out byte[] payload)
    {
        header = 0;
        payload = null;
        if (packet == null || length < 64 || length > packet.Length || packet[0] >> 4 != 4 || packet[9] != 17 ||
            (packet[6] & 31) != 0 || packet[7] != 0) return false;
        header = (packet[0] & 15) * 4;
        var remotePort = header + (outgoing ? 2 : 0);
        if (header < 20 || header + 44 != length || (packet[remotePort] << 8 | packet[remotePort + 1]) != 50000 ||
            (packet[header + 4] << 8 | packet[header + 5]) != 44) return false;
        payload = new byte[36];
        Array.Copy(packet, header + 8, payload, 0, payload.Length);
        return SpaceMarineEchoPacket.IsRequest(payload);
    }
    public void Dispose()
    {
        if (disposed) return;
        stopping = true;
        if (timer != null)
        {
            timerStopped = new ManualResetEvent(false);
            if (!timer.Dispose(timerStopped)) timerStopped.Set();
            timer = null;
        }
        if (handle != new IntPtr(-1))
        {
            shutdown(handle, 1);
            if (worker != null) worker.Join(500);
            if (!close(handle)) throw new InvalidOperationException("Не удалось закрыть дескриптор UDP-наблюдения.");
            handle = new IntPtr(-1);
        }
        if (worker != null && !worker.Join(2000) || timerStopped != null && !timerStopped.WaitOne(2000))
            throw new InvalidOperationException("Не удалось остановить UDP-наблюдение. Повторите остановку.");
        if (timerStopped != null) { timerStopped.Dispose(); timerStopped = null; }
        FreeLibrary(module);
        disposed = true;
    }
}

internal sealed class SpaceMarineEchoObservation
{
    private readonly Dictionary<string, long> requests = new Dictionary<string, long>(StringComparer.Ordinal);
    private Func<uint, bool>[] scope = new Func<uint, bool>[0];
    private volatile bool replySeen;
    private volatile bool requestSeen;
    private volatile bool unscopedRequest;
    public int ReplyPid { get; private set; }
    public bool ReplySeen { get { return replySeen; } }
    public bool RequestSeen { get { return requestSeen; } }
    public bool RequestOutsideScope { get { return unscopedRequest; } }

    public void ConfigureScope(IEnumerable<string> ranges)
    {
        scope = ranges.Select(ParseRange).Where(match => match != null).ToArray();
    }

    public void Observe(byte[] packet, int length, bool outgoing, int pid)
    {
        if (replySeen || pid == 0) return;
        int header;
        byte[] payload;
        if (!SpaceMarineDiscovery.TryDatagram(packet, length, outgoing, out header, out payload)) return;
        var now = Stopwatch.GetTimestamp();
        var key = Key(packet, header, payload, outgoing, pid);
        if (!outgoing)
        {
            long sent;
            if (requests.TryGetValue(key, out sent) && now - sent <= Stopwatch.Frequency * 8)
            {
                ReplyPid = pid;
                replySeen = true;
                requests.Clear();
            }
            return;
        }
        var remote = new IPAddress(new[] { packet[16], packet[17], packet[18], packet[19] });
        if (!SpaceMarineEchoCache.Valid(remote)) return;
        var remoteNumber = AddressNumber(packet, 16);
        if (!scope.Any(match => match(remoteNumber)))
        {
            unscopedRequest = true;
            return;
        }
        requestSeen = true;
        if (requests.Count >= 128) requests.Clear();
        requests[key] = now;
    }

    private static Func<uint, bool> ParseRange(string range)
    {
        var parts = range.Split('/');
        IPAddress ip;
        int bits = 32;
        if (parts.Length > 2 || !IPAddress.TryParse(parts[0], out ip) ||
            ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork ||
            (parts.Length == 2 && (!int.TryParse(parts[1], out bits) || bits < 0 || bits > 32))) return null;
        var mask = bits == 0 ? 0U : uint.MaxValue << (32 - bits);
        var network = AddressNumber(ip.GetAddressBytes(), 0) & mask;
        return address => (address & mask) == network;
    }

    private static uint AddressNumber(byte[] value, int offset)
    {
        return (uint)value[offset] << 24 | (uint)value[offset + 1] << 16 |
            (uint)value[offset + 2] << 8 | value[offset + 3];
    }

    private static string Key(byte[] packet, int header, byte[] payload, bool outgoing, int pid)
    {
        var localAddress = outgoing ? 12 : 16;
        var remoteAddress = outgoing ? 16 : 12;
        var localPort = header + (outgoing ? 0 : 2);
        return pid + ":" + BitConverter.ToString(packet, localAddress, 4) + ":" +
            BitConverter.ToString(packet, remoteAddress, 4) + ":" + BitConverter.ToString(packet, localPort, 2) +
            ":" + BitConverter.ToString(payload);
    }
}

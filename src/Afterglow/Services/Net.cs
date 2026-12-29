using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace Afterglow.Services;

/// <summary>
/// Connections that do not hang on a dead address. A service often has several addresses, and .NET tries them one after the other,
/// waiting many seconds for each. Here the next one is tried after a moment, and the first that answers is used, as browsers do.
/// Who is at the other end is still checked by its certificate, as always.
/// </summary>
static class Net
{
    /// <summary>An address that answers at all does so well within this.</summary>
    internal static readonly TimeSpan Apart = TimeSpan.FromMilliseconds(250);
    /// <summary>The address that answered last time goes first.</summary>
    static readonly ConcurrentDictionary<string, IPAddress> Good = new();

    public static SocketsHttpHandler Handler(bool redirect = true) => new()
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(20),
        PooledConnectionIdleTimeout = TimeSpan.FromMinutes(10),
        AllowAutoRedirect = redirect,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectCallback = async (to, cancel) =>
        {
            string host = to.DnsEndPoint.Host;
            var all = IPAddress.TryParse(host, out var one) ? [one] : await Dns.GetHostAddressesAsync(host, cancel);
            Good.TryGetValue(host, out var last);
            var socket = await Race([.. all.OrderBy(a => a.Equals(last) ? 0 : 1)], to.DnsEndPoint.Port, cancel);
            if (socket.RemoteEndPoint is IPEndPoint there) Good[host] = there.Address;
            return new NetworkStream(socket, true);
        },
    };

    /// <summary>Connects to whichever address answers first.</summary>
    internal static async Task<Socket> Race(IReadOnlyList<IPAddress> addresses, int port, CancellationToken cancel)
    {
        if (addresses.Count == 0) throw new SocketException((int)SocketError.HostNotFound);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        async Task<Socket> Try(IPAddress address)
        {
            var s = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try { await s.ConnectAsync(new IPEndPoint(address, port), stop.Token); return s; }
            catch { s.Dispose(); throw; }
        }
        var busy = new List<Task<Socket>>();
        int next = 0;
        Exception? trouble = null;
        try
        {
            while (true)
            {
                if (next < addresses.Count) busy.Add(Try(addresses[next++]));
                if (busy.Count == 0) throw trouble ?? new SocketException((int)SocketError.HostUnreachable);
                var wait = next < addresses.Count ? Task.Delay(Apart, stop.Token) : Task.Delay(Timeout.Infinite, stop.Token);
                var first = await Task.WhenAny([.. busy, wait]);
                cancel.ThrowIfCancellationRequested();
                if (first is not Task<Socket> done) continue;
                busy.Remove(done);
                if (done.IsCompletedSuccessfully) return done.Result;
                trouble = done.Exception?.InnerException ?? new SocketException((int)SocketError.TimedOut);
            }
        }
        finally
        {
            stop.Cancel();
            // One that answers after all is not needed any more.
            foreach (var t in busy) _ = t.ContinueWith(x => { if (x.IsCompletedSuccessfully) x.Result.Dispose(); else _ = x.Exception; }, TaskScheduler.Default);
        }
    }
}

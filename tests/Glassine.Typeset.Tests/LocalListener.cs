using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Glassine.Typeset.Tests;

/// <summary>Accepts connections on this machine and records the first line of each.</summary>
internal sealed class LocalListener : IDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly ConcurrentQueue<string> hits = new();

    public string Address { get; }

    public LocalListener()
    {
        listener.Start();
        Address = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
        _ = Task.Run(async () =>
        {
            while (true)
            {
                var client = await listener.AcceptTcpClientAsync();
                _ = Task.Run(() => Answer(client));
            }
        });
    }

    private async Task Answer(TcpClient client)
    {
        using (client)
        {
            var line = "connected, sent nothing";
            try
            {
                var stream = client.GetStream();
                var buffer = new byte[2048];
                var read = await stream.ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(1));
                if (read > 0) line = Encoding.ASCII.GetString(buffer, 0, read).Split('\r')[0];
                await stream.WriteAsync("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray());
            }
            catch (Exception e) when (e is IOException or TimeoutException or SocketException) { }
            hits.Enqueue(line);
        }
    }

    public List<string> Take()
    {
        var all = hits.ToList();
        hits.Clear();
        return all;
    }

    public void Dispose() => listener.Stop();
}

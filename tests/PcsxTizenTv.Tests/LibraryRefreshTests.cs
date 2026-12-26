using System.Net;
using System.Net.Sockets;
using System.Text;
using Xunit;

namespace PcsxTizenTv.Tests;
public sealed class LibraryRefreshTests
{
    [Fact]
    public async Task Force_reloads_index_and_keeps_last_good_list_during_outage()
    {
        var dir = Directory.CreateTempSubdirectory();
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var url = "http://" + server.LocalEndpoint;
        void Configure(string mode, string endpoint)
        {
            File.WriteAllText(Path.Combine(dir.FullName, "network-rom.txt"), $"mode={mode}\nurl={endpoint}\n");
            RomNetworkSettings.Load(dir.FullName);
        }
        var json = "{\"games\":[{\"title\":\"Alpha\",\"cue\":\"a.chd\"}]}";
        var task = Task.Run(async () =>
        {
            while (true)
            {
                using var client = await server.AcceptTcpClientAsync();
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream);
                var line = await reader.ReadLineAsync();
                while (!string.IsNullOrEmpty(await reader.ReadLineAsync())) { }
                var body = line!.Contains("index.json") ? json : "{}";
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}"));
            }
        });
        try
        {
            Configure("network", url);
            RomHttpCatalog.Invalidate();
            Assert.Single(GameLibrary.Scan(null));
            json = json.Replace("]}", ",{\"title\":\"Beta\",\"cue\":\"b.chd\"}]}");
            RomHttpCatalog.RequestRefresh();
            Assert.Equal(2, GameLibrary.Scan(null).Count);
            json = "{}";
            RomHttpCatalog.RequestRefresh();
            Assert.Equal(2, GameLibrary.Scan(null).Count);
            Assert.NotEmpty(RomHttpCatalog.LastError);
            server.Stop();
            RomHttpCatalog.RequestRefresh();
            Assert.Equal(2, GameLibrary.Scan(null).Count);
            Assert.NotEmpty(RomHttpCatalog.LastError);
            Configure("network", url + "/other");
            Assert.Empty(GameLibrary.Scan(null));
        }
        finally
        {
            server.Stop();
            try { await task; } catch (SocketException) {} catch (ObjectDisposedException) {}
            Configure("local", "");
            RomHttpCatalog.Invalidate();
            dir.Delete(true);
        }
    }
}

using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
namespace Flowframes.WinUI;
internal static class ApiConnection
{
    static HttpClient? connected;
    public static async Task<HttpClient> Connect() {
        if (connected != null) {
            try { using var healthTimeout=new CancellationTokenSource(1000); using var health=await connected.GetAsync("/v1/health",healthTimeout.Token);health.EnsureSuccessStatusCode();return connected; }
            catch { connected.Dispose();connected=null; }
        }
        var endpoints = new[] {
            Path.Combine(Locations.Root, "WinUIData", "api", "endpoint.json"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AVFI", "api", "endpoint.json")
        };
        for (int attempt = 0; attempt < 80; attempt++) {
          foreach (var endpoint in endpoints) {
            HttpClient? client = null;
            try {
                var data = JsonNode.Parse(await File.ReadAllTextAsync(endpoint))!;
                if (data["credentialsFile"] is JsonNode credentials)
                    data = JsonNode.Parse(await File.ReadAllTextAsync(credentials.ToString()))!;
                var url = new Uri(data["url"]!.ToString());
                if (url.Host != "127.0.0.1") throw new IOException("Invalid local API address");
                client = new HttpClient { BaseAddress = url, Timeout = TimeSpan.FromMinutes(20) };
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", data["token"]!.ToString());
                using var timeout = new CancellationTokenSource(1000);
                using var response = await client.GetAsync("/v1/health",timeout.Token); response.EnsureSuccessStatusCode();
                connected = client; return client;
            } catch { client?.Dispose(); }
          }
                if (attempt == 0) Process.Start(new ProcessStartInfo(Path.Combine(Locations.Root, "app", "service", "AVFI.Service.exe")) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Locations.Root });
                await Task.Delay(250);
        }
        throw new IOException("AVFI API did not start. Check service installation.");
    }
}

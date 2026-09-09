using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;



namespace Flowframes.WinUI;

internal sealed record AvailableUpdate(Version Version, Uri Installer, Uri Checksum);
internal static class Updates
{
    public const string Repository = "aepstore-dev/AVFI";
    public static Version Current => typeof(Updates).Assembly.GetName().Version!;
    static readonly HttpClient Client = CreateClient();
    static HttpClient CreateClient() { var client = new HttpClient { Timeout = TimeSpan.FromMinutes(30) }; client.DefaultRequestHeaders.UserAgent.ParseAdd("AVFI/" + Current); return client; }
    public static AvailableUpdate? Parse(string json, Version current)
    {
        var release = JsonNode.Parse(json)!;
        if (release["draft"]?.GetValue<bool>() == true || release["prerelease"]?.GetValue<bool>() == true) return null;
        if (!Version.TryParse(release["tag_name"]?.ToString().TrimStart('v'), out var version)) throw new IOException("Invalid release version.");
        if (version <= new Version(current.Major, current.Minor, Math.Max(0, current.Build))) return null;
        Uri Asset(string name)
        {
            var asset = release["assets"]!.AsArray().SingleOrDefault(a => a?["name"]?.ToString() == name) ?? throw new IOException("Missing update asset: " + name);
            var uri = new Uri(asset["browser_download_url"]!.ToString());
            if (uri.Scheme != "https" || uri.Host != "github.com" || !uri.AbsolutePath.StartsWith("/" + Repository + "/releases/download/", StringComparison.Ordinal)) throw new IOException("Untrusted update URL.");
            return uri;
        }
        return new(version, Asset("AVFI-Setup.exe"), Asset("AVFI-Setup.exe.sha256"));
    }
    public static async Task<AvailableUpdate?> Check()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var response = await Client.GetAsync("https://api.github.com/repos/" + Repository + "/releases/latest", timeout.Token);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(timeout.Token), Current);
    }
    public static async Task<string> Download(AvailableUpdate update, string root, IProgress<double> progress, HttpClient? transport = null)
    {
        var client = transport ?? Client;
        var checksumText = await client.GetStringAsync(update.Checksum);
        string expected = checksumText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0];
        if (expected.Length != 64 || !expected.All(Uri.IsHexDigit)) throw new IOException("Invalid SHA-256 checksum.");
        string dir = Path.Combine(root, "WinUIData", "updates", update.Version.ToString()); Directory.CreateDirectory(dir);
        string partial = Path.Combine(dir, "AVFI-Setup.exe.partial"), destination = Path.Combine(dir, "AVFI-Setup.exe");
        try
        {
            using var response = await client.GetAsync(update.Installer, HttpCompletionOption.ResponseHeadersRead); response.EnsureSuccessStatusCode();
            long? total = response.Content.Headers.ContentLength;
            if (total > 2L * 1024 * 1024 * 1024) throw new IOException("Update exceeds size limit.");
            using (var source = await response.Content.ReadAsStreamAsync())
            using (var file = File.Create(partial))
            {
                var buffer = new byte[1024 * 1024]; long received = 0; int count;
                while ((count = await source.ReadAsync(buffer)) > 0)
                {
                    received += count; if (received > 2L * 1024 * 1024 * 1024) throw new IOException("Update exceeds size limit.");
                    await file.WriteAsync(buffer.AsMemory(0, count)); if (total > 0) progress.Report(received * 100.0 / total.Value);
                }
                if (total.HasValue && received != total.Value) throw new IOException("Incomplete update download.");
            }
            using (var file = File.OpenRead(partial))
                if (!Convert.ToHexString(await SHA256.HashDataAsync(file)).Equals(expected, StringComparison.OrdinalIgnoreCase)) throw new IOException("Update checksum mismatch.");
            File.Move(partial, destination, true); return destination;
        }
        finally { if (File.Exists(partial)) File.Delete(partial); }
    }
}

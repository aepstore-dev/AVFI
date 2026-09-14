using System.Diagnostics;
using System.Text;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Flowframes.WinUI;

internal static class Locations
{
    public static readonly string Root = FindRoot();
    public static string Data => Path.Combine(Root, "WinUIData");
    public static string Engine => Path.Combine(Root, "engine", "Flowframes.exe");
    public static string Runtime => Path.Combine(Root, "runtime", "dlss5-visual-enhancer-v7.0");
    public static string Python => Path.Combine(Runtime, "bin", "python-3.13.15-embed-amd64", "python.exe");
    public static string Ffprobe => Directory.GetFiles(Runtime, "ffprobe.exe", SearchOption.AllDirectories).First();
    public static string Ffmpeg => Directory.GetFiles(Runtime, "ffmpeg.exe", SearchOption.AllDirectories).First();
    static string FindRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "runtime")) && Directory.Exists(Path.Combine(d.FullName, "engine"))) return d.FullName;
        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));
    }
    public static void Open(string path) { if (!string.IsNullOrWhiteSpace(path)) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
}

internal sealed class Backend
{
    string? id;
    public bool Running => id != null;
    public event Action<JsonObject>? Event;
    public static bool IsExternal(JsonObject job) => job["ai"]?.ToString() is "GMFSS_union" or "VFSS";
    public async Task Run(JsonObject job, bool useDlss = false)
    {
        if (Running) throw new InvalidOperationException(L.T("��������� ��� ��������."));
        id = Guid.NewGuid().ToString();
        try {
            var client = await ApiConnection.Connect();
            var request = new JsonObject { ["request_id"] = id, ["kind"] = "engine", ["job"] = job.DeepClone(), ["dlss"] = useDlss };
            if (job["action"]?.ToString() == "depth-install") request = new JsonObject { ["request_id"] = id, ["kind"] = "ae", ["mode"] = "depth-install" };
            using var submitted = await client.PostAsync("/v1/jobs", new StringContent(request.ToJsonString(), Encoding.UTF8, "application/json"));
            submitted.EnsureSuccessStatusCode();
            int after = 0;
            while (true) {
                var state = JsonNode.Parse(await client.GetStringAsync($"/v1/jobs/{id}?after={after}"))!.AsObject();
                foreach (var e in state["events"]!.AsArray()) { after = e!["sequence"]!.GetValue<int>(); Event?.Invoke(e.AsObject()); }
                if (after >= state["event_count"]!.GetValue<int>() && state["state"]!.ToString() is "completed" or "failed" or "cancelled" or "interrupted") {
                    if (state["state"]!.ToString() != "completed") Event?.Invoke(new JsonObject { ["type"] = state["state"]!.ToString() == "cancelled" ? "cancelled" : "error", ["message"] = state["error"]?.ToString() ?? state["state"]!.ToString() });
                    break;
                }
                await Task.Delay(250);
            }
        } finally { id = null; }
    }
    public async Task Cancel() { if (id != null) { var c = await ApiConnection.Connect(); using var r = await c.PostAsync($"/v1/jobs/{id}/cancel", null); r.EnsureSuccessStatusCode(); } }
    public async Task Pause(bool value) { if (id != null) { var c = await ApiConnection.Connect(); using var r = await c.PostAsync($"/v1/jobs/{id}/pause", new StringContent(new JsonObject { ["paused"] = value }.ToJsonString(), Encoding.UTF8,"application/json")); r.EnsureSuccessStatusCode(); } }
    public void Kill() { _ = Cancel(); }
    public static async Task<string> Capture(string exe, params string[] arguments)
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string arg in arguments) info.ArgumentList.Add(arg);
        using var p = Process.Start(info)!;
        var stdout = p.StandardOutput.ReadToEndAsync(); var stderr = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync(); string result = await stdout; string errors = await stderr;
        if (p.ExitCode != 0) throw new IOException(errors);
        return result;
    }
}

internal sealed class QueueItem
{
    public JsonObject Job { get; set; } = new();
    public bool Dlss { get; set; }
    public string State { get; set; } = L.T("Ожидает");
    public string Output { get; set; } = "";
    public override string ToString() => $"{State}   ·   {Path.GetFileName(Job["input"]?.ToString())}   ·   {Job["factor"]}×   ·   {(Dlss ? "DLSS" : Job["ai"])}";
}

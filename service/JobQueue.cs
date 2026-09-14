using System.Text.Json.Nodes;
using System.Threading.Channels;
namespace Flowframes.WinUI;

internal sealed class JobQueue
{
    readonly string folder;
    readonly object gate = new();
    readonly Dictionary<string, JsonObject> states = new();
    readonly Channel<string> pending = Channel.CreateUnbounded<string>();
    readonly SemaphoreSlim engineGate = new(1);
    string? active;
    CancellationTokenSource? cancellation;
    WorkerBackend? worker;
    JsonObject? catalog;
    public JobQueue(string data) {
        folder = Path.Combine(data, "jobs"); Directory.CreateDirectory(folder);
        foreach (var f in Directory.GetFiles(folder, "*.json")) try {
            var s = JsonNode.Parse(File.ReadAllText(f))!.AsObject();
            if (s["state"]!.ToString() is "queued" or "running") { s["state"] = "interrupted"; s["error"] = "Service stopped before completion"; File.WriteAllText(f, s.ToJsonString()); }
            states[s["id"]!.ToString()] = s;
        } catch { }
        _ = Task.Run(Loop);
    }
    void Save(JsonObject state) { var p = Path.Combine(folder, state["id"] + ".json"); File.WriteAllText(p + ".tmp", state.ToJsonString()); File.Move(p + ".tmp", p, true); }
    public JsonArray List() { lock (gate) return new JsonArray(states.Values.Select(s => s.DeepClone()).ToArray()); }
    public JsonObject Get(string id, long after) { lock (gate) {
        var copy = states[id].DeepClone().AsObject(); var log = Path.Combine(folder, id + ".events");
        copy["events"] = new JsonArray(File.Exists(log) ? File.ReadLines(log).Skip((int)Math.Clamp(after, 0, int.MaxValue)).Take(500).Select(x => JsonNode.Parse(x)).ToArray() : []);
        return copy;
    } }
    public JsonObject Add(JsonObject request) {
        var key = request["request_id"]?.ToString() ?? throw new ArgumentException("request_id required");
        if (!Guid.TryParse(key, out _)) throw new ArgumentException("request_id must be UUID");
        lock (gate) {
            if (states.TryGetValue(key, out var old)) { if (!JsonNode.DeepEquals(old["request"], request)) throw new ArgumentException("request_id already has different parameters"); return old.DeepClone().AsObject(); }
            if (request["kind"]?.ToString() == "ae") AePipeline.Validate(request);
            else if (request["kind"]?.ToString() != "engine" || request["job"] is not JsonObject) throw new ArgumentException("Unknown job kind");
            var state = new JsonObject { ["id"] = key, ["state"] = "queued", ["request"] = request.DeepClone(), ["created"] = DateTimeOffset.UtcNow.ToString("O"), ["event_count"] = 0 };
            states[key] = state; Save(state); pending.Writer.TryWrite(key); return state.DeepClone().AsObject();
        }
    }
    void Emit(string id, JsonObject e) { lock (gate) {
        var s = states[id]; var index = s["event_count"]!.GetValue<int>() + 1; e["sequence"] = index;
        File.AppendAllText(Path.Combine(folder, id + ".events"), e.ToJsonString() + "\n"); s["event_count"] = index;
        if (e["type"]?.ToString() == "progress") { s["progress"] = e["value"]?.DeepClone(); s["stage"] = e["stage"]?.DeepClone(); }
        if (e["type"]?.ToString() == "complete") s["result"] = e.DeepClone();
        if (e["type"]?.ToString() == "error") s["error"] = e["message"]?.DeepClone();
        Save(s);
    } }
    async Task Loop() { await foreach (var id in pending.Reader.ReadAllAsync()) {
        await engineGate.WaitAsync();
        try {
            JsonObject request;
            lock (gate) { if (states[id]["state"]!.ToString() != "queued") continue; active = id; cancellation = new(); states[id]["state"] = "running"; Save(states[id]); request = states[id]["request"]!.AsObject(); }
            if (request["kind"]!.ToString() == "ae") await new AePipeline((j, dlss) => RunEngine(id, j, dlss), e => Emit(id, e)).Run(request, cancellation.Token);
            else await RunEngine(id, request["job"]!.AsObject(), request["dlss"]?.GetValue<bool>() ?? false);
            lock (gate) { var s = states[id]; s["state"] = cancellation.IsCancellationRequested ? "cancelled" : s["error"] != null ? "failed" : s["result"] != null || request["job"]?["action"]?.ToString() == "catalog" ? "completed" : "failed"; if (s["state"]!.ToString() == "failed" && s["error"] == null) s["error"] = "Worker did not confirm completion"; Save(s); }
        } catch (Exception e) { lock (gate) { states[id]["state"] = cancellation?.IsCancellationRequested == true ? "cancelled" : "failed"; states[id]["error"] = e.Message; Save(states[id]); } }
        finally { lock (gate) { catalog = null; active = null; worker = null; cancellation?.Dispose(); cancellation = null; } engineGate.Release(); }
    } }
    async Task<JsonObject> RunEngine(string id, JsonObject job, bool dlss) {
        cancellation!.Token.ThrowIfCancellationRequested(); worker = new(); JsonObject? result = null; string? error = null;
        worker.Event += e => { if (e["type"]?.ToString() == "complete") result = e; if (e["type"]?.ToString() == "error") error = e["message"]?.ToString();
            // Only final pipeline completion is terminal for AE clients.
            var ev = e.DeepClone().AsObject(); if (states[id]["request"]?["kind"]?.ToString() == "ae" && ev["type"]?.ToString() == "complete") ev["type"] = "stage_complete"; Emit(id, ev);
        };
        await worker.Run(job, dlss); cancellation.Token.ThrowIfCancellationRequested();
        if (error != null) throw new IOException(error);
        return result ?? new JsonObject();
    }
    public void Cancel(string id) { lock (gate) { var s = states[id]; if (s["state"]!.ToString() == "queued") { s["state"] = "cancelled"; Save(s); } else if (active == id) { cancellation!.Cancel(); if (worker != null) _ = worker.Cancel(); } } }
    public async Task Pause(string id, bool paused) { if (active != id || worker == null) throw new InvalidOperationException("Job is not an active engine stage"); await worker.Pause(paused); }
    public async Task<JsonObject> Capabilities() {
        if (catalog != null) return catalog.DeepClone().AsObject();
        await engineGate.WaitAsync(); try {
            if (catalog != null) return catalog.DeepClone().AsObject();
            var w = new WorkerBackend(); JsonObject? c = null;
            w.Event += e => { if (e["type"]?.ToString() == "catalog") c = e.DeepClone().AsObject(); };
            await w.Run(new JsonObject { ["action"] = "catalog" });
            c ??= new JsonObject { ["ais"] = new JsonArray() };
            foreach (var (name, variants) in new[] { ("GMFSS_union", new[]{"prototype_vanillagan", "prototype_wgan"}), ("VFSS",new[]{"anime","real"}) }) {
                var models = new JsonArray(); foreach (var v in variants) models.Add(new JsonObject { ["Name"] = v, ["Dir"] = v, ["SupportsAlpha"] = false });
                c["ais"]!.AsArray().Add(new JsonObject { ["id"] = name, ["models"] = models, ["installed"] = File.Exists(Path.Combine(Locations.Root,"runtime","interpolation-cuda","python","python.exe")) });
            }
            c["depth"] = new JsonObject { ["model"] = "Depth Anything V2 Small", ["installed"] = File.Exists(Path.Combine(Locations.Root,"runtime","depth","model.onnx")), ["input_size"] = 518 };
            c["nr"] = new JsonObject { ["passes"] = new JsonArray(1,2,3), ["scales"] = new JsonArray(1,1.5,1.724,2,3) };
            JsonObject probe=new();
            try {
                var text=await WorkerBackend.Capture(Locations.Python,Path.Combine(Locations.Root,"app","Dlss","bridge.py"),"--runtime",Locations.Runtime);
                foreach(var line in text.Split('\n')) try { var value=JsonNode.Parse(line)?.AsObject(); if(value?["event"]?.ToString()=="probe") probe=value; } catch { }
            } catch(Exception e) { probe["detail"]=e.Message; }
            c["gpus"]=probe["gpus"]?.DeepClone() ?? new JsonArray();
            bool nvidia=c["gpus"]!.AsArray().Count>0;
            c["nr"]!["available"]=nvidia && (probe["missing"] as JsonArray)?.Count==0;
            c["nr"]!["detail"]=probe["detail"]?.DeepClone();
            var verifiedPath=Path.Combine(Locations.Root,"model-backend","verified-alpha.json");
            var verified=File.Exists(verifiedPath)?JsonNode.Parse(File.ReadAllText(verifiedPath))!.AsArray():new JsonArray();
            foreach(var ai in c["ais"]!.AsArray()) {
                var id=ai!["id"]!.ToString(); ai["available"]=(ai["installed"]?.GetValue<bool>()??false) && (!(id.Contains("CUDA") || id is "GMFSS_union" or "VFSS") || nvidia);
                foreach(var model in ai["models"]!.AsArray()) model!["alpha_verified"]=verified.Any(v=>v!.ToString()==ai["id"]+"/"+model["Dir"]);
            }
            catalog = c; return c.DeepClone().AsObject();
        } finally { engineGate.Release(); }
    }
}

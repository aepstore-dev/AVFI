using System.Diagnostics;
using System.Text;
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

internal sealed class WorkerBackend
{
    Process? process;
    string jobFile = "";
    bool dlss;
    bool external;
    bool cancelling;
    public static bool IsExternal(JsonObject job) => job["ai"]?.ToString() is "GMFSS_union" or "VFSS";
    public bool Running => process is { HasExited: false };
    public event Action<JsonObject>? Event;
    void Send(string line)
    {
        try { if (JsonNode.Parse(line) is JsonObject obj) { if (obj["type"] == null && obj["event"] != null) obj["type"] = obj["event"]!.ToString(); Event?.Invoke(obj); } }
        catch (JsonException) { Event?.Invoke(new JsonObject { ["type"] = "log", ["message"] = line }); }
    }
    public async Task Run(JsonObject job, bool useDlss = false)
    {
        if (Running) throw new InvalidOperationException(L.T("Обработка уже запущена."));
        cancelling = false;
        Directory.CreateDirectory(Path.Combine(Locations.Data, "jobs"));
        jobFile = Path.Combine(Locations.Data, "jobs", Guid.NewGuid() + ".json");
        await File.WriteAllTextAsync(jobFile, job.ToJsonString());
        external = !useDlss && IsExternal(job);
        dlss = useDlss || external;
        var info = new ProcessStartInfo { FileName = dlss ? Locations.Python : Locations.Engine, UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Locations.Root, RedirectStandardInput = dlss, RedirectStandardOutput = dlss, RedirectStandardError = dlss };
        var temporary=Path.Combine(Locations.Root,"Temp");Directory.CreateDirectory(temporary);info.Environment["TEMP"]=temporary;info.Environment["TMP"]=temporary;
        if (dlss)
        {
            info.StandardOutputEncoding = Encoding.UTF8;
            info.StandardErrorEncoding = Encoding.UTF8;
            info.Environment["PYTHONIOENCODING"] = "utf-8";
        }
        if (external)
        {
            bool setup = job["action"]?.ToString() == "download";
            if (!setup) info.FileName = Path.Combine(Locations.Root, "runtime", "interpolation-cuda", "python", "python.exe");
            if (!File.Exists(info.FileName)) throw new IOException(L.T("Откройте «Модели» и нажмите «Загрузить выбранную модель»: требуется локальное CUDA-окружение."));
            info.ArgumentList.Add(Path.Combine(Locations.Root, "model-backend", setup ? "setup_models.py" : "interpolate.py"));
            info.ArgumentList.Add("--root"); info.ArgumentList.Add(Locations.Root);
            info.ArgumentList.Add("--job"); info.ArgumentList.Add(jobFile);
            info.Environment["PYTHONUNBUFFERED"] = "1";
        }
        else if (dlss)
        {
            info.ArgumentList.Add(Path.Combine(Locations.Root, "app", "Dlss", "bridge.py"));
            info.ArgumentList.Add("--runtime"); info.ArgumentList.Add(Locations.Runtime);
            info.ArgumentList.Add("--job"); info.ArgumentList.Add(jobFile);
        }
        else { info.ArgumentList.Add("--worker"); info.ArgumentList.Add(jobFile); }
        process = Process.Start(info) ?? throw new IOException(L.T("Не удалось запустить движок."));
        try
        {
            if (dlss)
            {
                async Task Read(StreamReader reader, bool error)
                {
                    while (await reader.ReadLineAsync() is { } line)
                        if (error) Event?.Invoke(new JsonObject { ["type"] = "log", ["message"] = line }); else Send(line);
                }
                await Task.WhenAll(Read(process.StandardOutput, false), Read(process.StandardError, true), process.WaitForExitAsync());
            }
            else
            {
                long position = 0;
                string pending = "";
                async Task ReadEvents()
                {
                    string path = jobFile + ".events";
                    if (!File.Exists(path)) return;
                    using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    file.Seek(position, SeekOrigin.Begin);
                    using var reader = new StreamReader(file);
                    pending += await reader.ReadToEndAsync(); position = file.Position;
                    int end;
                    while ((end = pending.IndexOf('\n')) >= 0) { Send(pending[..end]); pending = pending[(end + 1)..]; }
                }
                while (!process.HasExited) { await ReadEvents(); await Task.Delay(180); }
                await ReadEvents();
            }
            if (process.ExitCode != 0) Event?.Invoke(new JsonObject { ["type"] = cancelling ? "cancelled" : "error", ["message"] = cancelling ? L.T("Обработка отменена") : L.I($"Движок завершился с кодом {process.ExitCode}. Подробности в журнале.") });
        }
        finally { process.Dispose(); process = null; }
    }
    public async Task Cancel()
    {
        if (!Running) return;
        cancelling = true;
        var current = process!;
        if (dlss) { await current.StandardInput.WriteLineAsync("cancel"); await current.StandardInput.FlushAsync(); }
        else await File.WriteAllTextAsync(jobFile + ".command", "cancel");
        var exited = current.WaitForExitAsync();
        if (await Task.WhenAny(exited, Task.Delay(8000)) != exited) { try { current.Kill(true); } catch (InvalidOperationException) { } }
    }
    public async Task Pause(bool value)
    {
        if (!Running) return;
        if (external) { await process!.StandardInput.WriteLineAsync(value ? "pause" : "resume"); await process.StandardInput.FlushAsync(); }
        else if (!dlss) await File.WriteAllTextAsync(jobFile + ".command", value ? "pause" : "resume");
    }
    public void Kill() { try { if (Running) process!.Kill(true); } catch { } }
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

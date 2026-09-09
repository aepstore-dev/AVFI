using Flowframes.Data;
using Flowframes.Forms.Main;
using Flowframes.IO;
using Flowframes.Main;
using Flowframes.Media;
using Flowframes.Os;
using Flowframes.Ui;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Flowframes;

// Protocol adapter for the WinUI client. No legacy window is shown.
internal static class Worker
{
    public static bool Active;
    static string events = "";
    static readonly object gate = new();
    public static string LastError = "";
    public static void Emit(object value)
    {
        if (!Active || events.Length == 0) return;
        lock (gate) File.AppendAllText(events, JsonConvert.SerializeObject(value) + "\n");
    }
    public static void Run(string jobPath)
    {
        Active = true;
        events = jobPath + ".events";
        File.WriteAllText(events, "");
        Application.EnableVisualStyles();
        Control.CheckForIllegalCrossThreadCalls = false;
        Program.mainForm = new Form1();
        _ = Program.mainForm.Handle;
        Logger.textbox = new TextBox();
        Application.ThreadException += (_, e) => { LastError = e.Exception.ToString(); Emit(new { type = "error", message = LastError }); Application.ExitThread(); };
        var timer = new System.Windows.Forms.Timer { Interval = 150 };
        bool started = false;
        timer.Tick += async (_, _) =>
        {
            if (started) return;
            started = true;
            try { await Execute(JObject.Parse(File.ReadAllText(jobPath))); }
            catch (Exception e) { LastError = e.ToString(); Emit(new { type = "error", message = LastError }); }
            finally { timer.Stop(); Application.ExitThread(); }
        };
        var commands = new System.Windows.Forms.Timer { Interval = 200 };
        var lastDiskCheck = DateTime.UtcNow;
        commands.Tick += (_, _) =>
        {
            if (Program.busy && Interpolate.currentSettings != null && (DateTime.UtcNow - lastDiskCheck).TotalSeconds > 15)
            {
                lastDiskCheck = DateTime.UtcNow;
                try
                {
                    long free = new DriveInfo(Path.GetPathRoot(Interpolate.currentSettings.tempFolder)!).AvailableFreeSpace;
                    if (free < Config.GetInt("lowDiskSpaceCancelGb", 2) * 1073741824L) { LastError = "Недостаточно места для обработки."; Interpolate.Cancel("", true); }
                    else if (free < Config.GetInt("lowDiskSpacePauseGb", 5) * 1073741824L && !AiProcessSuspend.aiProcFrozen)
                    { AiProcessSuspend.SuspendIfRunning(); Emit(new { type = "warning", message = "Интерполяция приостановлена: мало свободного места." }); }
                }
                catch (Exception e) { Logger.Log(e.Message, true); }
            }
            string path = jobPath + ".command";
            if (!File.Exists(path)) return;
            string command;
            try { command = File.ReadAllText(path).Trim(); File.Delete(path); } catch { return; }
            if (command == "cancel") { AiProcessSuspend.ResumeIfPaused(); Interpolate.Cancel("", true); }
            if (command == "pause") AiProcessSuspend.SuspendIfRunning();
            if (command == "resume") AiProcessSuspend.ResumeIfPaused();
        };
        commands.Start(); timer.Start();
        Application.Run();
        Environment.Exit(LastError.Length == 0 ? 0 : 1);
    }
    static async Task Execute(JObject job)
    {
        if (job["config"] is JObject config)
            foreach (var p in config.Properties()) Config.Set(p.Name, p.Value.ToString());
        // Preview is delivered to WinUI separately; legacy preview controls stay inactive.
        Config.Set("disablePreview", "True");
        Config.Set("cmdDebugMode", "0");
        string action = (string?)job["action"] ?? "run";
        if (action == "catalog")
        {
            var ais = Implementations.NetworksAll.Select(ai => new {
                id = ai.NameInternal, name = ai.FriendlyName, package = ai.PkgDir,
                installed = Directory.Exists(Path.Combine(Paths.GetPkgPath(), ai.PkgDir)) && (ai.Backend != AI.AiBackend.Pytorch || Python.IsPytorchReady()),
                models = Directory.Exists(Path.Combine(Paths.GetPkgPath(), ai.PkgDir)) ? AiModels.GetModels(ai).Models : new List<ModelCollection.ModelInfo>()
            }).ToArray();
            Emit(new { type = "catalog", ais, config = Config.cachedValues,
                encoderInfo = Enum.GetValues<Enums.Encoding.Encoder>().ToDictionary(e => e.ToString(), e => new { pixels = Flowframes.MiscUtils.OutputUtils.GetEncoderInfoVideo(e).PixelFormats.Select(p => p.ToString()), qualities = Flowframes.MiscUtils.OutputUtils.GetEncoderInfoVideo(e).QualityLevels }),
                formatEncoders = Enum.GetValues<Enums.Output.Format>().ToDictionary(f => f.ToString(), f => Enum.GetValues<Enums.Encoding.Encoder>().Where(e => Flowframes.MiscUtils.OutputUtils.GetSupportedCodecs(f).Contains(Flowframes.MiscUtils.OutputUtils.GetEncoderInfoVideo(e).Codec)).Select(e => e.ToString())),
                formats = Enum.GetNames<Enums.Output.Format>(), encoders = Enum.GetNames<Enums.Encoding.Encoder>(), pixels = Enum.GetNames<Enums.Encoding.PixelFormat>() });
            return;
        }
        VulkanUtils.Init();
        NvApi.Init();
        AI ai = Implementations.NetworksAll.First(a => a.NameInternal == (string?)job["ai"]);
        if (action != "download" && ai.Backend == AI.AiBackend.Pytorch && !Python.IsPytorchReady()) throw new Exception("Для этого движка не установлен Python/PyTorch Flowframes. Выберите RIFE NCNN или установите исходный пакет компонентов CUDA.");
        var model = AiModels.GetModelByDir(ai, (string?)job["model"] ?? "") ?? throw new Exception("Выберите доступную модель.");
        if (action == "download") { await ModelDownloader.DownloadModelFiles(ai, model.Dir); Emit(new { type = "complete", output_path = Path.Combine(Paths.GetPkgPath(), ai.PkgDir, model.Dir) }); return; }
        string input = (string)job["input"]!;
        var media = new MediaFile(input, false);
        if (Directory.Exists(input)) media.InputRate = new Fraction((string?)job["fps"] ?? "24");
        Interpolate.currentMediaFile = media;
        await media.Initialize(false);
        var fps = new Fraction((string?)job["fps"] ?? "0");
        if (fps.GetFloat() <= 0) throw new Exception("Не удалось определить частоту кадров.");
        var output = job["export"]?.ToObject<OutputSettings>() ?? new OutputSettings { Format = Enums.Output.Format.Mkv, Encoder = Enums.Encoding.Encoder.X264, PixelFormat = Enums.Encoding.PixelFormat.Yuv420P, Quality = "High" };
        var settings = new InterpSettings(input, (string)job["output_dir"]!, ai, fps, fps,
            (float?)job["factor"] ?? 2, (float?)job["speed"] ?? 1, output, model);
        Interpolate.currentSettings = settings;
        Program.mainForm.currInDuration = media.DurationMs;
        Program.mainForm.currInDurationCut = media.DurationMs;
        Program.mainForm.currInFps = Program.mainForm.currInFpsDetected = fps;
        Program.mainForm.currInFrames = media.FrameCount;
        await settings.RefreshInputRes();
        if (action == "inspect") { Emit(new { type = "temp", path = settings.tempFolder }); return; }
        if (action == "Cleanup")
        {
            string temp = Path.GetFullPath(settings.tempFolder);
            if (job["cleanup_path"]?.ToString() != temp || temp == Path.GetPathRoot(temp) || !temp.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                throw new Exception("Путь очистки не совпадает с подтверждённой временной папкой.");
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
            Emit(new { type = "complete", output_path = "", message = "Временная папка очищена." }); return;
        }
        if ((bool?)job["trim"] == true)
        {
            QuickSettingsTab.trimEnabled = true;
            QuickSettingsTab.UpdateTrim(new TextBox { Text = (string?)job["trim_start"] ?? "00:00:00" }, new TextBox { Text = (string?)job["trim_end"] ?? "00:00:01" });
        }
        if (action == "run") await Interpolate.Start();
        else if (action == "realtime") await Interpolate.Realtime();
        else await InterpolateSteps.Run(action);
        if (Interpolate.canceled) Emit(new { type = "cancelled", message = LastError });
        else if (LastError.Length > 0) Emit(new { type = "error", message = LastError });
        else if (action == "run" && !File.Exists(settings.FullOutPath) && !Directory.Exists(settings.FullOutPath))
            throw new Exception("Движок завершился без выходного файла. Проверьте журнал.");
        else Emit(new { type = "complete", output_path = settings.FullOutPath ?? settings.tempFolder });
    }
}




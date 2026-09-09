using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Flowframes.Dlss;

/// <summary>Video job UI backed by a separate, cancellable Python runtime process.</summary>
internal sealed class DlssPanel : UserControl
{
    private readonly TextBox input = new(), output = new(), runtime = new();
    private readonly ComboBox mode = Choices("Интерполяция", "Улучшение изображения", "Интерполяция + улучшение");
    private readonly ComboBox fps = Choices("2x", "4x", "8x", "12x");
    private readonly ComboBox style = Choices("Default", "Natural", "Cinematic");
    private readonly ComboBox scale = Choices("1", "1.5", "1.724", "2", "3");
    private readonly ComboBox codec = Choices("H.264", "H.265", "AV1", "H.264 (NVIDIA NVENC)", "H.265 (NVIDIA NVENC)", "AV1 (NVIDIA NVENC)");
    private readonly ComboBox quality = Choices("Best", "Good", "Max", "Auto (Default)");
    private readonly ComboBox aiGpu = new(), videoGpu = new();
    private readonly NumericUpDown intensity = new() { Minimum = 0, Maximum = 2, DecimalPlaces = 2, Increment = 0.05m, Value = 1 };
    private readonly NumericUpDown tone = Strength(1), structure = Strength(1), skin = Strength(-1);
    private readonly ComboBox nrPreset = Choices("Default", "Preset #1", "Preset #2", "Preset #3");
    private readonly Button run = new() { Text = "Начать", AutoSize = true };
    private readonly Button stop = new() { Text = "Отмена", AutoSize = true, Enabled = false };
    private readonly Button probe = new() { Text = "Проверить GPU / runtime", AutoSize = true };
    private readonly ProgressBar progress = new() { Dock = DockStyle.Top, Height = 14 };
    private readonly Label status = new() { Text = "Выберите видео и режим. Результат: MKV, SDR.", AutoSize = true, MaximumSize = new Size(820, 0) };
    private readonly TableLayoutPanel fields = new() { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3 };
    private Process? process;
    private bool cancelling;
    private string? finalOutput;
    private readonly string settingsPath = Path.Combine(AppContext.BaseDirectory, "FlowframesData", "dlss-settings.json");
    private readonly Func<string> existingInput;
    private sealed record GpuChoice(string Id, string Label) { public override string ToString() => Label; }

    public DlssPanel(Func<string> existingInput)
    {
        this.existingInput = existingInput;
        Dock = DockStyle.Fill;
        AccessibleName = "Обработка видео DLSS";
        AutoScroll = true;
        BackColor = Color.FromArgb(32, 32, 32);
        ForeColor = Color.WhiteSmoke;
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 155));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180));
        ResetGpus();
        runtime.Text = FindRuntime();
        output.Text = Path.Combine(AppContext.BaseDirectory, "DLSS-output");
        AddRow("Видео", input, Browse(false, input));
        AddRow("Папка результата", output, Browse(true, output));
        AddRow("Папка Merserk v7.0", runtime, Browse(true, runtime));
        AddRow("Режим", mode, probe);
        AddRow("Интерполяция × FPS", fps);
        AddRow("GPU обработки", aiGpu);
        AddRow("GPU NVENC", videoGpu);
        AddRow("Стиль улучшения", style);
        AddRow("Интенсивность 0–2", intensity);
        AddRow("Тон 0–2", tone);
        AddRow("Структура 0–2", structure);
        AddRow("Кожа −1…2", skin);
        AddRow("NR-пресет", nrPreset);
        AddRow("Масштаб DLSS", scale);
        AddRow("Кодек / MKV", codec);
        AddRow("Качество кодирования", quality);
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top };
        var useInput = new Button { Text = "Видео из Flowframes", AutoSize = true };
        var open = new Button { Text = "Открыть результат", AutoSize = true };
        var strong = new Button { Text = "Сильный эффект", AutoSize = true };
        strong.Click += (_, _) =>
        {
            if (process != null) return;
            if (mode.SelectedIndex == 0) mode.SelectedIndex = 1;
            style.SelectedItem = "Cinematic";
            intensity.Value = tone.Value = structure.Value = skin.Value = 2;
            scale.SelectedItem = "1";
            status.Text = "Cinematic: интенсивность, тон, структура и кожа = 2; масштаб 1×. Сравните результат: усиление может менять лица и детали.";
        };
        actions.Controls.AddRange(new Control[] { run, stop, useInput, open, strong });
        var body = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Padding = new Padding(8) };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        body.Controls.Add(actions);
        body.Controls.Add(progress);
        body.Controls.Add(status);
        body.Controls.Add(fields);
        body.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(780, 0), Text = "Экспериментальный DLSS. Neural Rendering меняет детали и освещение. В совместном режиме первый этап сохраняется отдельно (H.264 lossless). Настройки этой вкладки независимы от RIFE. HDR не включён." });
        Controls.Add(body);
        LoadSettings();
        mode.SelectedIndexChanged += (_, _) => UpdateMode();
        UpdateMode();
        useInput.Click += (_, _) => input.Text = this.existingInput();
        probe.Click += async (_, _) => await StartAsync(true);
        run.Click += async (_, _) => await StartAsync(false);
        stop.Click += async (_, _) => await CancelAsync();
        open.Click += (_, _) => { if (Directory.Exists(output.Text)) Process.Start(new ProcessStartInfo("explorer.exe", output.Text) { UseShellExecute = true }); };
        Disposed += (_, _) => KillWorker();
    }

    private static ComboBox Choices(params string[] values)
    {
        var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        box.Items.AddRange(values); box.SelectedIndex = 0; return box;
    }
    private static NumericUpDown Strength(decimal value) => new()
    { Minimum = value < 0 ? -1 : 0, Maximum = 2, DecimalPlaces = 2, Increment = 0.1m, Value = value };
    private void AddRow(string title, Control control, Control? action = null)
    {
        int row = fields.RowCount++;
        fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        fields.Controls.Add(new Label { Text = title, AutoSize = true, Margin = new Padding(3, 7, 3, 3) }, 0, row);
        control.Dock = DockStyle.Top; control.Margin = new Padding(3, 4, 3, 4);
        control.AccessibleName = title;
        fields.Controls.Add(control, 1, row);
        if (action != null) fields.Controls.Add(action, 2, row);
    }
    private static Button Browse(bool folder, TextBox target)
    {
        var button = new Button { Text = "Обзор…", AutoSize = true };
        button.Click += (_, _) =>
        {
            if (folder) { using var dialog = new FolderBrowserDialog(); if (dialog.ShowDialog() == DialogResult.OK) target.Text = dialog.SelectedPath; }
            else { using var dialog = new OpenFileDialog { Filter = "Видео|*.mp4;*.mkv;*.mov;*.avi;*.webm;*.m4v;*.ts|Все файлы|*.*" }; if (dialog.ShowDialog() == DialogResult.OK) target.Text = dialog.FileName; }
        };
        return button;
    }
    private static string FindRuntime()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            foreach (string candidate in new[] { Path.Combine(dir.FullName, "dlss-runtime"), Path.Combine(dir.FullName, "runtime", "dlss5-visual-enhancer-v7.0") })
                if (File.Exists(Path.Combine(candidate, "app.py"))) return candidate;
        return "";
    }
    private void ResetGpus()
    {
        foreach (var box in new[] { aiGpu, videoGpu })
        { box.DropDownStyle = ComboBoxStyle.DropDownList; box.Items.Clear(); box.Items.Add(new GpuChoice("auto", "Автоматически")); box.SelectedIndex = 0; }
    }
    private void UpdateMode()
    { fps.Enabled = mode.SelectedIndex != 1; style.Enabled = intensity.Enabled = scale.Enabled = tone.Enabled = structure.Enabled = skin.Enabled = nrPreset.Enabled = mode.SelectedIndex != 0; }
    private object Settings() => new
    {
        input = input.Text.Trim(), output_dir = output.Text.Trim(), runtime = runtime.Text.Trim(),
        mode = new[] { "interpolate", "enhance", "both" }[mode.SelectedIndex], factor = int.Parse(fps.Text.TrimEnd('x')),
        style = style.Text, intensity = intensity.Value, scale = double.Parse(scale.Text, System.Globalization.CultureInfo.InvariantCulture),
        tone = tone.Value, structure = structure.Value, skin = skin.Value, nr_preset = nrPreset.Text,
        codec = codec.Text, quality = quality.Text,
        ai_gpu = (aiGpu.SelectedItem as GpuChoice)?.Id ?? "auto", video_gpu = (videoGpu.SelectedItem as GpuChoice)?.Id ?? "auto"
    };
    private void LoadSettings()
    {
        if (!File.Exists(settingsPath)) return;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(settingsPath)); var s = doc.RootElement;
            input.Text = s.GetProperty("input").GetString(); output.Text = s.GetProperty("output_dir").GetString(); runtime.Text = s.GetProperty("runtime").GetString();
            mode.SelectedIndex = Array.IndexOf(new[] { "interpolate", "enhance", "both" }, s.GetProperty("mode").GetString());
            if (mode.SelectedIndex < 0) mode.SelectedIndex = 0;
            if (s.TryGetProperty("factor", out var factor) && fps.Items.Contains(factor.GetInt32() + "x")) fps.SelectedItem = factor.GetInt32() + "x";
            foreach (var pair in new[] { ("style", style), ("codec", codec), ("quality", quality) })
                if (s.TryGetProperty(pair.Item1, out var value) && pair.Item2.Items.Contains(value.GetString()!)) pair.Item2.SelectedItem = value.GetString();
            intensity.Value = Math.Clamp(s.GetProperty("intensity").GetDecimal(), 0, 2);
            foreach (var pair in new[] { ("tone", tone), ("structure", structure), ("skin", skin) })
                if (s.TryGetProperty(pair.Item1, out var strength)) pair.Item2.Value = Math.Clamp(strength.GetDecimal(), pair.Item2.Minimum, pair.Item2.Maximum);
            if (s.TryGetProperty("nr_preset", out var preset) && nrPreset.Items.Contains(preset.GetString()!)) nrPreset.SelectedItem = preset.GetString();
            var scaleText = s.GetProperty("scale").GetDouble().ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (scale.Items.Contains(scaleText)) scale.SelectedItem = scaleText;
            foreach (var pair in new[] { ("ai_gpu", aiGpu), ("video_gpu", videoGpu) })
                if (s.TryGetProperty(pair.Item1, out var id) && id.GetString() is string uuid && uuid != "auto")
                { pair.Item2.Items.Add(new GpuChoice(uuid, $"Сохранённый GPU: {uuid}")); pair.Item2.SelectedIndex = 1; }
        }
        catch (Exception ex) { status.Text = "Не удалось загрузить настройки: " + ex.Message; }
    }

    private async Task StartAsync(bool probeOnly)
    {
        if (process != null || Program.busy) { status.Text = "Дождитесь завершения текущей задачи."; return; }
        string? jobPath = null;
        bool claimed = false;
        try
        {
            string root = Path.GetFullPath(runtime.Text.Trim());
            string python = Path.Combine(root, "bin", "python-3.13.15-embed-amd64", "python.exe");
            string bridge = Path.Combine(AppContext.BaseDirectory, "Dlss", "bridge.py");
            if (!File.Exists(python) || !File.Exists(bridge)) throw new FileNotFoundException("Не найден Python runtime v7.0 или Dlss/bridge.py. Выберите распакованную папку Merserk.");
            if (!probeOnly && (!Path.IsPathFullyQualified(input.Text.Trim()) || !File.Exists(input.Text.Trim()))) throw new IOException("Выберите существующий видеофайл с полным путём.");
            if (!probeOnly && !Path.IsPathFullyQualified(output.Text.Trim())) throw new IOException("Укажите полный путь папки результата.");
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
            string json = JsonSerializer.Serialize(Settings(), new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(settingsPath, json);
            var start = new ProcessStartInfo(python) { WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
            start.ArgumentList.Add("-u"); start.ArgumentList.Add(bridge); start.ArgumentList.Add("--runtime"); start.ArgumentList.Add(root);
            if (!probeOnly)
            { jobPath = Path.Combine(Path.GetDirectoryName(settingsPath)!, $"dlss-job-{Guid.NewGuid():N}.json"); File.WriteAllText(jobPath, json); start.ArgumentList.Add("--job"); start.ArgumentList.Add(jobPath); }
            start.Environment["PYTHONIOENCODING"] = "utf-8"; start.Environment["PYTHONNOUSERSITE"] = "1";
            start.Environment["PYTHONDONTWRITEBYTECODE"] = "1";
            process = new Process { StartInfo = start };
            cancelling = false; finalOutput = null; progress.Value = 0;
            run.Enabled = probe.Enabled = fields.Enabled = false; stop.Enabled = true;
            Program.mainForm.SetDlssWorking(true); claimed = true;
            status.Text = probeOnly ? "Проверяю runtime и GPU…" : "Запускаю обработку…";
            process.Start();
            string logPath = Path.Combine(Path.GetDirectoryName(settingsPath)!, "dlss-last.log");
            using var log = new StreamWriter(logPath, false, Encoding.UTF8) { AutoFlush = true };
            var stderr = DrainErrorsAsync(process.StandardError, log);
            string? line;
            while ((line = await process.StandardOutput.ReadLineAsync()) != null) HandleEvent(line);
            await process.WaitForExitAsync(); await stderr;
            if (cancelling) status.Text = "Отменено. Завершённые этапы сохранены.";
            else if (process.ExitCode != 0) status.Text = "Ошибка: " + status.Text + " | Подробности: " + logPath;
            else if (!probeOnly && finalOutput == null) throw new IOException("Обработчик завершился без подтверждения результата. См. " + logPath);
        }
        catch (Exception ex) { status.Text = "Ошибка: " + ex.Message; KillWorker(); }
        finally
        {
            process?.Dispose(); process = null;
            if (jobPath != null && File.Exists(jobPath)) File.Delete(jobPath);
            fields.Enabled = run.Enabled = probe.Enabled = true; stop.Enabled = false; UpdateMode();
            if (claimed) Program.mainForm.SetDlssWorking(false);
        }
    }
    private static async Task DrainErrorsAsync(StreamReader reader, StreamWriter log)
    { string? line; while ((line = await reader.ReadLineAsync()) != null) await log.WriteLineAsync(line); }
    private void HandleEvent(string line)
    {
        using var doc = JsonDocument.Parse(line); var e = doc.RootElement;
        switch (e.GetProperty("event").GetString())
        {
            case "progress": progress.Value = (int)Math.Clamp(e.GetProperty("value").GetDouble() * 100, 0, 100); status.Text = e.GetProperty("stage").GetString() + ": " + e.GetProperty("message").GetString(); break;
            case "error": status.Text = e.GetProperty("message").GetString(); break;
            case "cancelled": cancelling = true; break;
            case "stage_complete": status.Text = "Этап сохранён: " + e.GetProperty("output_path").GetString(); break;
            case "complete":
                finalOutput = e.GetProperty("output_path").GetString();
                if (!File.Exists(finalOutput)) throw new IOException("Выходной файл отсутствует.");
                progress.Value = 100; status.Text = "Готово: " + finalOutput;
                if (e.TryGetProperty("warnings", out var warnings) && warnings.GetArrayLength() > 0)
                    status.Text += "\nВнимание: " + string.Join(" ", warnings.EnumerateArray().Select(w => w.GetString()));
                if (e.TryGetProperty("report_path", out var report)) status.Text += "\nОтчёт: " + report.GetString();
                break;
            case "probe":
                var aiId = (aiGpu.SelectedItem as GpuChoice)?.Id;
                var videoId = (videoGpu.SelectedItem as GpuChoice)?.Id;
                ResetGpus();
                foreach (var gpu in e.GetProperty("gpus").EnumerateArray())
                {
                    string id = gpu.GetProperty("uuid").GetString()!;
                    string name = gpu.GetProperty("name").GetString()!;
                    if (gpu.TryGetProperty("ai_compatible", out var compatible) && compatible.GetBoolean()) aiGpu.Items.Add(new GpuChoice(id, name));
                    videoGpu.Items.Add(new GpuChoice(id, name));
                }
                foreach (var pair in new[] { (aiGpu, aiId), (videoGpu, videoId) })
                    foreach (GpuChoice gpu in pair.Item1.Items) if (gpu.Id == pair.Item2) pair.Item1.SelectedItem = gpu;
                int missing = e.GetProperty("missing").GetArrayLength();
                status.Text = missing > 0 ? "Отсутствуют файлы: " + string.Join(", ", e.GetProperty("missing").EnumerateArray().Select(p => p.GetString()))
                    : aiGpu.Items.Count == 1 ? "Runtime найден. NVIDIA RTX не обнаружена; обработка DLSS недоступна на этом ПК."
                    : "Runtime найден. GPU доступны; поддержка DLSS проверяется при рендере.";
                break;
        }
    }
    private async Task CancelAsync()
    {
        var active = process; if (active == null) return;
        cancelling = true; stop.Enabled = false; status.Text = "Отменяю…";
        try { await active.StandardInput.WriteLineAsync("cancel"); await active.StandardInput.FlushAsync(); }
        catch (InvalidOperationException) { return; } catch (IOException) { return; }
        try
        {
            await Task.WhenAny(active.WaitForExitAsync(), Task.Delay(8000));
            if (ReferenceEquals(process, active)) KillWorker();
        }
        catch (InvalidOperationException) { /* The completion path disposed the process. */ }
    }
    internal void KillWorker()
    { try { if (process is { HasExited: false }) process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } }
}

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Flowframes.WinUI;

internal sealed partial class MainWindow
{
    string ConfigText(string key, string fallback) { if (config[key] == null) config[key] = fallback; return config[key]!.ToString(); }
    UIElement Toggle(string key, string label, bool value = false)
    {
        var c = new ToggleSwitch { Header = label, IsOn = ConfigText(key, value.ToString()).Equals("true", StringComparison.OrdinalIgnoreCase), OnContent = L.T("Включено"), OffContent = L.T("Выключено") };
        c.Toggled += (_, _) => { config[key] = c.IsOn.ToString(); SaveState(); }; return c;
    }
    UIElement Setting(string key, string label, string value)
    {
        var c = new TextBox { Header = label, Text = ConfigText(key, value) };
        c.LostFocus += (_, _) => { config[key] = c.Text; SaveState(); }; return c;
    }
    UIElement Option(string key, string label, int value, params string[] options)
    {
        var c = Combo(label, options); c.SelectedIndex = int.TryParse(ConfigText(key, value.ToString()), out int i) ? Math.Clamp(i, 0, options.Length - 1) : value;
        c.SelectionChanged += (_, _) => { config[key] = c.SelectedIndex.ToString(); SaveState(); }; return c;
    }
    UIElement BuildExportSettings() => Card(L.T("Дорожки и длительность"), L.T("Настройки интерполяции видео."),
        Row(Toggle("keepAudio", L.T("Сохранять звук"), true), Toggle("keepSubs", L.T("Сохранять субтитры"), true), Toggle("keepMeta", L.T("Сохранять метаданные"), true)),
        Row(Setting("minOutVidLength", L.T("Минимальная длина результата, с"), "5"), Setting("maxFps", L.T("Ограничение FPS · 0 без ограничения"), "0")),
        Option("loopMode", L.T("При удлинении короткого ролика"), 0, L.T("Только зацикленный ролик"), L.T("Оригинал и зацикленный ролик")),
        Toggle("fixOutputDuration", L.T("Корректировать длительность")),
        Setting("exportNamePattern", L.T("Шаблон имени файла"), "[NAME]-[FACTOR]x-[AI]-[MODEL]-[FPS]fps"),
        Setting("exportNamePatternLoop", L.T("Суффикс зацикленной версии"), "-Loop[LOOPS]"));

    UIElement BuildSettings()
    {
        var search = new TextBox { PlaceholderText = L.T("Найти настройку…") };
        var groups = new StackPanel { Spacing = 16 };
        void Group(string title, params UIElement[] entries)
        {
            var card = Card(title, "", entries); groups.Children.Add(card);
            search.TextChanged += (_, _) =>
            {
                string query = search.Text.Trim();
                bool Match(UIElement item) => item switch { TextBox t => (t.Header?.ToString() + " " + t.Text).Contains(query, StringComparison.OrdinalIgnoreCase), ToggleSwitch t => t.Header.ToString()!.Contains(query, StringComparison.OrdinalIgnoreCase), ComboBox c => c.Header.ToString()!.Contains(query, StringComparison.OrdinalIgnoreCase), Grid g => g.Children.Any(Match), _ => false };
                card.Visibility = query.Length == 0 || title.Contains(query, StringComparison.OrdinalIgnoreCase) || entries.Any(Match) ? Visibility.Visible : Visibility.Collapsed;
            };
        }
        Group(L.T("Общее"), Setting("maxVidHeight", L.T("Максимальная высота видео"), "2160"),
            Option("tempFolderLoc", L.T("Где хранить временные кадры"), 4, "Windows Temp", L.T("Рядом с исходником"), L.T("В папке результата"), L.T("Рядом с движком"), L.T("Своя папка")),
            Setting("tempDirCustom", L.T("Своя папка временных файлов"), Path.Combine(Locations.Root, "Temp")), Toggle("keepTempFolder", L.T("Сохранять временные кадры")),
            Toggle("clearLogOnInput", L.T("Очищать журнал при смене исходника"), true));
        Group(L.T("Подготовка кадров"), Row(Toggle("enableAlpha", L.T("Сохранять прозрачность")), Toggle("jpegFrames", L.T("Извлекать в JPEG"), true)),
            Option("dedupMode", L.T("Удаление дубликатов"), 0, L.T("Выключено"), L.T("После извлечения · точнее"), L.T("При извлечении · быстрее")),
            Option("mpdecimateMode", L.T("Режим FFmpeg dedup"), 0, L.T("Обычный"), L.T("Агрессивный")), Setting("dedupThresh", L.T("Порог удаления дубликатов"), "2"),
            Toggle("enableLoop", L.T("Интерполировать стык для бесшовного цикла")), Toggle("scnDetect", L.T("Обнаруживать смену сцен"), true),
            Setting("scnDetectValue", L.T("Порог смены сцены · 0–1"), "0.2"), Option("sceneChangeFillMode", L.T("Заполнение на смене сцены"), 1, L.T("Повтор предыдущего кадра"), L.T("Плавное смешивание")));
        Group(L.T("Кодирование во время интерполяции"), Option("autoEncMode", "Auto-Encode", 2, L.T("Выключено"), L.T("Сохранять обработанные кадры"), L.T("Удалять кадры после кодирования")),
            Option("autoEncBackupMode", L.T("Резервные результаты"), 0, L.T("Выключено"), L.T("Только видео"), L.T("Видео со звуком и субтитрами")),
            Row(Toggle("sbsAllowAutoEnc", L.T("Auto-Encode в пошаговом режиме")), Toggle("alwaysWaitForAutoEnc", L.T("Ждать кодирование"))),
            Toggle("sbsRunPreviousStepIfNeeded", L.T("Выполнять недостающие предыдущие этапы"), true));
        Group(L.T("GPU и модели"), Row(Setting("ncnnGpus", L.T("GPU Vulkan · 0 или 0,1"), "0"), Setting("torchGpus", L.T("GPU CUDA · 0 или 0,1"), "0")),
            Row(Setting("ncnnThreads", L.T("Потоки NCNN"), "4"), Setting("uhdThresh", L.T("Порог UHD"), "1600")),
            Row(Toggle("rifeCudaFp16", "RIFE CUDA FP16"), Toggle("rifeNcnnUseTta", "RIFE NCNN TTA")),
            Setting("dainNcnnTilesize", L.T("Размер плитки DAIN"), "768"));
        Group(L.T("Дополнительно"), Setting("ffEncPreset", L.T("Пресет FFmpeg"), "fast"), Setting("ffEncArgs", L.T("Дополнительные аргументы FFmpeg"), ""),
            Option("serverCombox", L.T("Сервер моделей"), 0, L.T("Автоматически"), L.T("Германия"), L.T("США")), Setting("customServer", L.T("Свой URL сервера моделей"), ""),
            Row(Setting("lowDiskSpacePauseGb", L.T("Пауза при свободном месте менее, ГБ"), "5"), Setting("lowDiskSpaceCancelGb", L.T("Отмена при свободном месте менее, ГБ"), "2")));
        var json = new TextBox { Header = L.T("Дополнительные ключи конфигурации движка (JSON)"), AcceptsReturn = true, MinHeight = 160, Text = "{}" };
        var advanced = new Expander { Header = L.T("Все параметры движка"), HorizontalAlignment = HorizontalAlignment.Stretch, Content = Stack(json, Button(L.T("Загрузить текущие ключи"), () => { json.Text = config.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }); return Task.CompletedTask; }), Button(L.T("Применить JSON"), () => { var obj = JsonNode.Parse(json.Text)!.AsObject(); foreach (var item in obj) config[item.Key] = item.Value?.DeepClone(); SaveState(); pages["settings"] = BuildSettings(); Navigate("settings"); return Task.CompletedTask; })) };
        return Page(L.T("Настройки"), L.T("Изменения сохраняются автоматически. Очередь хранит собственные снимки параметров."), BuildAppSettings(), search, groups, advanced);
    }
    readonly ComboBox completion = Combo(L.T("После успешного завершения всей очереди"), L.T("Ничего"), L.T("Закрыть приложение"), L.T("Сон"), L.T("Гибернация"), L.T("Выключить компьютер"));
    UIElement BuildCompletion() => Card(L.T("После обработки"), L.T("Действие с питанием потребует подтверждения после завершения очереди."), completion);
    async Task CompleteQueue()
    {
        int action = completion.SelectedIndex; if (action == 0) return;
        if (action == 1) { Close(); return; }
        var dialog = new ContentDialog { XamlRoot = root.XamlRoot, Title = L.T("Очередь завершена"), Content = L.T("Выполнить выбранное действие: ") + Selected(completion) + "?", PrimaryButtonText = L.T("Выполнить"), CloseButtonText = L.T("Остаться в приложении") };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        if (action == 4) await Backend.Capture("shutdown.exe", "/s", "/t", "0");
        else SetSuspendState(action == 3, false, false);
    }
    [System.Runtime.InteropServices.DllImport("powrprof.dll", SetLastError = true)]
    static extern bool SetSuspendState(bool hibernate, bool force, bool disableWakeEvent);

    readonly ComboBox dlssMode = Combo(L.T("Режим обработки"), L.T("Улучшение NR"), L.T("Интерполяция FG"), "FG → NR");
    readonly ComboBox nrStyle = Combo(L.T("Стиль"), "Default", "Natural", "Cinematic");
    readonly ComboBox nrPreset = Combo(L.T("NR-пресет"), "Default", "Preset #1", "Preset #2", "Preset #3");
    readonly ComboBox nrScale = Combo(L.T("Масштаб результата"), "1×", "1.5×", "1.724×", "2×", "3×");
    readonly ComboBox dlssCodec = Combo(L.T("Кодек"), "H.264", "H.265", "AV1");
    readonly ComboBox dlssQuality = Combo(L.T("Качество"), "Best", "Max", "Good", "Auto (Default)");
    readonly TextBox aiGpu = new() { Header = L.T("GPU обработки · auto или UUID"), Text = "auto" };
    readonly TextBox videoGpu = new() { Header = L.T("GPU кодирования · auto или UUID"), Text = "auto" };
    readonly Slider intensity = new() { Header = L.T("Общая интенсивность"), Minimum = 0, Maximum = 2, Value = 1, StepFrequency = .05 };
    readonly Slider tone = new() { Header = L.T("Локальное освещение"), Minimum = 0, Maximum = 2, Value = 1, StepFrequency = .05 };
    readonly Slider structure = new() { Header = L.T("Детали и структура"), Minimum = 0, Maximum = 2, Value = 1, StepFrequency = .05 };
    readonly Slider skin = new() { Header = L.T("Структура кожи · −1 автоматически"), Minimum = -1, Maximum = 2, Value = -1, StepFrequency = .05 };
    readonly ComboBox nrMotion = Combo(L.T("Подготовка движения"), L.T("Точная · с проверкой"), L.T("Исходная · 640 px"), L.T("Нулевые векторы · диагностика"));
    readonly ComboBox nrPasses = Combo(L.T("Последовательные проходы NR"), L.T("1 проход"), L.T("2 прохода"), L.T("3 прохода"));
    readonly ToggleSwitch nrAutoMask = new() { Header = L.T("Автоматическая маска NR"), OnContent = L.T("Включена"), OffContent = L.T("Выключена") };
    readonly TextBox nrTestStart = new() { Header = L.T("Начало тестового фрагмента, секунд"), Text = "0" };
    readonly TextBox nrInputPath = new() { Header = L.T("Исходное видео"), IsReadOnly = true, PlaceholderText = L.T("Выберите видео или перетащите его в окно") };
    readonly TextBox nrOutputPath = new() { Header = L.T("Папка результата"), IsReadOnly = true, PlaceholderText = L.T("Будет выбрана рядом с исходником") };
    UIElement BuildDlss() => Page(L.T("DLSS · обработка видео"), L.T("Выберите видео, настройте NR и запустите обработку."),
        Card(L.T("Видео и результат"), L.T("Можно перетащить видео прямо в это окно."), nrInputPath,
            Button(L.T("Выбрать видео"), async () => { if (await Pick() is { } path) await SetInput(path); }), nrOutputPath,
            Button(L.T("Папка результата"), async () => { if (await Pick(true) is { } path) output.Text = path; })),
        Card(L.T("Режим"), L.T("NR — экспериментальная обработка готового видео. Сила изменений зависит от материала и работы NR."), Row(dlssMode, nrScale), Row(nrStyle, nrPreset)),
        Card(L.T("Движение и повторная обработка"), L.T("Каждый проход обрабатывает результат предыдущего. Эффект может усиливаться вместе с искажениями. Для 2–3 проходов выберите масштаб 1×."), Row(nrMotion, nrPasses), nrAutoMask),
        Card(L.T("Характер изображения"), L.T("Параметры передаются NR. Ползунки не гарантируют эффект как в игровой интеграции."), intensity, tone, structure, skin,
            Button(L.T("Сильный пресет"), () => { nrStyle.SelectedItem = "Cinematic"; intensity.Value = tone.Value = structure.Value = skin.Value = 2; nrScale.SelectedIndex = 0; return Task.CompletedTask; })),
        Card(L.T("Экспорт и GPU"), L.T("Для этого режима используются параметры кодирования ниже."), Row(dlssCodec, dlssQuality), Row(aiGpu, videoGpu),
            Button(L.T("Показать доступные NVIDIA GPU"), async () => { string result = await Backend.Capture(Locations.Python, Path.Combine(AppContext.BaseDirectory, "Dlss", "bridge.py"), "--runtime", Locations.Runtime); Log(result); Navigate("log"); }),
            Row(RunButton(L.T("Начать DLSS-обработку"), () => Start(true)), Button(L.T("Добавить в очередь"), AddQueue))),
        Card(L.T("Сравнить на одном фрагменте"), L.T("7 вариантов по 3 секунды: исходное/проверенное движение, автомаска, NR-пресеты 1–3 и двойной проход. Все видео, отчёты и страница сравнения сохранятся в отдельную папку."), nrTestStart,
            RunButton(L.T("Собрать NR-сравнение"), async () => {
                var job = MakeJob(true); job["mode"] = "enhance"; job["nr_diagnostic"] = true;
                if (!double.TryParse(nrTestStart.Text.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var start) || !double.IsFinite(start) || start < 0) throw new IOException(L.T("Укажите начало фрагмента в секундах."));
                job["test_start"] = start; job["test_seconds"] = 3; await RunJob(job, true);
            }), Button(L.T("Открыть последнее сравнение"), () => { if (Path.GetExtension(lastOutput) == ".html") Locations.Open(lastOutput); else throw new IOException(L.T("Сначала выполните NR-сравнение.")); return Task.CompletedTask; })));
    JsonObject MakeDlssJob()
    {
        if (Directory.Exists(input.Text)) throw new IOException(L.T("DLSS-режим принимает видеофайл. Папки кадров доступны в обычной интерполяции."));
        return new JsonObject { ["input"] = input.Text, ["output_dir"] = output.Text, ["factor"] = Factor,
            ["mode"] = new[] { "enhance", "interpolate", "both" }[dlssMode.SelectedIndex], ["style"] = Selected(nrStyle), ["nr_preset"] = Selected(nrPreset),
            ["intensity"] = intensity.Value, ["tone"] = tone.Value, ["structure"] = structure.Value, ["skin"] = skin.Value,
            ["motion_mode"] = new[] { "validated", "legacy", "zero" }[Math.Max(0, nrMotion.SelectedIndex)], ["automatic_mask"] = nrAutoMask.IsOn, ["nr_passes"] = Math.Max(0,nrPasses.SelectedIndex)+1,
            ["scale"] = new[] { 1, 1.5, 1.724, 2, 3 }[nrScale.SelectedIndex], ["codec"] = Selected(dlssCodec), ["quality"] = Selected(dlssQuality), ["ai_gpu"] = aiGpu.Text, ["video_gpu"] = videoGpu.Text };
    }
}


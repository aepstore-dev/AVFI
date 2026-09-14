using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;

namespace Flowframes.WinUI;

internal sealed partial class MainWindow : Window
{
    readonly NavigationView nav = new() { IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed, IsSettingsVisible = false, OpenPaneLength = 210, PaneDisplayMode = NavigationViewPaneDisplayMode.Left };
    readonly Grid root = new();
    readonly ContentControl body = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    readonly TextBlock status = Text(L.T("Готов к работе"));
    readonly ProgressBar progress = new() { Minimum = 0, Maximum = 100, Height = 4 };
    readonly TextBox input = new() { Header = L.T("Исходное видео или папка с кадрами"), PlaceholderText = L.T("Перетащите видео в окно или выберите файл") };
    readonly TextBox output = new() { Header = L.T("Папка результата") };
    readonly TextBlock mediaInfo = Text(L.T("Добавьте видео — частота кадров определится автоматически."));
    readonly ComboBox ai = Combo(L.T("Движок"), "RIFE_NCNN");
    readonly ComboBox model = Combo(L.T("Модель"));
    readonly ComboBox factor = Combo(L.T("Коэффициент интерполяции"), "2×", "4×", "8×", "12×");
    readonly ComboBox speed = Combo(L.T("Скорость воспроизведения"), L.T("Обычная"), L.T("Замедление 2×"), L.T("Замедление 4×"), L.T("Замедление 8×"), L.T("Замедление 12×"));
    readonly TextBox fps = new() { Header = L.T("FPS исходника"), Text = "24", IsReadOnly = true };
    readonly TextBlock fpsResult = Text("24 → 48 FPS", 19);
    readonly ComboBox format = Combo(L.T("Контейнер"), "Mkv", "Mp4", "Webm", "Mov", "Avi", "Gif", "Images", "Realtime");
    readonly ComboBox encoder = Combo(L.T("Кодировщик"), "X264");
    readonly ComboBox pixel = Combo(L.T("Цвет и глубина"), "Yuv420P");
    readonly ComboBox quality = Combo(L.T("Качество"), "High", "VeryHigh", "Medium", "Lossless", "Custom");
    readonly TextBox customQuality = new() { Header = L.T("Своё качество (CRF / QP)"), Text = "18" };
    readonly ToggleSwitch trim = new() { Header = L.T("Обрезать видео"), OffContent = L.T("Целиком"), OnContent = L.T("Выбранный фрагмент") };
    readonly TextBox trimStart = new() { Header = L.T("Начало · чч:мм:сс"), Text = "00:00:00" };
    readonly TextBox trimEnd = new() { Header = L.T("Конец · чч:мм:сс"), Text = "00:00:10" };
    readonly TextBox log = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 320, FontFamily = new FontFamily("Cascadia Mono"), FontSize = 12 };
    readonly Image preview = new() { MaxHeight = 460, Stretch = Stretch.Uniform };
    readonly ObservableCollection<QueueItem> queue = new();
    readonly ListView queueView = new() { SelectionMode = ListViewSelectionMode.Single, MinHeight = 240 };
    readonly Backend backend = new();
    readonly Dictionary<string, UIElement> pages = new();
    readonly List<Button> runButtons = new();
    readonly JsonObject config = new();
    JsonObject catalog = new();
    QueueItem? activeItem;
    bool queueRunning, stopQueue, paused, restoring;
    string lastOutput = "", currentPage = "interpolation";
    readonly Button cancelButton = new() { Content = L.T("Отменить"), IsEnabled = false };
    readonly Button pauseButton = new() { Content = L.T("Пауза"), IsEnabled = false };

    public MainWindow()
    {
        Title = "AVFI — Aepstore Video Frame Interpolation";
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "AVFI.ico"));
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1220, 860));
        Directory.CreateDirectory(Locations.Data);
        LoadState();
        SystemBackdrop = new MicaBackdrop();
        root.Background = new SolidColorBrush(ColorHelper.FromArgb(255, 30, 30, 30));
        AppWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
        AppWindow.TitleBar.ButtonForegroundColor = Colors.White;
        int dark = 1;
        DwmSetWindowAttribute(WinRT.Interop.WindowNative.GetWindowHandle(this), 20, ref dark, sizeof(int));
        root.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var brand = new Image { Source = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "AVFI.png"))), Width = 139.4, Height = 71.4, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center };
        ToolTipService.SetToolTip(brand, "Aepstore Video Frame Interpolation");
        var brandHeader = new NavigationViewItemHeader { Content = brand, Margin = new Thickness(0, 0, 0, 8) };
        brandHeader.Template = (ControlTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="NavigationViewItemHeader">
                <ContentPresenter Content="{TemplateBinding Content}" HorizontalAlignment="Center" Margin="8,0" />
            </ControlTemplate>
            """);
        nav.MenuItems.Add(brandHeader);
        brandHeader.Visibility = nav.IsPaneOpen ? Visibility.Visible : Visibility.Collapsed;
        nav.RegisterPropertyChangedCallback(NavigationView.IsPaneOpenProperty, (_, _) => brandHeader.Visibility = nav.IsPaneOpen ? Visibility.Visible : Visibility.Collapsed);
        foreach (var (key, title, symbol) in new[] { ("interpolation", L.T("Интерполяция"), Symbol.Video), ("dlss", L.T("DLSS · улучшение"), Symbol.Favorite), ("queue", L.T("Очередь"), Symbol.List), ("export", L.T("Экспорт"), Symbol.Save), ("steps", L.T("По шагам"), Symbol.Repair), ("models", L.T("Модели"), Symbol.Library), ("preview", L.T("Просмотр"), Symbol.Pictures), ("settings", L.T("Настройки"), Symbol.Setting), ("log", L.T("Журнал"), Symbol.Document) })
            nav.MenuItems.Add(new NavigationViewItem { Content = title, Tag = key, Icon = new SymbolIcon(symbol) });
        nav.Content = body;
        nav.SelectionChanged += (_, e) => { if (e.SelectedItem is NavigationViewItem item) Navigate(item.Tag.ToString()!); };
        root.Children.Add(nav);
        var footer = new StackPanel { Spacing = 7, Margin = new Thickness(20, 8, 20, 10) };
        footer.Children.Add(progress);
        var bottom = new Grid(); bottom.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) }); bottom.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        status.TextWrapping = TextWrapping.Wrap; status.VerticalAlignment = VerticalAlignment.Center; bottom.Children.Add(status);
        var buttons = Row(RunButton(L.T("Начать"), () => currentPage == "queue" ? RunQueue() : Start(currentPage == "dlss")), pauseButton, cancelButton); Grid.SetColumn(buttons, 1); bottom.Children.Add(buttons); footer.Children.Add(bottom);
        Grid.SetRow(footer, 1); root.Children.Add(footer);
        ConfigureWindowChrome();
        cancelButton.Click += async (_, _) => { stopQueue = true; await Safe(backend.Cancel); };
        pauseButton.Click += async (_, _) => { paused = !paused; await backend.Pause(paused); pauseButton.Content = paused ? L.T("Продолжить") : L.T("Пауза"); };
        backend.Event += e => { if (DispatcherQueue.HasThreadAccess) OnEvent(e); else DispatcherQueue.TryEnqueue(() => OnEvent(e)); };
        root.AllowDrop = true;
        root.DragOver += (_, e) => { if (e.DataView.Contains(StandardDataFormats.StorageItems)) e.AcceptedOperation = DataPackageOperation.Copy; };
        root.Drop += async (_, e) => await Safe(async () =>
        {
            if (queueRunning || backend.Running) return;
            var items = await e.DataView.GetStorageItemsAsync();
            if (items.Count == 0) return;
            await SetInput(items[0].Path);
            if (items.Count > 1) { foreach (var item in items) { await SetInput(item.Path); await AddQueue(); } Navigate("queue"); }
        });
        Closed += (_, _) => { backend.Kill(); SaveState(); };
        factor.SelectionChanged += (_, _) => UpdateFps(); speed.SelectionChanged += (_, _) => UpdateFps(); fps.TextChanged += (_, _) => UpdateFps();
        ai.SelectionChanged += (_, _) => { UpdateModels(); UpdateFormat(); };
        encoder.SelectionChanged += (_, _) => UpdateEncoder();
        format.SelectionChanged += (_, _) => UpdateFormat();
        input.LostFocus += async (_, _) => { if (!restoring && (File.Exists(input.Text) || Directory.Exists(input.Text))) await Safe(() => SetInput(input.Text)); };
        BuildPages();
        SyncDlssPaths();
        input.RegisterPropertyChangedCallback(TextBox.TextProperty, (_, _) => SyncDlssPaths());
        output.RegisterPropertyChangedCallback(TextBox.TextProperty, (_, _) => SyncDlssPaths());
        ApplyControlStyle(footer);
        bool initialized = false;
        root.Loaded += async (_, _) => { if (initialized) return; initialized = true; await Safe(async () => { nav.SelectedItem = nav.MenuItems.OfType<NavigationViewItem>().First(); await Initialize(); if (ConfigText("checkUpdates", "True") == "True") _ = CheckUpdates(true); }); };
    }

    static TextBlock Text(string value, double size = 14) => new() { Text = value, FontSize = size, TextWrapping = TextWrapping.Wrap };
    static ComboBox Combo(string header, params string[] values)
    {
        var c = new ComboBox { Header = header, HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 160 };
        foreach (string v in values) c.Items.Add(v); if (values.Length > 0) c.SelectedIndex = 0; return c;
    }
    static StackPanel Stack(params UIElement[] elements) { var s = new StackPanel { Spacing = 10 }; foreach (var e in elements) s.Children.Add(e); return s; }
    static Grid Row(params UIElement[] elements)
    {
        var g = new Grid { ColumnSpacing = 12 };
        for (int i = 0; i < elements.Length; i++) { g.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) }); Grid.SetColumn((FrameworkElement)elements[i], i); g.Children.Add(elements[i]); }
        return g;
    }
    static Border Card(string title, string subtitle, params UIElement[] elements)
    {
        var heading = Text(title, 18);
        heading.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        var stack = Stack(heading);
        stack.Spacing = 14;
        if (subtitle.Length > 0) { var t = Text(subtitle); t.Opacity = .65; stack.Children.Add(t); }
        foreach (var e in elements) stack.Children.Add(e);
        return new Border { Child = stack, Padding = new Thickness(20), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(ColorHelper.FromArgb(255, 62, 64, 67)), Background = new SolidColorBrush(ColorHelper.FromArgb(255, 46, 48, 51)) };
    }
    UIElement Page(string title, string description, params UIElement[] content)
    {
        var stack = Stack(Text(title, 28), Text(description)); stack.Spacing = 16; stack.Margin = new Thickness(24, 20, 24, 24); stack.MaxWidth = 1100; stack.HorizontalAlignment = HorizontalAlignment.Stretch;
        foreach (var c in content) stack.Children.Add(c);
        return new ScrollViewer { Content = stack, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }
    Button Button(string title, Func<Task> action, bool primary = false)
    {
        var b = new Button { Content = title, HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(14, 7, 14, 7), FontSize = 14, MinHeight = 36 };
        if (primary)
        {
            b.Resources["AccentButtonBackground"] = new SolidColorBrush(ColorHelper.FromArgb(255, 0, 158, 165));
            b.Resources["AccentButtonBackgroundPointerOver"] = new SolidColorBrush(ColorHelper.FromArgb(255, 0, 176, 184));
            b.Resources["AccentButtonBackgroundPressed"] = new SolidColorBrush(ColorHelper.FromArgb(255, 0, 135, 141));
            b.Resources["AccentButtonForeground"] = new SolidColorBrush(Colors.White);
            b.Resources["AccentButtonForegroundPointerOver"] = new SolidColorBrush(Colors.White);
            b.Resources["AccentButtonForegroundPressed"] = new SolidColorBrush(Colors.White);
            b.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
            b.CornerRadius = new CornerRadius(6);
        }
        b.Click += async (_, _) => await Safe(action); return b;
    }
    Button RunButton(string title, Func<Task> action) { var b = Button(title, action, true); runButtons.Add(b); return b; }
    void SyncDlssPaths()
    {
        nrInputPath.Text = input.Text;
        nrOutputPath.Text = output.Text;
    }
    void Navigate(string key)
    {
        SyncDlssPaths();
        currentPage = key;
        if (pages.TryGetValue(key, out var page)) { ApplyControlStyle(page); body.Content = page; }
        var item = nav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(i => i.Tag.ToString() == key);
        if (item != null && !ReferenceEquals(nav.SelectedItem, item)) nav.SelectedItem = item;
    }
    async Task Safe(Func<Task> action)
    {
        try { await action(); }
        catch (Exception e) { Log(e.ToString()); status.Text = e.Message; await new ContentDialog { XamlRoot = root.XamlRoot, Title = L.T("Не удалось выполнить действие"), Content = new ScrollViewer { Content = Text(e.Message), MaxHeight = 350 }, CloseButtonText = L.T("Понятно") }.ShowAsync(); }
    }
    void Log(string line)
    {
        string text = $"[{DateTime.Now:HH:mm:ss}] {line}\n";
        log.Text = (log.Text.Length > 100000 ? log.Text[^75000..] : log.Text) + text;
        File.AppendAllText(Path.Combine(Locations.Data, "session.log"), text);
    }
    async Task<string?> Pick(bool folder = false, bool save = false)
    {
        nint hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        if (folder) { var p = new FolderPicker(); p.FileTypeFilter.Add("*"); WinRT.Interop.InitializeWithWindow.Initialize(p, hwnd); return (await p.PickSingleFolderAsync())?.Path; }
        if (save) { var p = new FileSavePicker { SuggestedFileName = "flowframes-queue" }; p.FileTypeChoices.Add("JSON", new List<string> { ".json" }); WinRT.Interop.InitializeWithWindow.Initialize(p, hwnd); return (await p.PickSaveFileAsync())?.Path; }
        var picker = new FileOpenPicker(); picker.FileTypeFilter.Add("*"); WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd); return (await picker.PickSingleFileAsync())?.Path;
    }
    void BuildPages()
    {
        pages["interpolation"] = Page(L.T("Интерполяция"), L.T("Интерполяция видео в AVFI. Выберите исходник, модель и множитель FPS."),
            Card(L.T("01   Исходник"), L.T("Можно перетащить несколько файлов — они попадут в очередь."), input, Row(Button(L.T("Выбрать видео"), async () => { if (await Pick() is { } p) await SetInput(p); }), Button(L.T("Папка с кадрами"), async () => { if (await Pick(true) is { } p) await SetInput(p); })), mediaInfo),
            Card(L.T("02   Интерполяция"), L.T("NCNN работает с Vulkan. CUDA требует установленного Python/PyTorch и NVIDIA."), Row(ai, model), Row(factor, speed), Row(fps, fpsResult)),
            Card(L.T("03   Результат"), L.T("Параметры кодирования находятся в разделе «Экспорт»."), output, Button(L.T("Выбрать папку результата"), async () => { if (await Pick(true) is { } p) output.Text = p; }), Row(RunButton(L.T("Начать обработку"), () => Start(false)), Button(L.T("Добавить в очередь"), AddQueue))),
            Card(L.T("Фрагмент видео"), L.T("Выберите начало и конец нужного фрагмента."), trim, Row(trimStart, trimEnd)));
        pages["export"] = Page(L.T("Экспорт"), L.T("Эти параметры сохраняются в каждом задании очереди."), Card(L.T("Формат результата"), L.T("Кодеки и цветовые форматы берутся из исходного движка."), Row(format, encoder), Row(quality, pixel), customQuality), BuildExportSettings());
        queueView.ItemsSource = queue;
        pages["queue"] = Page(L.T("Очередь обработки"), L.T("Задания выполняются последовательно. Настройки каждого задания зафиксированы при добавлении."),
            Card(L.T("Задания"), L.T("После перезапуска незавершённые задания ждут ручного запуска."), queueView,
                Row(RunButton(L.T("Запустить очередь"), RunQueue), Button(L.T("Убрать из очереди"), () => { if (queueView.SelectedItem is QueueItem q && q != activeItem) queue.Remove(q); SaveState(); return Task.CompletedTask; })),
                Row(Button(L.T("Выше"), () => MoveQueue(-1)), Button(L.T("Ниже"), () => MoveQueue(1)), Button(L.T("Открыть результат"), () => { if (queueView.SelectedItem is QueueItem q) Locations.Open(q.Output); return Task.CompletedTask; })),
                Row(Button(L.T("Сохранить очередь…"), async () => { if (await Pick(save: true) is { } p) await File.WriteAllTextAsync(p, JsonSerializer.Serialize(queue)); }), Button(L.T("Загрузить очередь…"), async () => { if (await Pick() is { } p) { var entries = JsonSerializer.Deserialize<List<QueueItem>>(await File.ReadAllTextAsync(p)) ?? new(); foreach (var q in entries) { q.State = L.T("Ожидает"); queue.Add(q); } SaveState(); } }))), BuildCompletion());
        pages["steps"] = Page(L.T("Обработка по шагам"), L.T("Для ручного редактирования кадров между этапами. Используются исходник и параметры раздела «Интерполяция»."),
            Card(L.T("Отдельные этапы"), L.T("Для пошаговой работы временные кадры сохраняются."),
                RunButton(L.T("1. Извлечь и подготовить кадры"), () => Start(false, "Extract Frames")),
                RunButton(L.T("2. Выполнить интерполяцию"), () => Start(false, "Run Interpolation")),
                RunButton(L.T("3. Экспортировать результат"), () => Start(false, "Export")),
                Button(L.T("4. Очистить временные кадры…"), CleanupFrames),
                Button(L.T("Открыть временные файлы"), () => { Locations.Open(ConfigText("tempDirCustom", Path.Combine(Locations.Root, "Temp"))); return Task.CompletedTask; })));
        pages["models"] = Page(L.T("Модели и компоненты"), L.T("Каталог моделей AVFI. Выбранная модель загружается также автоматически перед обработкой."),
            Card(L.T("Управление моделями"), L.T("Выберите движок и модель на странице интерполяции, затем загрузите их здесь."),
                RunButton(L.T("Загрузить выбранную модель"), async () => { await RunJob(new JsonObject { ["action"] = "download", ["ai"] = Selected(ai), ["model"] = ModelDir(), ["config"] = config.DeepClone() }, false); }),
                Button(L.T("Открыть папку компонентов"), () => { Locations.Open(Path.Combine(Locations.Root, "engine", "FlowframesData", "pkgs")); return Task.CompletedTask; }),
                Button(L.T("Обновить каталог"), Initialize)), Card(L.T("GMFSS_union и VFSS"), "NVIDIA CUDA", externalModelNote), modelStatus,
            Card("DepthMap", "Depth Anything V2 Small · AMD / NVIDIA / CPU", RunButton(L.T("Установить DepthMap"), () => RunJob(new JsonObject { ["action"] = "depth-install" }, false))),
            Card(L.T("О приложении"), "AVFI — Aepstore Video Frame Interpolation", Text(L.T("RIFE · GMFSS_union · VFSS · DLSS NR/FG. Лицензии компонентов входят в комплект.")), Button(L.T("Открыть описание сборки"), () => { Locations.Open(Path.Combine(Locations.Root, "WINUI.ru.md")); return Task.CompletedTask; })));
        pages["preview"] = Page(L.T("Просмотр результата"), L.T("Откройте итоговое видео или изображение сравнения после NR."),
            Card(L.T("Последний результат"), "", player, preview, Row(Button(L.T("Исходник"), () => Play(input.Text)), Button(L.T("Результат"), () => Play(lastOutput)), Button(L.T("Открыть отдельно"), () => { Locations.Open(lastOutput); return Task.CompletedTask; }), Button(L.T("Папка"), () => { Locations.Open(Path.GetDirectoryName(lastOutput) ?? Locations.Root); return Task.CompletedTask; })),
                Button(L.T("Открыть отчёт обработки"), () => { string p = Path.ChangeExtension(lastOutput, ".flowframes.json"); if (!File.Exists(p)) throw new FileNotFoundException(L.T("Для этого результата нет NR-отчёта.")); Locations.Open(p); return Task.CompletedTask; })));
        pages["log"] = Page(L.T("Журнал"), L.T("Ошибки и сообщения движка. Полный журнал сохраняется рядом с приложением."), log,
            Row(Button(L.T("Очистить экран"), () => { log.Text = ""; return Task.CompletedTask; }), Button(L.T("Открыть полный журнал"), () => { Locations.Open(Path.Combine(Locations.Data, "session.log")); return Task.CompletedTask; })));
        pages["settings"] = BuildSettings(); pages["dlss"] = BuildDlss();
    }
    readonly TextBlock modelStatus = Text(L.T("Загружаем каталог…"));
    readonly TextBlock externalModelNote = Text(L.T("GMFSS_union и VFSS: сначала выберите вариант на странице интерполяции, затем нажмите загрузку. Будут установлены Python/CUDA и веса (Интернет, около 15 ГБ). Доступна полная обработка и очередь, RGB 8 бит; HDR, Alpha, Realtime и пошаговый режим пока не поддерживаются. При замедлении звук не переносится."));
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    static string Selected(ComboBox c) => c.SelectedItem?.ToString() ?? "";
    string ModelDir() => (model.SelectedItem as ModelChoice)?.Dir ?? "";
    record ModelChoice(string Name, string Dir) { public override string ToString() => Name; }
    async Task Initialize()
    {
        if (backend.Running) return;
        await backend.Run(new JsonObject { ["action"] = "catalog" });
        if (catalog["ais"] is JsonArray engines)
        {
            foreach (var (id, variants) in new[] { ("GMFSS_union", new[] { "prototype_vanillagan", "prototype_wgan" }), ("VFSS", new[] { "anime", "real" }) })
            {
                var models = new JsonArray();
                foreach (var variant in variants) models.Add(new JsonObject { ["Name"] = variant, ["Dir"] = variant });
                engines.Add(new JsonObject { ["id"] = id, ["name"] = id, ["package"] = L.T("NVIDIA CUDA · компоненты устанавливаются кнопкой загрузки модели"), ["models"] = models });
            }
        }
        if (catalog["ais"] is JsonArray ais)
        {
            string old = Selected(ai); ai.Items.Clear();
            foreach (var item in ais) ai.Items.Add(item!["id"]!.ToString());
            ai.SelectedItem = ai.Items.Contains(old) ? old : "RIFE_NCNN";
            modelStatus.Text = string.Join("\n\n", ais.Select(a => L.I($"{a!["name"]} · {(a["models"] as JsonArray)?.Count ?? 0} моделей\n{a["package"]}")));
        }
        if (catalog["encoders"] is JsonArray enc) { encoder.Items.Clear(); foreach (var e in enc) encoder.Items.Add(e!.ToString()); encoder.SelectedItem = "X264"; }
        if (catalog["pixels"] is JsonArray px) { pixel.Items.Clear(); foreach (var e in px) pixel.Items.Add(e!.ToString()); pixel.SelectedItem = "Yuv420P"; }
        UpdateModels(); UpdateFormat(); UpdateEncoder(); RestoreUi(); status.Text = L.T("Готов к работе");
    }
    void UpdateModels()
    {
        var selected = (catalog["ais"] as JsonArray)?.FirstOrDefault(a => a?["id"]?.ToString() == Selected(ai));
        model.Items.Clear(); if (selected?["models"] is not JsonArray models) return;
        foreach (var m in models) model.Items.Add(new ModelChoice(m!["Name"]!.ToString() + (m["SupportsAlpha"]?.GetValue<bool>() == true ? " · Alpha" : ""), m["Dir"]!.ToString()));
        model.SelectedIndex = Math.Max(0, models.ToList().FindIndex(m => m?["IsDefault"]?.GetValue<bool>() == true));
    }
    void UpdateFormat()
    {
        string previous = Selected(encoder);
        if (catalog["formatEncoders"]?[Selected(format)] is JsonArray available) { encoder.Items.Clear(); foreach (var item in available) encoder.Items.Add(item!.ToString()); encoder.SelectedItem = encoder.Items.Contains(previous) ? previous : encoder.Items.Cast<string>().FirstOrDefault(); }
        string? preferred = Selected(format) switch { "Webm" => "VpxVp9", "Gif" => "Gif", "Images" => "Png", "Mov" => "ProResKs", _ => null };
        if (preferred != null && encoder.Items.Contains(preferred)) encoder.SelectedItem = preferred;
        if (Selected(ai) is "GMFSS_union" or "VFSS")
        {
            var supported = new[] { "X264", "X265", "SvtAv1", "Nvenc264", "Nvenc265", "NvencAv1", "VpxVp9", "Png" };
            string chosen = Selected(encoder);
            foreach (var item in encoder.Items.Cast<object>().Where(x => !supported.Contains(x.ToString())).ToList()) encoder.Items.Remove(item);
            encoder.SelectedItem = encoder.Items.Contains(chosen) ? chosen : encoder.Items.FirstOrDefault();
        }
    }
    void UpdateEncoder()
    {
        if (catalog["encoderInfo"]?[Selected(encoder)] is not JsonObject info) return;
        pixel.Items.Clear(); quality.Items.Clear();
        foreach (var p in info["pixels"]!.AsArray()) pixel.Items.Add(p!.ToString());
        foreach (var q in info["qualities"]!.AsArray()) quality.Items.Add(q!.ToString());
        pixel.SelectedIndex = pixel.Items.Count > 0 ? 0 : -1; quality.SelectedIndex = quality.Items.Count > 0 ? Math.Min(2, quality.Items.Count - 1) : -1;
    }
    static double Rate(string value) { var parts = value.Split('/'); return double.Parse(parts[0], CultureInfo.InvariantCulture) / (parts.Length == 2 ? double.Parse(parts[1], CultureInfo.InvariantCulture) : 1); }
    int Factor => new[] { 2, 4, 8, 12 }[Math.Max(0, factor.SelectedIndex)];
    int Speed => new[] { 1, 2, 4, 8, 12 }[Math.Max(0, speed.SelectedIndex)];
    void UpdateFps() { try { double value = Rate(fps.Text); fpsResult.Text = $"{value:0.###} → {value * Factor / Speed:0.###} FPS"; } catch { fpsResult.Text = L.T("Укажите корректный FPS"); } }
    async Task SetInput(string path)
    {
        restoring = true; input.Text = path; restoring = false;
        if (output.Text.Length == 0) output.Text = Path.Combine(Directory.Exists(path) ? path : Path.GetDirectoryName(path)!, "AVFI-output");
        fps.IsReadOnly = !Directory.Exists(path);
        if (ConfigText("clearLogOnInput", "True") == "True") log.Text = "";
        if (Directory.Exists(path)) { mediaInfo.Text = L.T("Последовательность изображений. Укажите её исходный FPS."); return; }
        string result = await Backend.Capture(Locations.Ffprobe, "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=width,height,avg_frame_rate,r_frame_rate:format=duration", "-of", "json", path);
        var data = JsonNode.Parse(result)!; var stream = data["streams"]![0]!;
        string rate = stream["avg_frame_rate"]!.ToString(); if (rate == "0/0") rate = stream["r_frame_rate"]!.ToString();
        fps.Text = rate; UpdateFps();
        double duration = Rate(data["format"]?["duration"]?.ToString() ?? "0"); trimEnd.Text = TimeSpan.FromSeconds(duration).ToString(@"hh\:mm\:ss");
        mediaInfo.Text = $"{stream["width"]} × {stream["height"]}   ·   {Rate(rate):0.###} FPS   ·   {TimeSpan.FromSeconds(duration):hh\\:mm\\:ss}";
    }
    JsonObject MakeJob(bool dlss, string action = "run")
    {
        if (!File.Exists(input.Text) && !Directory.Exists(input.Text)) throw new IOException(L.T("Выберите существующее видео или папку с кадрами."));
        if (string.IsNullOrWhiteSpace(output.Text)) throw new IOException(L.T("Укажите папку результата."));
        Directory.CreateDirectory(output.Text);
        if (!double.IsFinite(Rate(fps.Text)) || Rate(fps.Text) <= 0) throw new IOException(L.T("Укажите положительный FPS."));
        if (dlss) return MakeDlssJob();
        if (ModelDir().Length == 0) throw new IOException(L.T("Выберите модель интерполяции."));
        if (Selected(ai) is "GMFSS_union" or "VFSS")
        {
            if (action != "run" || Selected(format) == "Realtime") throw new IOException(L.T("Для GMFSS/VFSS используйте полную обработку видео. Пошаговый и Realtime-режимы пока недоступны."));
        }
        if (trim.IsOn && (!TimeSpan.TryParse(trimStart.Text, out var start) || !TimeSpan.TryParse(trimEnd.Text, out var end) || start < TimeSpan.Zero || end <= start)) throw new IOException(L.T("Конец фрагмента должен быть позже начала."));
        var snapshot = config.DeepClone().AsObject();
        if (action != "run") { snapshot["keepTempFolder"] = "True"; snapshot["autoEncMode"] = "0"; }
        return new JsonObject { ["action"] = Selected(format) == "Realtime" && action == "run" ? "realtime" : action, ["input"] = input.Text, ["output_dir"] = output.Text,
            ["ai"] = Selected(ai), ["model"] = ModelDir(), ["fps"] = fps.Text, ["factor"] = Factor, ["speed"] = Speed,
            ["trim"] = trim.IsOn, ["trim_start"] = trimStart.Text, ["trim_end"] = trimEnd.Text,
            ["export"] = new JsonObject { ["Format"] = Selected(format), ["Encoder"] = Selected(encoder), ["PixelFormat"] = Selected(pixel), ["Quality"] = Selected(quality), ["CustomQuality"] = customQuality.Text }, ["config"] = snapshot };
    }
    async Task Start(bool dlss, string action = "run") { if (queueRunning || backend.Running) return; await RunJob(MakeJob(dlss, action), dlss); }
    Task AddQueue() { var dlss = currentPage == "dlss"; queue.Add(new QueueItem { Job = MakeJob(dlss), Dlss = dlss }); SaveState(); status.Text = L.I($"В очереди: {queue.Count}"); return Task.CompletedTask; }
    Task MoveQueue(int delta) { if (queueRunning) return Task.CompletedTask; int from = queueView.SelectedIndex, to = from + delta; if (from >= 0 && to >= 0 && to < queue.Count) queue.Move(from, to); SaveState(); return Task.CompletedTask; }
    async Task RunQueue()
    {
        if (queueRunning || backend.Running) return;
        queueRunning = true; stopQueue = false;
        try { foreach (var item in queue.ToList().Where(q => q.State != L.T("Готово"))) { if (stopQueue) break; activeItem = item; item.State = L.T("Обработка"); RefreshQueue(); await RunJob(item.Job, item.Dlss); if (item.State == L.T("Обработка")) item.State = L.T("Ошибка"); RefreshQueue(); SaveState(); } }
        finally { activeItem = null; queueRunning = false; }
        if (!stopQueue && queue.Count > 0 && queue.All(q => q.State == L.T("Готово"))) await CompleteQueue();
    }
    void RefreshQueue() { queueView.ItemsSource = null; queueView.ItemsSource = queue; }
    async Task RunJob(JsonObject job, bool dlss)
    {
        foreach (var b in runButtons) b.IsEnabled = false;
        cancelButton.IsEnabled = true; pauseButton.IsEnabled = !dlss && job["action"]?.ToString() != "download"; progress.IsIndeterminate = true; paused = false;
        bool terminal = false;
        void Observe(JsonObject e) { if (new[] { "complete", "cancelled", "error" }.Contains(e["type"]?.ToString())) terminal = true; }
        backend.Event += Observe;
        try { await backend.Run(job, dlss); if (!terminal) { status.Text = L.T("Движок не подтвердил завершение. Проверьте журнал."); if (activeItem != null) activeItem.State = L.T("Ошибка"); } }
        finally { backend.Event -= Observe; progress.IsIndeterminate = false; cancelButton.IsEnabled = pauseButton.IsEnabled = false; foreach (var b in runButtons) b.IsEnabled = true; SaveState(); }
    }
    void OnEvent(JsonObject e)
    {
        string kind = e["type"]?.ToString() ?? "";
        if (kind == "temp") { inspectedTemp = e["path"]!.ToString(); return; }
        if (kind == "catalog") { catalog = e; return; }
        if (kind == "log") { Log(e["message"]?.ToString() ?? ""); return; }
        if (kind == "progress") { progress.IsIndeterminate = false; progress.Value = Math.Clamp(e["value"]?.GetValue<double>() ?? 0, 0, 1) * 100; }
        if (e["message"] is { } message) status.Text = message.ToString();
        if (kind is "error" or "warning") { Log(e["message"]?.ToString() ?? e.ToJsonString()); if (kind == "error" && activeItem != null) activeItem.State = L.T("Ошибка"); }
        if (kind == "cancelled") { status.Text = L.T("Обработка отменена"); if (activeItem != null) activeItem.State = L.T("Отменено"); }
        if (kind == "complete")
        {
            if (string.IsNullOrEmpty(e["output_path"]?.ToString())) { status.Text = e["message"]?.ToString() ?? L.T("Готово"); progress.Value = 100; return; }
            lastOutput = e["output_path"]!.ToString();
            status.Text = L.T("Готово · ") + lastOutput; progress.Value = 100;
            if (activeItem != null) { activeItem.State = L.T("Готово"); activeItem.Output = lastOutput; }
            string comparison = Path.ChangeExtension(lastOutput, ".comparison.png");
            if (File.Exists(comparison)) preview.Source = new BitmapImage(new Uri(comparison));
            if (e["warnings"] is JsonArray warnings && warnings.Count > 0) { status.Text = L.T("Готово с замечаниями — смотрите журнал"); Log(string.Join("\n", warnings.Select(w => w!.ToString()))); }
            Log(L.T("Результат: ") + lastOutput);
        }
    }
    void LoadState()
    {
        try
        {
            string p = Path.Combine(Locations.Data, "settings.json");
            if (File.Exists(p)) foreach (var item in JsonNode.Parse(File.ReadAllText(p))!.AsObject()) config[item.Key] = item.Value?.DeepClone();
            string q = Path.Combine(Locations.Data, "queue.json");
            if (File.Exists(q)) foreach (var item in JsonSerializer.Deserialize<List<QueueItem>>(File.ReadAllText(q)) ?? new()) { item.State = L.T(item.State); if (item.State == L.T("Обработка")) item.State = L.T("Ожидает"); queue.Add(item); }
        }
        catch { }
        if (config["tempFolderLoc"] == null) config["tempFolderLoc"] = "4";
        if (config["tempDirCustom"] == null) config["tempDirCustom"] = Path.Combine(Locations.Root, "Temp");
        Directory.CreateDirectory(ConfigText("tempDirCustom", Path.Combine(Locations.Root, "Temp")));
    }
    void SaveState()
    {
        File.WriteAllText(Path.Combine(Locations.Data, "settings.json"), config.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.WriteAllText(Path.Combine(Locations.Data, "queue.json"), JsonSerializer.Serialize(queue));
        SaveUi();
    }

    readonly MediaPlayerElement player = new() { AreTransportControlsEnabled = true, AutoPlay = false, Height = 360 };
    string inspectedTemp = "";
    async Task CleanupFrames()
    {
        if (backend.Running || queueRunning) throw new InvalidOperationException(L.T("Сначала завершите обработку."));
        var job = MakeJob(false, "inspect"); inspectedTemp = "";
        await backend.Run(job);
        if (inspectedTemp.Length == 0) throw new IOException(L.T("Движок не вернул путь временной папки."));
        var dialog = new ContentDialog { XamlRoot = root.XamlRoot, Title = L.T("Удалить временные кадры?"), Content = inspectedTemp, PrimaryButtonText = L.T("Удалить"), CloseButtonText = L.T("Отмена"), DefaultButton = ContentDialogButton.Close };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        job["action"] = "Cleanup"; job["cleanup_path"] = Path.GetFullPath(inspectedTemp);
        await RunJob(job, false);
    }
    async Task Play(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException(L.T("Выберите видео или дождитесь завершения обработки."));
        var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
        player.Source = Windows.Media.Core.MediaSource.CreateFromStorageFile(file);
    }
    bool uiRestored;
    Dictionary<string, Control> UiControls => new() { ["input"] = input, ["output"] = output, ["fps"] = fps, ["ai"] = ai, ["factor"] = factor, ["speed"] = speed, ["format"] = format, ["encoder"] = encoder, ["quality"] = quality, ["pixel"] = pixel, ["customQuality"] = customQuality, ["trimStart"] = trimStart, ["trimEnd"] = trimEnd, ["trim"] = trim, ["dlssMode"] = dlssMode, ["nrStyle"] = nrStyle, ["nrPreset"] = nrPreset, ["nrScale"] = nrScale, ["nrMotion"] = nrMotion, ["nrPasses"] = nrPasses, ["nrAutoMask"] = nrAutoMask, ["nrTestStart"] = nrTestStart, ["intensity"] = intensity, ["tone"] = tone, ["structure"] = structure, ["skin"] = skin, ["dlssCodec"] = dlssCodec, ["dlssQuality"] = dlssQuality, ["aiGpu"] = aiGpu, ["videoGpu"] = videoGpu };
    void SaveUi()
    {
        if (!uiRestored) return;
        var values = new JsonObject { ["model"] = ModelDir(), ["lastOutput"] = lastOutput };
        foreach (var (key, control) in UiControls)
            values[key] = control switch { TextBox t => t.Text, ComboBox c => c.SelectedItem?.ToString(), Slider s => s.Value.ToString(CultureInfo.InvariantCulture), ToggleSwitch t => t.IsOn.ToString(), _ => "" };
        File.WriteAllText(Path.Combine(Locations.Data, "ui.json"), values.ToJsonString());
    }
    void RestoreUi()
    {
        if (uiRestored) return;
        uiRestored = true;
        string path = Path.Combine(Locations.Data, "ui.json");
        if (!File.Exists(path)) return;
        try
        {
            var values = JsonNode.Parse(File.ReadAllText(path))!;
            foreach (var (key, control) in UiControls)
            {
                string? value = values[key]?.ToString(); if (value == null) continue;
                if (control is TextBox t) t.Text = value;
                if (control is ComboBox c && c.Items.Contains(L.T(value))) c.SelectedItem = L.T(value);
                if (control is Slider s && double.TryParse(value, CultureInfo.InvariantCulture, out double d)) s.Value = d;
                if (control is ToggleSwitch toggle) toggle.IsOn = value == "True";
            }
            model.SelectedItem = model.Items.Cast<ModelChoice>().FirstOrDefault(m => m.Dir == values["model"]?.ToString()) ?? model.SelectedItem;
            lastOutput = values["lastOutput"]?.ToString() ?? "";
        }
        catch (Exception e) { Log(L.T("Не удалось загрузить параметры интерфейса: ") + e.Message); }
    }
}






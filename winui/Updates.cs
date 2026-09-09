using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
namespace Flowframes.WinUI;
internal sealed partial class MainWindow
{
    readonly TextBlock updateStatus = Text(L.T("Версия ") + Updates.Current.ToString(3));
    AvailableUpdate? availableUpdate;
    bool updating;
    UIElement BuildAppSettings()
    {
        var language = Combo(L.T("Язык интерфейса / Interface language"), L.T("Русский"), "English");
        language.SelectedIndex = L.Language == "en" ? 1 : 0;
        language.SelectionChanged += (_, _) => { config["language"] = language.SelectedIndex == 1 ? "en" : "ru"; SaveState(); };
        return Card(L.T("Приложение"), L.T("Смена языка применяется после перезапуска."), language,
            Button(L.T("Перезапустить приложение"), () => { if (backend.Running || queueRunning || updating) throw new IOException(L.T("Сначала завершите обработку.")); SaveState(); Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true }); Close(); return Task.CompletedTask; }),
            Toggle("checkUpdates", L.T("Проверять обновления при запуске"), true), updateStatus,
            Row(Button(L.T("Проверить обновления"), () => CheckUpdates(false)), Button(L.T("Установить обновление"), InstallUpdate)));
    }
    async Task CheckUpdates(bool automatic)
    {
        if (updating) return;
        try
        {
            updateStatus.Text = L.T("Проверяем обновления…");
            availableUpdate = await Updates.Check();
            updateStatus.Text = availableUpdate == null ? L.T("Установлена последняя версия") + " · " + Updates.Current.ToString(3) : L.T("Доступно обновление") + " " + availableUpdate.Version;
            if (automatic && availableUpdate != null) status.Text = updateStatus.Text + " · " + L.T("Откройте настройки");
        }
        catch (Exception e) { updateStatus.Text = L.T("Не удалось проверить обновления") + ": " + e.Message; if (!automatic) Log(updateStatus.Text); }
    }
    async Task InstallUpdate()
    {
        if (backend.Running || queueRunning || updating) throw new IOException(L.T("Сначала завершите обработку."));
        if (availableUpdate == null) await CheckUpdates(false);
        if (availableUpdate == null) return;
        updating = true; foreach (var button in runButtons) button.IsEnabled = false;
        try
        {
            string installer = await Updates.Download(availableUpdate, Locations.Root, new Progress<double>(value => updateStatus.Text = L.T("Загрузка обновления") + $" · {value:0}%"));
            SaveState();
            var start = new ProcessStartInfo(installer) { UseShellExecute = true };
            start.ArgumentList.Add("/SILENT"); start.ArgumentList.Add("/NORESTART"); start.ArgumentList.Add("/DIR=" + Locations.Root); start.ArgumentList.Add("/AVFIUPDATE=1");
            _ = Process.Start(start) ?? throw new IOException("Unable to start update installer.");
            Close();
        }
        finally { updating = false; foreach (var button in runButtons) button.IsEnabled = true; }
    }
}

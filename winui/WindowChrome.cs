using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Flowframes.WinUI;

internal sealed partial class MainWindow
{
    void ConfigureWindowChrome()
    {
        // WinUI owns the titlebar surface; Windows retains its real caption buttons.
        ExtendsContentIntoTitleBar = true;
        var caption = AppWindow.TitleBar;
        caption.ButtonBackgroundColor = Colors.Transparent;
        caption.ButtonInactiveBackgroundColor = Colors.Transparent;
        caption.ButtonForegroundColor = ColorHelper.FromArgb(255, 220, 220, 220);
        caption.ButtonInactiveForegroundColor = ColorHelper.FromArgb(255, 135, 135, 135);
        caption.ButtonHoverBackgroundColor = ColorHelper.FromArgb(255, 52, 52, 52);
        caption.ButtonHoverForegroundColor = Colors.White;
        caption.ButtonPressedBackgroundColor = ColorHelper.FromArgb(255, 42, 42, 42);
        caption.ButtonPressedForegroundColor = Colors.White;
        var frame = new Grid { Background = new SolidColorBrush(ColorHelper.FromArgb(255, 30, 30, 30)) };
        frame.RowDefinitions.Add(new() { Height = new GridLength(32) });
        frame.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        var titleBar = new Grid { Height = 32, Background = new SolidColorBrush(ColorHelper.FromArgb(255, 30, 30, 30)) };
        titleBar.Children.Add(new TextBlock { Text = "AVFI — Aepstore Video Frame Interpolation", FontSize = 12, Margin = new Thickness(16, 0, 145, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false });
        frame.Children.Add(titleBar);
        Grid.SetRow(root, 1); frame.Children.Add(root);
        Content = frame;
        SetTitleBar(titleBar);
    }
}

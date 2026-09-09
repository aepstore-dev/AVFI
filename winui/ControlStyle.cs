using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Flowframes.WinUI;

internal sealed partial class MainWindow
{
    // Style authored controls, never the internal buttons in WinUI templates.
    static void ApplyControlStyle(UIElement element)
    {
        if (element is Control control)
        {
            foreach (var key in new[] { "ToggleSwitchFillOn", "SliderTrackValueFill", "SliderThumbBackground" })
            {
                control.Resources[key] = new SolidColorBrush(ColorHelper.FromArgb(255, 0, 158, 165));
                control.Resources[key + "PointerOver"] = new SolidColorBrush(ColorHelper.FromArgb(255, 0, 176, 184));
                control.Resources[key + "Pressed"] = new SolidColorBrush(ColorHelper.FromArgb(255, 0, 135, 141));
            }
            if (control is Microsoft.UI.Xaml.Controls.Button or TextBox or ComboBox)
            {
                control.CornerRadius = new CornerRadius(6);
                control.MinHeight = 36;
                control.FontSize = 14;
                control.Padding = control is ComboBox ? new Thickness(12, 7, 32, 7) : new Thickness(12, 7, 12, 7);
            }
            if (control is ToggleSwitch) control.FontSize = 14;
        }
        switch (element)
        {
            case Panel panel:
                foreach (var child in panel.Children) ApplyControlStyle(child);
                break;
            case Border border when border.Child != null: ApplyControlStyle(border.Child); break;
            case ScrollViewer scroll when scroll.Content is UIElement child: ApplyControlStyle(child); break;
            case Expander expander when expander.Content is UIElement child: ApplyControlStyle(child); break;
        }
    }
}

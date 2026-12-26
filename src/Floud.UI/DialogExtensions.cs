using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Floud.UI;

public static class DialogExtensions
{
    /// <summary>
    /// Ensures pressing Escape always dismisses a <see cref="ContentDialog"/>, including
    /// when it is opened from a <see cref="MenuFlyout"/> or contains no focusable input.
    /// </summary>
    public static ContentDialog EnableEscapeClose(this ContentDialog dialog)
    {
        dialog.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        var esc = new KeyboardAccelerator { Key = VirtualKey.Escape };
        esc.Invoked += (_, args) =>
        {
            args.Handled = true;
            dialog.Hide();
        };
        dialog.KeyboardAccelerators.Add(esc);
        dialog.Opened += (_, _) =>
        {
            if (dialog.XamlRoot is not null &&
                (FocusManager.GetFocusedElement(dialog.XamlRoot) is not DependencyObject focused ||
                 !IsDescendantOf(focused, dialog)))
            {
                dialog.Focus(FocusState.Programmatic);
            }
        };
        return dialog;
    }

    private static bool IsDescendantOf(DependencyObject element, DependencyObject ancestor)
    {
        DependencyObject? current = element;
        while (current is not null)
        {
            if (ReferenceEquals(current, ancestor))
                return true;
            current = VisualTreeHelper.GetParent(current);
        }
        return false;
    }
}

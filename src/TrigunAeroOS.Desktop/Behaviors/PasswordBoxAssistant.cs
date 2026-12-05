using System.Windows;
using System.Windows.Controls;

namespace TrigunAeroOS.Desktop.Behaviors;

/// <summary>
/// Lets a view model receive a PasswordBox's text without code-behind. WPF does not make
/// <see cref="PasswordBox.Password"/> bindable on purpose; this only copies the value one way,
/// from the box to the view model, and the view model clears it after each attempt.
/// </summary>
public static class PasswordBoxAssistant
{
    public static readonly DependencyProperty BoundPasswordProperty = DependencyProperty.RegisterAttached(
        "BoundPassword",
        typeof(string),
        typeof(PasswordBoxAssistant),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnBoundPasswordChanged));

    private static readonly DependencyProperty IsAttachedProperty = DependencyProperty.RegisterAttached(
        "IsAttached", typeof(bool), typeof(PasswordBoxAssistant), new PropertyMetadata(false));

    public static string GetBoundPassword(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (string)element.GetValue(BoundPasswordProperty);
    }

    public static void SetBoundPassword(DependencyObject element, string value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(BoundPasswordProperty, value);
    }

    private static void OnBoundPasswordChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not PasswordBox box)
        {
            return;
        }

        if (!(bool)box.GetValue(IsAttachedProperty))
        {
            box.SetValue(IsAttachedProperty, true);
            box.PasswordChanged += (_, _) => SetBoundPassword(box, box.Password);
        }

        // Only the view model's "clear" (empty string) flows back into the box.
        if (string.IsNullOrEmpty(e.NewValue as string) && box.Password.Length > 0)
        {
            box.Clear();
        }
    }
}

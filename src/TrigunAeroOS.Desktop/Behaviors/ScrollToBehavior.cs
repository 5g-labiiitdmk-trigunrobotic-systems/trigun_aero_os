using System.Windows;
using System.Windows.Controls.Primitives;

namespace TrigunAeroOS.Desktop.Behaviors;

/// <summary>
/// Lets a button bring another element into view when clicked (the Settings page's section
/// list). Usage: <c>b:ScrollTo.Target="{Binding ElementName=AppearanceSection}"</c>.
/// </summary>
public static class ScrollTo
{
    public static readonly DependencyProperty TargetProperty = DependencyProperty.RegisterAttached(
        "Target", typeof(FrameworkElement), typeof(ScrollTo), new PropertyMetadata(null, OnTargetChanged));

    public static FrameworkElement? GetTarget(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (FrameworkElement?)element.GetValue(TargetProperty);
    }

    public static void SetTarget(DependencyObject element, FrameworkElement? value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(TargetProperty, value);
    }

    private static void OnTargetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ButtonBase button)
        {
            button.Click -= OnClick;
            if (e.NewValue is not null)
            {
                button.Click += OnClick;
            }
        }
    }

    private static void OnClick(object sender, RoutedEventArgs e)
    {
        if (GetTarget((DependencyObject)sender) is { } target)
        {
            // Align the section's top with the top of the scroll area rather than just "somewhere visible".
            target.BringIntoView(new Rect(0, 0, target.ActualWidth, Math.Max(target.ActualHeight, 2000)));
        }
    }
}

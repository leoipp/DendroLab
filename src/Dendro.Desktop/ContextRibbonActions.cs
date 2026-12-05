using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dendro.Desktop;

internal interface IContextRibbonActions
{
    bool UseRibbonActions { get; }
    string RibbonTabHeader { get; }
    void AttachRibbonActions(Panel target);
    void DetachRibbonActions();
}

internal static class ContextRibbonActions
{
    public static Button Action(MainWindow owner, string label, CommandIconKind icon, Action click)
    {
        var button = Ui.Button(label, click);
        button.Content = label;
        button.Tag = icon;
        if (owner.TryFindResource("RibbonCommand") is Style style) button.Style = style;
        button.MinWidth = 94;
        button.MinHeight = 64;
        button.Padding = new Thickness(8, 4, 8, 4);
        button.Margin = new Thickness(3);
        button.HorizontalAlignment = HorizontalAlignment.Center;
        button.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        ToolTipService.SetShowOnDisabled(button, true);
        return button;
    }

    public static StackPanel Group(MainWindow owner, string label, params UIElement[] actions)
    {
        var group = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 2, 0) };
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var action in actions) buttons.Children.Add(action);
        group.Children.Add(buttons);
        var caption = new TextBlock { Text = label };
        if (owner.TryFindResource("RibbonGroupLabel") is Style style) caption.Style = style;
        group.Children.Add(caption);
        return group;
    }

    public static Border Separator() => new()
    {
        Width = 1,
        Height = 78,
        Margin = new Thickness(6, 3, 6, 0),
        Background = new SolidColorBrush(Color.FromRgb(229, 235, 241)),
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static void Attach(UIElement actions, Panel target)
    {
        Detach(actions);
        target.Children.Add(actions);
    }

    public static void Detach(UIElement actions)
    {
        if (actions is FrameworkElement { Parent: Panel panel }) panel.Children.Remove(actions);
        else if (actions is FrameworkElement { Parent: ContentControl content } element
            && ReferenceEquals(content.Content, element)) content.Content = null;
    }
}

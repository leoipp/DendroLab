using System.Data;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dendro.Desktop;

internal static partial class Ui
{
    internal enum MessageTone { Information, Warning, Error }
    internal enum ActionEmphasis { Primary, Secondary, Tertiary }
    internal enum ActionTone { Neutral, Critical }
    internal enum ActionSize { Small, Medium, Large }

    private sealed class FieldGroup : StackPanel { }

    public static HelpIcon Help(string text) => new(text);

    private sealed class HelpRow : DockPanel
    {
        public required HelpIcon Icon { get; init; }
    }

    public static void AddHelp(Panel panel, string text) => AddHelp(panel, Help(text));

    public static void AddHelp(Panel panel, HelpIcon icon)
    {
        if (panel.Children.Count == 0) { panel.Children.Add(icon); return; }
        int index = panel.Children.Count - 1;
        if (panel.Children[index] is FieldGroup)
        {
            var group = (FieldGroup)panel.Children[index];
            int labelIndex = -1;
            for (int i = 0; i < group.Children.Count; i++)
                if (group.Children[i] is TextBlock or HelpRow) { labelIndex = i; break; }
            if (labelIndex >= 0)
            {
                if (group.Children[labelIndex] is HelpRow labelExisting)
                {
                    labelExisting.Icon.Text += "\n\n" + icon.Text;
                    return;
                }
                var label = (TextBlock)group.Children[labelIndex];
                label.VerticalAlignment = VerticalAlignment.Center;
                group.Children.RemoveAt(labelIndex);
                var labelRow = new HelpRow { Icon = icon, LastChildFill = true };
                DockPanel.SetDock(icon, Dock.Left);
                labelRow.Children.Add(icon);
                labelRow.Children.Add(label);
                group.Children.Insert(labelIndex, labelRow);
                return;
            }
        }
        else if (index > 0 && panel.Children[index] is TextBox or ComboBox or ListBox or DataGrid
            && panel.Children[index - 1] is TextBlock or HelpRow) index--;
        if (panel.Children[index] is HelpRow existing)
        {
            existing.Icon.Text += "\n\n" + icon.Text;
            return;
        }
        UIElement target = panel.Children[index];
        if (target is Panel nested && nested.Children.Count > 0 && nested.Children[nested.Children.Count - 1] is TextBlock)
        {
            AddHelp(nested, icon);
            return;
        }
        if (target is Border section && section.Child is TextBlock sectionTitle)
        {
            section.Child = null;
            var sectionRow = new HelpRow { Icon = icon };
            DockPanel.SetDock(icon, Dock.Left);
            sectionRow.Children.Add(icon);
            sectionTitle.VerticalAlignment = VerticalAlignment.Center;
            sectionRow.Children.Add(sectionTitle);
            section.Child = sectionRow;
            return;
        }
        if (target is TextBlock textLabel) textLabel.VerticalAlignment = VerticalAlignment.Center;
        panel.Children.RemoveAt(index);
        var row = new HelpRow { Icon = icon, LastChildFill = true };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        row.Children.Add(target);
        panel.Children.Insert(index, row);
    }

    public static TextBlock Text(string text, double size = 13) =>
        new()
        {
            Text = text,
            FontSize = size,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 6),
        };

    public static TextBlock ScreenTitle(string text) =>
        new() { Text = text, Style = Application.Current.FindResource("Ui.ScreenTitle") as Style };

    public static TextBlock SectionTitle(string text) =>
        new() { Text = text, Style = Application.Current.FindResource("Ui.SectionTitle") as Style };

    public static TextBlock HelperText(string text) =>
        new() { Text = text, Style = Application.Current.FindResource("Ui.HelperText") as Style };

    public static TextBox Input(string text = "") => new() { Text = text };

    public static Button Button(string label, Action click, ActionEmphasis? emphasis = null, ActionTone tone = ActionTone.Neutral, ActionSize size = ActionSize.Medium)
    {
        var b = CreateActionButton(label);
        if (emphasis.HasValue) StyleAction(b, emphasis.Value, tone, size);
        b.Click += (_, _) =>
        {
            try
            {
                click();
            }
            catch (Exception ex)
            {
                Error(ex);
            }
        };
        return b;
    }

    public static Button AsyncButton(string label, Func<Task> click, ActionEmphasis? emphasis = null, ActionTone tone = ActionTone.Neutral, ActionSize size = ActionSize.Medium)
    {
        var b = CreateActionButton(label);
        if (emphasis.HasValue) StyleAction(b, emphasis.Value, tone, size);
        b.Click += async (_, _) =>
        {
            b.IsEnabled = false;
            try
            {
                await click();
            }
            catch (Exception ex)
            {
                await b.Dispatcher.InvokeAsync(() => Error(ex));
            }
            finally
            {
                await b.Dispatcher.InvokeAsync(() => b.IsEnabled = true);
            }
        };
        return b;
    }

    public static Button IconButton(string label, CommandIconKind icon, Action click)
    {
        var button = new Button
        {
            Content = new CommandIcon { Kind = icon, Width = CommandIcon.ActionSize, Height = CommandIcon.ActionSize },
            Width = 32, Height = 30, MinWidth = 32, MinHeight = 30,
            Padding = new Thickness(5), Margin = new Thickness(2),
            ToolTip = label,
        };
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        ToolTipService.SetShowOnDisabled(button, true);
        button.Click += (_, _) =>
        {
            try { click(); }
            catch (Exception ex) { Error(ex); }
        };
        return button;
    }

    public static Button AsyncIconButton(string label, CommandIconKind icon, Func<Task> click)
    {
        var button = new Button
        {
            Content = new CommandIcon { Kind = icon, Width = CommandIcon.ActionSize, Height = CommandIcon.ActionSize },
            Width = 32, Height = 30, MinWidth = 32, MinHeight = 30,
            Padding = new Thickness(5), Margin = new Thickness(2),
            ToolTip = label,
        };
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        ToolTipService.SetShowOnDisabled(button, true);
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try { await click(); }
            catch (Exception ex) { Error(ex); }
            finally { button.IsEnabled = true; }
        };
        return button;
    }

    public static ComboBox Combo(IEnumerable<string> values, string? selected = null)
    {
        var c = new ComboBox { ItemsSource = values.ToArray() };
        if (selected != null)
            c.SelectedItem = selected;
        if (c.SelectedIndex < 0 && c.Items.Count > 0)
            c.SelectedIndex = 0;
        return c;
    }

    public static ScrollViewer Scroll(UIElement content) =>
        new()
        {
            Content = content,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };

    public static StackPanel Form() => new() { Margin = new Thickness(16, 12, 16, 20) };

    public static FrameworkElement Field(Panel panel, string label, UIElement field)
    {
        var labelElement = HelperText(label);
        labelElement.FontWeight = FontWeights.SemiBold;
        labelElement.Margin = new Thickness(0, 2, 0, 3);
        System.Windows.Automation.AutomationProperties.SetLabeledBy(field, labelElement);
        var group = new FieldGroup { Margin = new Thickness(0, 0, 0, 7) };
        group.Children.Add(labelElement);
        if (field is FrameworkElement element)
        {
            element.HorizontalAlignment = HorizontalAlignment.Stretch;
            var margin = element.Margin;
            element.Margin = new Thickness(margin.Left, 2, margin.Right, 2);
        }
        group.Children.Add(field);
        panel.Children.Add(group);
        return group;
    }

    public static Border ActionFooter(params Button[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var button in OrderAndStyleActions(buttons))
        {
            button.HorizontalAlignment = HorizontalAlignment.Right;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.ContentTemplate = Application.Current.FindResource("ActionLabel") as DataTemplate;
            button.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(button);
        }
        return new Border
        {
            Child = row,
            Background = (Brush)Application.Current.FindResource("Ui.Surface"),
            BorderBrush = (Brush)Application.Current.FindResource("Ui.Border"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(12, 8, 12, 8),
        };
    }

    public static DockPanel WithFooter(UIElement body, params Button[] buttons)
    {
        var panel = new DockPanel { Background = Brushes.White, LastChildFill = true };
        var footer = ActionFooter(buttons);
        DockPanel.SetDock(footer, Dock.Bottom);
        panel.Children.Add(footer);
        panel.Children.Add(body);
        return panel;
    }

    public static Border IconActionFooter(params Button[] buttons)
    {
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var button in OrderAndStyleActions(buttons))
        {
            var label = button.Content?.ToString()
                ?? System.Windows.Automation.AutomationProperties.GetName(button)
                ?? "Ação";
            button.Tag = ActionIcon(label);
            button.ContentTemplate = Application.Current.FindResource("ActionLabelWithIcon") as DataTemplate;
            button.Content = label;
            button.ToolTip = label;
            button.Width = double.NaN;
            button.MinWidth = 0;
            button.MaxWidth = 280;
            button.Height = double.NaN;
            button.MinHeight = 36;
            button.Padding = new Thickness(12, 7, 12, 7);
            button.Margin = new Thickness(8, 0, 0, 0);
            button.HorizontalAlignment = HorizontalAlignment.Center;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            System.Windows.Automation.AutomationProperties.SetName(button, label);
            ToolTipService.SetShowOnDisabled(button, true);
            actions.Children.Add(button);
        }
        return new Border
        {
            Child = actions,
            Background = (Brush)Application.Current.FindResource("Ui.Surface"),
            BorderBrush = (Brush)Application.Current.FindResource("Ui.Border"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(12, 8, 12, 8),
        };
    }

    private static Button[] OrderAndStyleActions(Button[] buttons)
    {
        if (buttons.Length == 0) return [];

        var labels = buttons.Select(ActionLabel).ToArray();
        bool IsCancellation(int index) => buttons[index].IsCancel || IsCancelAction(labels[index]);
        bool IsDestructive(int index) => IsDangerAction(labels[index]);
        bool IsExplicitPrimary(int index)
        {
            object current = buttons[index].ReadLocalValue(FrameworkElement.StyleProperty);
            return ReferenceEquals(current, Application.Current.TryFindResource("PrimaryActionButton"))
                || ReferenceEquals(current, Application.Current.TryFindResource("CriticalPrimaryActionButton"));
        }

        int primary = Enumerable.Range(0, buttons.Length).LastOrDefault(IsExplicitPrimary, -1);
        if (primary < 0)
            primary = Enumerable.Range(0, buttons.Length).LastOrDefault(i => !IsCancellation(i) && (IsPrimaryAction(labels[i]) || IsDestructive(i)), -1);
        if (primary < 0 && buttons.Length == 1 && !IsCancellation(0)) primary = 0;
        if (primary < 0) primary = Enumerable.Range(0, buttons.Length).LastOrDefault(i => !IsCancellation(i), -1);

        for (int i = 0; i < buttons.Length; i++)
        {
            var button = buttons[i];
            object currentStyle = button.ReadLocalValue(FrameworkElement.StyleProperty);
            if (IsDestructive(i) && i == primary
                && ReferenceEquals(currentStyle, Application.Current.TryFindResource("DangerActionButton")))
            {
                StyleAction(button, ActionEmphasis.Primary, ActionTone.Critical);
                continue;
            }
            if (currentStyle != DependencyProperty.UnsetValue) continue;
            if (IsDestructive(i))
                StyleAction(button, i == primary ? ActionEmphasis.Primary : ActionEmphasis.Secondary, ActionTone.Critical);
            else
                StyleAction(button, i == primary ? ActionEmphasis.Primary : ActionEmphasis.Secondary);
        }

        return Enumerable.Range(0, buttons.Length)
            .OrderBy(i => IsCancellation(i) ? 0 : i == primary ? 2 : 1)
            .Select(i => buttons[i])
            .ToArray();
    }

    private static string ActionLabel(Button button) =>
        button.Content?.ToString()
        ?? System.Windows.Automation.AutomationProperties.GetName(button)
        ?? "Ação";

    private static bool IsCancelAction(string label) =>
        label.StartsWith("cancel", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("voltar", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("fechar", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("dispensar", StringComparison.OrdinalIgnoreCase);

    private static CommandIconKind ActionIcon(string label)
    {
        if (label.Contains("configura", StringComparison.OrdinalIgnoreCase))
            return CommandIconKind.SaveSettings;
        if (label.StartsWith("cancel", StringComparison.OrdinalIgnoreCase))
            return CommandIconKind.ClearSelection;
        if (label.Contains("atualiz", StringComparison.OrdinalIgnoreCase)
            || label.Contains("recarreg", StringComparison.OrdinalIgnoreCase))
            return CommandIconKind.Updates;
        if (label.Contains("regress", StringComparison.OrdinalIgnoreCase)
            && label.Contains("aplic", StringComparison.OrdinalIgnoreCase))
            return CommandIconKind.ApplyRegression;
        if (new[] { "execut", "gerar", "calcul", "analis", "audit", "inici", "trein", "ajust", "compar", "extrair", "process", "baixar" }
            .Any(verb => label.Contains(verb, StringComparison.OrdinalIgnoreCase)))
            return CommandIconKind.Execute;
        if (label.StartsWith("salvar", StringComparison.OrdinalIgnoreCase)
            || label.StartsWith("gravar", StringComparison.OrdinalIgnoreCase))
            return CommandIconKind.Save;
        if (label.Contains("export", StringComparison.OrdinalIgnoreCase))
            return CommandIconKind.Export;
        if (label.Contains("aplic", StringComparison.OrdinalIgnoreCase)
            || label.Contains("confirm", StringComparison.OrdinalIgnoreCase))
            return CommandIconKind.Activate;
        return CommandIconKind.Execute;
    }

    public static void Section(Panel panel, string title)
    {
        var heading = SectionTitle(title);
        panel.Children.Add(new Border
        {
            BorderBrush = (Brush)Application.Current.FindResource("Ui.Border"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(0, 0, 0, 3),
            Margin = new Thickness(0, 2, 0, 7),
            Child = heading,
        });
    }

    private static Button CreateActionButton(string label)
    {
        var button = new Button
        {
            Content = label,
            HorizontalAlignment = HorizontalAlignment.Left,
            MinWidth = label.Length == 0 ? 0 : 155,
            MinHeight = 36,
        };
        if (IsDangerAction(label))
        {
            button.Style = Application.Current.TryFindResource("DangerActionButton") as Style;
        }
        else if (IsPrimaryAction(label))
        {
            button.Style = Application.Current.TryFindResource("PrimaryActionButton") as Style;
            button.MinWidth = 195;
            System.Windows.Automation.AutomationProperties.SetName(button, label);
        }
        return button;
    }

    // Legacy calls retain their existing appearance until each view declares its hierarchy.
    internal static void StyleAction(Button button, ActionEmphasis emphasis, ActionTone tone = ActionTone.Neutral, ActionSize size = ActionSize.Medium)
    {
        string key = tone == ActionTone.Critical ? (emphasis == ActionEmphasis.Primary ? "CriticalPrimaryActionButton" : "DangerActionButton")
            : emphasis == ActionEmphasis.Primary ? "PrimaryActionButton" : "SecondaryActionButton";
        button.Style = Application.Current.FindResource(key) as Style;
        button.MinWidth = 0;
        button.MinHeight = size == ActionSize.Small ? 30 : size == ActionSize.Large ? 44 : 36;
        button.Padding = size == ActionSize.Small ? new Thickness(9, 4, 9, 4) : new Thickness(13, 8, 13, 8);
        if (emphasis == ActionEmphasis.Tertiary)
        {
            button.Background = Brushes.Transparent;
            button.BorderThickness = new Thickness(0);
        }
    }

    private static bool IsPrimaryAction(string label) =>
        label.StartsWith("Executar", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("Gerar", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("Comparar", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("Analisar", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("Calcular", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("Auditar", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("Treinar", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("Aplicar", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("Iniciar", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("Criar nova versão", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("Cadastrar modelo", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("Salvar", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("Aprovar versão", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("Criar grupo", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("Confirmar", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("Continuar", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("Finalizar", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("Usar", StringComparison.OrdinalIgnoreCase);

    private static bool IsDangerAction(string label) =>
        label.StartsWith("Remover revisão", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("Excluir revisão", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("Excluir", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("Remover", StringComparison.OrdinalIgnoreCase)
        || label.StartsWith("Apagar", StringComparison.OrdinalIgnoreCase);

    public static void Error(Exception ex)
    {
        if (App.IsSelfTest)
            throw new InvalidOperationException("Erro na interface durante o teste.", ex);
        Alert("DendroLab", ex.Message, MessageTone.Error);
    }

    public static void Alert(string title, string message, MessageTone tone = MessageTone.Information) =>
        ShowMessage(title, message, false, "Entendi", false, tone);

    public static bool Confirm(string title, string message, string confirmLabel = "Confirmar", bool destructive = false) =>
        App.IsSelfTest || ShowMessage(title, message, true, confirmLabel, destructive, destructive ? MessageTone.Warning : MessageTone.Information);

    private static ImageSource CreateMessageIcon()
    {
        // Draw directly at title-bar size so the exclamation remains crisp.
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            var amber = new SolidColorBrush(Color.FromRgb(170, 101, 22));
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(252, 245, 232)),
                new Pen(amber, 1), new Point(8, 8), 7, 7);
            dc.DrawRoundedRectangle(amber, null, new Rect(7, 3, 2, 6), 0.6, 0.6);
            dc.DrawEllipse(amber, null, new Point(8, 11.5), 1.1, 1.1);
        }
        drawing.Freeze();
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }

    internal static bool ShowMessage(string title, string message, bool confirmation, string acceptLabel, bool destructive, MessageTone tone)
    {
        bool compactRemoval = confirmation && destructive
            && (title.StartsWith("Remover", StringComparison.OrdinalIgnoreCase)
                || title.StartsWith("Excluir", StringComparison.OrdinalIgnoreCase));
        string actionLabel = compactRemoval ? "Remover" : acceptLabel;
        var (accent, tint, glyph) = tone switch
        {
            MessageTone.Error => (Color.FromRgb(178, 53, 65), Color.FromRgb(253, 238, 239), "×"),
            MessageTone.Warning => (Color.FromRgb(170, 101, 22), Color.FromRgb(252, 245, 232), "!"),
            _ => (Color.FromRgb(33, 102, 157), Color.FromRgb(235, 244, 251), "i"),
        };
        var icon = new Border
        {
            Width = 38,
            Height = 38,
            CornerRadius = new CornerRadius(19),
            Background = new SolidColorBrush(tint),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = glyph,
                Foreground = new SolidColorBrush(accent),
                FontSize = 22,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
            },
        };
        var heading = new TextBlock
        {
            Text = title,
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(38, 61, 82)),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };
        System.Windows.Automation.AutomationProperties.SetName(heading, title);
        var header = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 14) };
        DockPanel.SetDock(icon, Dock.Left);
        header.Children.Add(icon);
        header.Children.Add(new Border { Width = 12 });
        header.Children.Add(heading);

        var bodyText = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(47, 69, 88)),
            LineHeight = 20,
        };
        var body = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(247, 249, 252)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(226, 234, 242)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(14),
            Child = new ScrollViewer
            {
                Content = bodyText,
                // Keep the action row visible in confirmations with long removal lists.
                // The message stays scrollable inside the remaining dialog height.
                MaxHeight = confirmation ? 220 : 340,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            },
        };

        var accept = new Button
        {
            Content = actionLabel,
            MinWidth = 96,
            IsDefault = !destructive,
            Background = new SolidColorBrush(destructive ? Color.FromRgb(178, 53, 65) : Color.FromRgb(33, 102, 157)),
            BorderBrush = new SolidColorBrush(destructive ? Color.FromRgb(153, 42, 54) : Color.FromRgb(28, 88, 137)),
            Foreground = Brushes.White,
        };
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        Button? cancel = null;
        if (confirmation)
        {
            cancel = new Button { Content = "Cancelar", MinWidth = 96, IsCancel = true };
            actions.Children.Add(cancel);
        }
        StyleAction(accept, ActionEmphasis.Primary, destructive ? ActionTone.Critical : ActionTone.Neutral);
        actions.Children.Add(accept);

        var content = new StackPanel();
        if (!compactRemoval) content.Children.Add(header);
        content.Children.Add(body);
        content.Children.Add(actions);
        var window = new Window
        {
            Title = title,
            Icon = compactRemoval ? CreateMessageIcon() : null,
            Content = new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(213, 223, 233)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(18),
                Child = content,
            },
            Width = 520,
            MinWidth = 440,
            MaxWidth = 620,
            SizeToContent = SizeToContent.Height,
            MaxHeight = 500,
            Background = new SolidColorBrush(Color.FromRgb(244, 246, 249)),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Owner = ActiveWindow,
        };
        FitToWorkArea(window);
        System.Windows.Automation.AutomationProperties.SetName(accept, actionLabel);
        accept.Click += (_, _) => window.DialogResult = true;
        if (cancel != null) cancel.Click += (_, _) => window.DialogResult = false;
        window.Loaded += (_, _) => { if (destructive && cancel != null) cancel.Focus(); else accept.Focus(); };
        bool? result = window.ShowDialog();
        return !confirmation || result == true;
    }

    public static double Number(string text)
    {
        if (
            double.TryParse(
                text.Trim().Replace(',', '.'),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var n
            ) && double.IsFinite(n)
        )
            return n;
        throw new InvalidOperationException("Informe um número válido.");
    }

    public static double? Factor(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var n = Number(text);
        if (n < 0 || n > 1)
            throw new InvalidOperationException("O fator deve estar entre 0 e 1.");
        return n;
    }

    public static DataTable Table(JsonNode data)
    {
        var t = new DataTable();
        var columns = data["columns"]!.AsArray();
        for (int i = 0; i < columns.Count; i++)
            t.Columns.Add($"c{i}", typeof(object));
        foreach (var n in data["rows"]!.AsArray())
        {
            var values = n!
                .AsArray()
                .Select(v =>
                    v is JsonValue j && j.TryGetValue<double>(out var number)
                        ? (object)number
                        : v.Display()
                )
                .ToArray();
            t.Rows.Add(values);
        }
        return t;
    }

    public static DataGrid Grid(JsonNode data)
    {
        var grid = new DataGrid { ItemsSource = Table(data).DefaultView };
        grid.AutoGeneratingColumn += (_, e) =>
        {
            if (
                e.PropertyName.StartsWith('c')
                && int.TryParse(e.PropertyName[1..], out int i)
                && i < data["columns"]!.AsArray().Count
            )
            {
                e.Column.Header = data["columns"]![i].Display();
                if (e.Column is DataGridTextColumn numeric)
                {
                    numeric.Binding = new System.Windows.Data.Binding(e.PropertyName)
                    {
                        StringFormat = "{0:G6}",
                        Converter = new TableCellFormatting(TableCellFormatting.Guess(e.Column.Header?.ToString() ?? "")),
                    };
                }
            }
        };
        return grid;
    }

    public static string? PickFile(
        string filter = "Planilhas Excel|*.xlsx;*.xls|Todos os arquivos|*.*"
    )
    {
        var d = new Microsoft.Win32.OpenFileDialog { Filter = filter };
        return d.ShowDialog(ActiveWindow) == true ? d.FileName : null;
    }

    public static string? PickFolder()
    {
        var d = new Microsoft.Win32.OpenFolderDialog();
        return d.ShowDialog(ActiveWindow) == true ? d.FolderName : null;
    }

    public static string? SaveFile(string filter, string name)
    {
        var d = new Microsoft.Win32.SaveFileDialog { Filter = filter, FileName = name };
        return d.ShowDialog(ActiveWindow) == true ? d.FileName : null;
    }

    private static Window ActiveWindow =>
        Application.Current.Windows.OfType<Window>().LastOrDefault(w => w.IsActive && w.IsVisible)
        ?? Application.Current.MainWindow;

    public static Window Dialog(
        string title,
        UIElement content,
        double width = 780,
        double height = 650
    )
    {
        RemoveRepeatedDialogTitle(content, title);
        var workArea = SystemParameters.WorkArea;
        double maxWidth = Math.Max(320, workArea.Width * .94);
        double maxHeight = Math.Max(240, workArea.Height * .92);
        double fittedWidth = Math.Min(width, maxWidth);
        double fittedHeight = Math.Min(height, maxHeight);
        var window = new Window
        {
            Title = title,
            Content = content,
            Width = fittedWidth,
            Height = fittedHeight,
            MinWidth = Math.Min(480, fittedWidth),
            MinHeight = Math.Min(320, fittedHeight),
            MaxWidth = maxWidth,
            MaxHeight = maxHeight,
            Owner = ActiveWindow,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };
        FitToWorkArea(window);
        window.SourceInitialized += (_, _) => HideDialogIcon(window);
        return window;
    }

    public static void FitToWorkArea(Window window)
    {
        var workArea = SystemParameters.WorkArea;
        double maxWidth = Math.Max(320, workArea.Width * .94);
        double maxHeight = Math.Max(240, workArea.Height * .92);
        window.MaxWidth = Math.Min(window.MaxWidth, maxWidth);
        window.MaxHeight = Math.Min(window.MaxHeight, maxHeight);
        if (!double.IsNaN(window.Width)) window.Width = Math.Min(window.Width, window.MaxWidth);
        if (!double.IsNaN(window.Height)) window.Height = Math.Min(window.Height, window.MaxHeight);
        window.MinWidth = Math.Min(window.MinWidth, window.MaxWidth);
        window.MinHeight = Math.Min(window.MinHeight, window.MaxHeight);
    }

    public static DockPanel WithToolbar(UIElement body, params Button[] buttons)
    {
        var p = new DockPanel { Background = Brushes.White };
        var toolbar = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 10) };
        foreach (var button in OrderAndStyleActions(buttons))
        {
            button.Margin = new Thickness(8, 0, 0, 0);
            toolbar.Children.Add(button);
        }
        DockPanel.SetDock(toolbar, Dock.Top);
        p.Children.Add(toolbar);
        p.Children.Add(body);
        return p;
    }
}

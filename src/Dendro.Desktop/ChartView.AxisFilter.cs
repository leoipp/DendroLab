using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;

namespace Dendro.Desktop;

internal sealed partial class ChartView
{
    private void OpenAxisFilterDialog()
    {
        var form = Ui.Form();
        Ui.Section(form, "Filtrar observações do gráfico");
        Ui.AddHelp(form,
            "Informe um limite mínimo, máximo ou ambos para cada eixo. Os critérios marcados são combinados por E; o filtro só afeta este gráfico e os ajustes feitos a partir dele.");

        var filterX = Axis("X", "x");
        var filterY = Axis("Y", "y");
        AddAxis(form, filterX);
        AddAxis(form, filterY);

        var body = new DockPanel();
        Window? dialog = null;
        var cancel = Ui.Button("Cancelar", () => { });
        cancel.IsCancel = true;
        var clear = Ui.Button("Limpar filtros", () =>
        {
            foreach (var axis in new[] { filterX, filterY })
            {
                axis.Enabled.IsChecked = false;
                axis.Minimum.Clear();
                axis.Maximum.Clear();
            }
        });
        var apply = Ui.Button("Aplicar", () =>
        {
            var next = config.DeepClone().AsObject();
            SaveAxis(next, filterX, "x");
            SaveAxis(next, filterY, "y");
            config = next;
            UpdateAxisFilterButton();
            MarkChartModified();
            dialog!.DialogResult = true;
        });
        var footer = Ui.ActionFooter(cancel, clear, apply);
        DockPanel.SetDock(footer, Dock.Bottom);
        body.Children.Add(footer);
        body.Children.Add(Ui.Scroll(form));
        dialog = Ui.Dialog("Filtrar dados do gráfico", body, 560, 440);
        cancel.Click += (_, _) => dialog.DialogResult = false;
        Ui.StyleAction(apply, Ui.ActionEmphasis.Primary);
        dialog.ShowDialog();

        AxisFilter Axis(string axis, string key)
        {
            var enabled = new CheckBox
            {
                Content = $"Filtrar eixo {axis}",
                IsChecked = config[$"filter_{key}_min"] != null || config[$"filter_{key}_max"] != null,
                Margin = new Thickness(0, 5, 0, 5),
            };
            var minimum = Ui.Input(config[$"filter_{key}_min"].Display());
            var maximum = Ui.Input(config[$"filter_{key}_max"].Display());
            minimum.IsEnabled = maximum.IsEnabled = enabled.IsChecked == true;
            enabled.Checked += (_, _) => minimum.IsEnabled = maximum.IsEnabled = true;
            enabled.Unchecked += (_, _) => minimum.IsEnabled = maximum.IsEnabled = false;
            return new(axis, enabled, minimum, maximum);
        }

        static void AddAxis(Panel panel, AxisFilter axis)
        {
            panel.Children.Add(axis.Enabled);
            Ui.Field(panel, $"{axis.Name} mínimo (vazio = sem limite)", axis.Minimum);
            Ui.Field(panel, $"{axis.Name} máximo (vazio = sem limite)", axis.Maximum);
        }

        static void SaveAxis(JsonObject target, AxisFilter axis, string key)
        {
            string minKey = $"filter_{key}_min", maxKey = $"filter_{key}_max";
            target.Remove(minKey);
            target.Remove(maxKey);
            if (axis.Enabled.IsChecked != true) return;
            double? minimum = Parse(axis.Minimum, axis.Name);
            double? maximum = Parse(axis.Maximum, axis.Name);
            if (minimum == null && maximum == null)
                throw new InvalidDataException($"Informe o mínimo ou o máximo do eixo {axis.Name}.");
            if (minimum.HasValue && maximum.HasValue && minimum >= maximum)
                throw new InvalidDataException($"O mínimo do eixo {axis.Name} deve ser menor que o máximo.");
            if (minimum.HasValue) target[minKey] = minimum.Value;
            if (maximum.HasValue) target[maxKey] = maximum.Value;
        }

        static double? Parse(TextBox input, string axis)
        {
            if (string.IsNullOrWhiteSpace(input.Text)) return null;
            double value;
            try { value = Ui.Number(input.Text); }
            catch (Exception error) { throw new InvalidDataException($"O limite do eixo {axis} não é um número válido.", error); }
            if (!double.IsFinite(value))
                throw new InvalidDataException($"O limite do eixo {axis} precisa ser um número finito.");
            return value;
        }
    }

    private void UpdateAxisFilterButton()
    {
        if (axisFilterButton == null) return;
        bool hasX = config["filter_x_min"] != null || config["filter_x_max"] != null;
        bool hasY = config["filter_y_min"] != null || config["filter_y_max"] != null;
        string axes = hasX && hasY ? "X + Y" : hasX ? "X" : hasY ? "Y" : "X / Y";
        axisFilterButton.Content = hasX || hasY ? $"Filtros ativos ({axes})…" : "Filtrar X / Y…";
    }

    private sealed record AxisFilter(string Name, CheckBox Enabled, TextBox Minimum, TextBox Maximum);
}

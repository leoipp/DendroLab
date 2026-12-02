using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Dendro.Desktop;

internal static class LidarRasterDialog
{
    internal static LidarRasterOptions? Show(Window owner, string metricName, string inputPath)
    {
        string output = Path.Combine(Path.GetDirectoryName(inputPath) ?? Environment.CurrentDirectory, "rasters_lidar");
        var outputPath = new TextBox { Text = output, IsReadOnly = true, MinWidth = 300 };
        var cellSize = Ui.Input("17"); var epsg = Ui.Input(); var nodata = Ui.Input("-9999");
        var minPoints = Ui.Input(metricName == "Desvio padrão da elevação" ? "2" : "1");
        var suffix = Ui.Input(metricName == "Desvio padrão da elevação" ? "_stddev" : "_cubmean");
        var format = new ComboBox { MinWidth = 240, ItemsSource = new[] { "GeoTIFF", "ASCII (.asc)", "GeoTIFF + ASCII" }, SelectedIndex = 0 };
        Window? dialog = null; LidarRasterOptions? result = null;
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(((MainWindow)owner).ToolHeader(metricName, () => { if (dialog != null) dialog.DialogResult = false; }));
        panel.Children.Add(Ui.Text("Rasterização interna em C#; não requer FUSION nem LAStools."));
        panel.Children.Add(Ui.Text("Aceita TXT, CSV, XYZ, PTS e LAS sem compressão (XYZ em colunas ou cabeçalho X/Y/Z). LAZ comprimido não é suportado."));
        panel.Children.Add(Ui.Text("Entrada: " + Path.GetFileName(inputPath)));
        AddField(panel, "Tamanho da célula (unidade das coordenadas)", cellSize);
        AddField(panel, "EPSG (0 = sem código; obrigatório para GeoTIFF)", epsg);
        AddField(panel, "Mínimo de pontos por célula", minPoints);
        AddField(panel, "NoData", nodata);
        AddField(panel, "Sufixo do arquivo", suffix);
        AddField(panel, "Formato de saída", format);
        AddFileRow(panel, "Pasta de saída", outputPath, () =>
        {
            string? picked = Ui.PickFolder();
            if (picked == null) return;
            output = Path.GetFullPath(picked); outputPath.Text = output;
        });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(Ui.Button("Cancelar", () => dialog!.DialogResult = false, Ui.ActionEmphasis.Secondary, size: Ui.ActionSize.Small));
        buttons.Children.Add(Ui.Button("Gerar raster", () =>
        {
            if (!TryNumber(cellSize.Text, out double cell) || cell <= 0)
            { Ui.Alert("Tamanho inválido", "Informe um tamanho de célula positivo.", Ui.MessageTone.Warning); return; }
            if (!int.TryParse(epsg.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int epsgCode) || epsgCode < 0)
            { Ui.Alert("EPSG inválido", "Informe um código EPSG inteiro positivo; para ASCII, deixe como 0.", Ui.MessageTone.Warning); return; }
            if (!int.TryParse(minPoints.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int minimum) || minimum < (metricName == "Desvio padrão da elevação" ? 2 : 1))
            { Ui.Alert("Mínimo inválido", "O valor mínimo de pontos é 2 para desvio padrão e 1 para média cúbica.", Ui.MessageTone.Warning); return; }
            if (!TryNumber(nodata.Text, out double nd) || !double.IsFinite(nd) || nd < -float.MaxValue || nd > float.MaxValue)
            { Ui.Alert("NoData inválido", "Informe um valor numérico finito compatível com float32.", Ui.MessageTone.Warning); return; }
            if (format.SelectedIndex != 1 && epsgCode == 0)
            { Ui.Alert("EPSG necessário", "Informe o EPSG para criar GeoTIFF. Se não souber o EPSG, escolha saída ASCII.", Ui.MessageTone.Warning); return; }
            result = new(inputPath, output, cell, epsgCode, (float)nd, minimum, suffix.Text,
                format.SelectedIndex switch { 1 => LidarRasterFormat.Ascii, 2 => LidarRasterFormat.Both, _ => LidarRasterFormat.GeoTiff });
            dialog!.DialogResult = true;
        }, Ui.ActionEmphasis.Primary));
        panel.Children.Add(buttons);
        dialog = Ui.Dialog(metricName, panel, 660, 570); dialog.Owner = owner;
        dialog.ShowDialog();
        return result;
    }

    private static bool TryNumber(string value, out double number) => double.TryParse(value.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);
    private static void AddField(Panel panel, string label, UIElement input) { panel.Children.Add(Ui.Text(label)); panel.Children.Add(input); }
    private static void AddFileRow(Panel panel, string label, TextBox path, Action browse)
    {
        var row = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 4, 0, 4) };
        var button = Ui.IconButton("Selecionar pasta de saída", CommandIconKind.Folder, browse); button.Margin = new Thickness(6, 0, 0, 0); DockPanel.SetDock(button, Dock.Right); row.Children.Add(button); row.Children.Add(path);
        AddField(panel, label, row);
    }
}

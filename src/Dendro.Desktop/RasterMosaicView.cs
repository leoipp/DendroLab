using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Dendro.Desktop;

internal sealed class RasterMosaicView : DockPanel
{
    private readonly MainWindow owner;
    private readonly TextBox input = Ui.Input(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
    private readonly TextBox pattern = Ui.Input("*.tif");
    private readonly TextBox output = Ui.Input(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "mosaico.tif"));
    private readonly TextBox groupMarker = Ui.Input("");
    private readonly TextBox nodata = Ui.Input("");
    private readonly TextBox resolution = Ui.Input("");
    private readonly TextBox epsg = Ui.Input("0");
    private readonly ComboBox method = new() { MinWidth = 200, ItemsSource = new[] { "first — primeiro válido", "last — último válido", "max — maior valor", "min — menor valor", "mean — média nas sobreposições" }, SelectedIndex = 0 };
    private readonly ComboBox resampling = new() { MinWidth = 200, ItemsSource = new[] { "Vizinho mais próximo", "Bilinear", "Cúbica", "Lanczos" }, SelectedIndex = 0 };
    private readonly CheckBox batch = new() { Content = "Criar mosaicos separados por sufixo do nome (modo batch)" };
    private readonly CheckBox overwrite = new() { Content = "Sobrescrever saídas existentes", IsChecked = true };
    private readonly TextBlock outputLabel = Ui.Text("Arquivo GeoTIFF de saída");
    private readonly Button run = Ui.Button("Mosaicar", () => { }, Ui.ActionEmphasis.Primary);
    private readonly Button cancel = Ui.Button("Cancelar", () => { });
    private Button? outputBrowse;
    private readonly ScrollViewer scroller;
    private bool running;

    internal RasterMosaicView(MainWindow owner)
    {
        this.owner = owner;
        var form = Ui.Form(); form.Children.Add(owner.ToolHeader("Mosaicar GeoTIFFs"));
        Ui.Section(form, "Arquivos");
        Ui.Field(form, "Pasta de entrada", FolderRow(input, () => { string? selected = Ui.PickFolder(); if (selected != null) input.Text = Path.GetFullPath(selected); }));
        Ui.AddHelp(form, "Combina GeoTIFFs georreferenciados em uma grade única. Os arquivos precisam usar o mesmo EPSG e a mesma quantidade de bandas; o mosaico não reprojeta coordenadas.");
        Ui.Field(form, "Padrão dos arquivos", pattern);
        Ui.AddHelp(form, "Ex.: *.tif ou tile_*_p90.tif. Os nomes são processados em ordem alfabética. São lidos GeoTIFFs clássicos com float32 ou RGB/RGBA uint8; não inclui BigTIFF.");
        form.Children.Add(outputLabel); form.Children.Add(OutputRow());
        batch.Margin = new Thickness(0, 7, 0, 3); form.Children.Add(batch);
        var markerField = Ui.Field(form, "Marcador para agrupar nomes (opcional)", groupMarker);
        markerField.Visibility = Visibility.Collapsed;
        Ui.AddHelp(form, "Sem marcador, o batch agrupa pelo último trecho após o sublinhado (ex.: tile_01_p90.tif → p90). Com marcador, agrupa pelo prefixo antes dele (ex.: elev_max_tile01.tif com marcador _max → elev_max_mosaic.tif).");
        Ui.Section(form, "Mosaico");
        Ui.Field(form, "Sobreposição", method);
        Ui.Field(form, "Reamostragem", resampling);
        Ui.Field(form, "Resolução de saída (vazia = primeiro raster)", resolution);
        Ui.Field(form, "NoData de saída (vazio = primeiro raster ou -9999)", nodata);
        Ui.Field(form, "EPSG para entradas sem CRS (0 = não atribuir)", epsg);
        Ui.AddHelp(form, "O EPSG informado só é gravado como referência para rasters sem CRS; não altera nem reprojeta os valores de coordenadas.");
        form.Children.Add(overwrite);
        Ui.AddHelp(form, "A saída é gravada como GeoTIFF float32 sem compressão. Limite de 40 milhões de amostras; no modo batch, cada grupo é processado separadamente.");
        scroller = (ScrollViewer)Ui.Scroll(form);
        var footer = Ui.IconActionFooter(run, cancel); DockPanel.SetDock(footer, Dock.Bottom); Children.Add(footer); Children.Add(scroller);
        batch.Checked += (_, _) => { UpdateOutputMode(); markerField.Visibility = Visibility.Visible; };
        batch.Unchecked += (_, _) => { UpdateOutputMode(); markerField.Visibility = Visibility.Collapsed; };
        run.Click += async (_, _) => await owner.Execute(RunAsync, keepToolEnabled: true);
        cancel.Click += (_, _) => owner.CancelCurrentOperation(); cancel.IsEnabled = false;
        Unloaded += (_, _) => { if (running) owner.CancelCurrentOperation(); };
    }

    private UIElement FolderRow(TextBox field, Action browse)
    {
        var row = new DockPanel { LastChildFill = true };
        var button = Ui.IconButton("Selecionar pasta", CommandIconKind.Folder, browse); button.Margin = new Thickness(6, 0, 0, 0); DockPanel.SetDock(button, Dock.Right); row.Children.Add(button); row.Children.Add(field); return row;
    }

    private UIElement OutputRow()
    {
        var row = new DockPanel { LastChildFill = true };
        outputBrowse = Ui.IconButton("Selecionar saída", CommandIconKind.SaveAs, BrowseOutput);
        outputBrowse.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(outputBrowse, Dock.Right);
        row.Children.Add(outputBrowse);
        row.Children.Add(output);
        return row;
    }

    private void BrowseOutput()
    {
        if (batch.IsChecked == true)
        {
            string? selected = Ui.PickFolder(); if (selected != null) output.Text = Path.GetFullPath(selected);
        }
        else
        {
            string? selected = Ui.SaveFile("GeoTIFF|*.tif", Path.GetFileName(output.Text));
            if (selected != null) output.Text = Path.GetFullPath(selected);
        }
    }

    private void UpdateOutputMode()
    {
        bool isBatch = batch.IsChecked == true;
        outputLabel.Text = isBatch ? "Pasta de saída" : "Arquivo GeoTIFF de saída";
        if (outputBrowse?.Content is CommandIcon icon) icon.Kind = isBatch ? CommandIconKind.Folder : CommandIconKind.SaveAs;
        if (outputBrowse != null) outputBrowse.ToolTip = isBatch ? "Selecionar pasta de saída" : "Selecionar arquivo GeoTIFF de saída";
        if (isBatch && output.Text.EndsWith(".tif", StringComparison.OrdinalIgnoreCase))
            output.Text = Path.Combine(Path.GetDirectoryName(output.Text) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "mosaicos");
        else if (!isBatch && !output.Text.EndsWith(".tif", StringComparison.OrdinalIgnoreCase))
            output.Text = Path.Combine(output.Text, "mosaico.tif");
    }

    private async Task RunAsync()
    {
        RasterMosaicOptions options = ReadOptions(); running = true; scroller.IsEnabled = false; run.IsEnabled = false; cancel.IsEnabled = true;
        try
        {
            var progress = owner.StartTableOperation("Mosaico de GeoTIFFs…");
            var result = await Task.Run(() => RasterMosaic.Run(options, progress, owner.OperationCancellation));
            await owner.RegisterRasterOutputs(result.Outputs, "Mosaico GeoTIFF");
            string[] paths = result.Outputs.Select(output => output.Path).ToArray();
            owner.Log($"Mosaico concluído: {result.InputCount:N0} raster(s) em {result.Outputs.Length:N0} saída(s).");
            string details = string.Join("\n", result.Outputs.Select(output => $"{output.Path} · {output.Width:N0} × {output.Height:N0} · {output.Bands} banda(s)"));
            Ui.Alert("Mosaico concluído", $"Criado(s) {paths.Length:N0} GeoTIFF(s).\n\n{details}", Ui.MessageTone.Information);
        }
        finally { running = false; scroller.IsEnabled = true; run.IsEnabled = true; cancel.IsEnabled = false; }
    }

    private RasterMosaicOptions ReadOptions()
    {
        string sourceFolder = Path.GetFullPath(input.Text.Trim());
        string outputPath = Path.GetFullPath(output.Text.Trim());
        float? nodataValue = null;
        if (!string.IsNullOrWhiteSpace(nodata.Text))
        {
            if (!float.TryParse(nodata.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) || !float.IsFinite(parsed))
                throw new InvalidOperationException("NoData: informe um valor finito ou deixe vazio.");
            nodataValue = parsed;
        }
        double? resolutionValue = null;
        if (!string.IsNullOrWhiteSpace(resolution.Text))
        {
            if (!double.TryParse(resolution.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) || !double.IsFinite(parsed) || parsed <= 0)
                throw new InvalidOperationException("Resolução: informe um número positivo ou deixe vazio.");
            resolutionValue = parsed;
        }
        if (!int.TryParse(epsg.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int epsgValue) || epsgValue < 0)
            throw new InvalidOperationException("EPSG: informe um inteiro positivo ou 0 para manter as entradas sem CRS.");
        return new(sourceFolder, pattern.Text.Trim(), outputPath, batch.IsChecked == true, groupMarker.Text.Trim(),
            (RasterMosaicMethod)Math.Clamp(method.SelectedIndex, 0, 4), nodataValue, resolutionValue, epsgValue,
            (RasterMosaicResampling)Math.Clamp(resampling.SelectedIndex, 0, 3), overwrite.IsChecked == true);
    }
}

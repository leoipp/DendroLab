using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Dendro.Desktop;

internal sealed class RasterEpsgAssignmentView : DockPanel
{
    private readonly MainWindow owner;
    private readonly TextBox files = new() { IsReadOnly = true, MinHeight = 54, MaxHeight = 64, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBox output = Ui.Input(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GeoTIFF_com_EPSG"));
    private readonly TextBox epsg = Ui.Input("");
    private readonly CheckBox replaceExisting = new() { Content = "Substituir o EPSG dos arquivos selecionados que já tenham um código reconhecido" };
    private readonly CheckBox overwrite = new() { Content = "Sobrescrever cópias de saída existentes" };
    private readonly Button run = Ui.Button("Definir EPSG e salvar cópias", () => { }, Ui.ActionEmphasis.Primary);
    private readonly Button cancel = Ui.Button("Cancelar", () => { });
    private readonly ScrollViewer scroller;
    private string[] selectedFiles = [];
    private bool running;

    internal RasterEpsgAssignmentView(MainWindow owner)
    {
        this.owner = owner;
        var form = Ui.Form(); form.Children.Add(owner.ToolHeader("Definir EPSG de GeoTIFF"));
        Ui.Section(form, "Arquivos");
        Ui.Field(form, "GeoTIFFs selecionados", FileRow());
        Ui.AddHelp(form, "Adiciona um EPSG aos metadados das cópias GeoTIFF. O conteúdo dos pixels e as coordenadas não são reprojetados. Use o EPSG verdadeiro dos dados.");
        Ui.Field(form, "EPSG", epsg); epsg.Width = 210; epsg.HorizontalAlignment = HorizontalAlignment.Left;
        Ui.Field(form, "Pasta das cópias corrigidas", FolderRow());
        form.Children.Add(replaceExisting); form.Children.Add(overwrite);
        Ui.AddHelp(form, "Os originais são preservados. A saída é um GeoTIFF float32 sem compressão, compatível com o leitor GIS do DendroLab. O campo EPSG aceita 4326, 3857, UTM WGS84 (32601–32660/32701–32760) e SIRGAS 2000 / UTM 18S–25S (31978–31985).");
        scroller = (ScrollViewer)Ui.Scroll(form);
        var footer = Ui.IconActionFooter(run, cancel); DockPanel.SetDock(footer, Dock.Bottom); Children.Add(footer); Children.Add(scroller);
        run.Click += async (_, _) => await owner.Execute(RunAsync, keepToolEnabled: true);
        cancel.Click += (_, _) => owner.CancelCurrentOperation(); cancel.IsEnabled = false;
        Unloaded += (_, _) => { if (running) owner.CancelCurrentOperation(); };
    }

    private UIElement FileRow()
    {
        var row = new DockPanel { LastChildFill = true };
        var browse = Ui.IconButton("Selecionar GeoTIFFs", CommandIconKind.Open, BrowseFiles);
        browse.VerticalAlignment = VerticalAlignment.Center; browse.Margin = new Thickness(6, 0, 0, 0); DockPanel.SetDock(browse, Dock.Right);
        row.Children.Add(browse); row.Children.Add(files); return row;
    }

    private UIElement FolderRow()
    {
        var row = new DockPanel { LastChildFill = true };
        var browse = Ui.IconButton("Selecionar pasta de saída", CommandIconKind.Folder, () => { string? path = Ui.PickFolder(); if (path != null) output.Text = Path.GetFullPath(path); });
        browse.VerticalAlignment = VerticalAlignment.Center; browse.Margin = new Thickness(6, 0, 0, 0); DockPanel.SetDock(browse, Dock.Right);
        row.Children.Add(browse); row.Children.Add(output); return row;
    }

    private void BrowseFiles()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Selecionar GeoTIFFs sem EPSG",
            Filter = "GeoTIFF|*.tif;*.tiff",
            Multiselect = true,
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(owner) != true) return;
        selectedFiles = dialog.FileNames.Select(Path.GetFullPath).ToArray();
        files.Text = string.Join(Environment.NewLine, selectedFiles);
        if (selectedFiles.Length > 0 && Directory.Exists(Path.GetDirectoryName(selectedFiles[0])))
            output.Text = Path.Combine(Path.GetDirectoryName(selectedFiles[0])!, "GeoTIFF_com_EPSG");
    }

    private async Task RunAsync()
    {
        if (selectedFiles.Length == 0) throw new InvalidOperationException("Selecione um ou mais GeoTIFFs.");
        if (!int.TryParse(epsg.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int epsgCode)
            || !RasterEpsgAssignment.IsSupportedEpsg(epsgCode))
            throw new InvalidOperationException("Informe EPSG:4326, EPSG:3857, UTM WGS84 (32601–32660/32701–32760) ou SIRGAS 2000 / UTM 18S–25S (31978–31985).");
        string[] inputFiles = selectedFiles.ToArray();
        string outputFolder = output.Text.Trim();
        bool replace = replaceExisting.IsChecked == true;
        bool replaceOutput = overwrite.IsChecked == true;
        CancellationToken cancellationToken = owner.OperationCancellation;
        RasterEpsgAssignmentResult result = null!;
        running = true; scroller.IsEnabled = false; run.IsEnabled = false; cancel.IsEnabled = true;
        try
        {
            var progress = owner.StartTableOperation("Definindo EPSG dos GeoTIFFs…");
            result = await Task.Run(() => RasterEpsgAssignment.Run(inputFiles, outputFolder, epsgCode,
                replace, replaceOutput, progress, cancellationToken), cancellationToken);
            if (result.Outputs.Length > 0) await owner.RegisterRasterOutputs(result.Outputs, "Cópias GeoTIFF com EPSG");
            string details = string.Join(Environment.NewLine, result.Outputs.Select(item => item.Path)
                .Concat(result.Skipped.Select(item => "Ignorado: " + item))
                .Concat(result.Errors.Select(item => "Erro: " + item)));
            string summary = $"Corrigidos: {result.Outputs.Length:N0} · ignorados: {result.Skipped.Length:N0} · erros: {result.Errors.Length:N0}";
            Ui.Alert("Definir EPSG concluído", summary + (details.Length > 0 ? "\n\n" + details : ""),
                result.Errors.Length > 0 ? Ui.MessageTone.Warning : Ui.MessageTone.Information);
            owner.Log(summary);
        }
        finally { running = false; scroller.IsEnabled = true; run.IsEnabled = true; cancel.IsEnabled = false; }
    }
}

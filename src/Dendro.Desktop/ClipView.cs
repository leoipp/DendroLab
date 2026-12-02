using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Dendro.Core.Tabular;
using NetTopologySuite.Features;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO.Esri;
using NetTopologySuite.Operation.Union;
using NPoint = NetTopologySuite.Geometries.Point;

namespace Dendro.Desktop;

internal sealed record RasterShapeClipOptions(string ShapePath, int FieldIndex, string OutputFolder, bool Crop,
    bool AllTouched, string Prefix, string Suffix, float? NoData);

internal sealed class ClipView : DockPanel
{
    private readonly MainWindow owner;
    private readonly ComboBox input = new() { MinWidth = 240 };
    private readonly TextBox mask = Ui.Input("");
    private readonly ComboBox field = new() { MinWidth = 200, IsEnabled = false };
    private readonly TextBlock fieldLabel = Ui.Text("Campo DBF para nomear saídas raster");
    private readonly TextBlock outputLabel = Ui.Text("Pasta de saída");
    private readonly TextBox output = Ui.Input("");
    private readonly TextBox prefix = Ui.Input("");
    private readonly TextBox suffix = Ui.Input("");
    private readonly TextBox nodata = Ui.Input("");
    private readonly CheckBox crop = new() { Content = "Recortar à extensão de cada feição", IsChecked = true };
    private readonly CheckBox allTouched = new() { Content = "Incluir pixels tocados pela borda" };
    private readonly StackPanel rasterOptions = new();
    private readonly Button run = Ui.Button("Recortar", () => { }, Ui.ActionEmphasis.Primary);
    private readonly Button cancel = Ui.Button("Cancelar", () => { });
    private Button? outputBrowse;
    private readonly ScrollViewer scroller;
    private readonly string[] inputs;
    private bool outputWasChosen;
    private bool lastSourceWasRaster;
    private bool running;

    internal ClipView(MainWindow owner, string? selectedInput = null)
    {
        this.owner = owner;
        inputs = owner.Session.Files.Where(path => IsRaster(path) || Path.GetExtension(path).Equals(".shp", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (inputs.Length == 0) throw new InvalidOperationException("Adicione primeiro um raster ou shapefile ao projeto.");
        input.ItemsSource = inputs.Select(path => $"{owner.Session.ContentName(path)} — {path}").ToArray();
        int selectedIndex = selectedInput == null ? Array.FindIndex(inputs, IsRaster) : Array.FindIndex(inputs,
            path => string.Equals(path, selectedInput, StringComparison.OrdinalIgnoreCase));
        input.SelectedIndex = selectedIndex >= 0 ? selectedIndex : 0;
        lastSourceWasRaster = IsRaster(inputs[input.SelectedIndex]);
        input.SelectionChanged += (_, _) => UpdateInputMode();

        var form = Ui.Form();
        form.Children.Add(owner.ToolHeader("Clip"));
        Ui.Section(form, "Entradas");
        Ui.Field(form, "Camada de entrada", input);
        Ui.Field(form, "Shapefile de recorte (polígonos)", MaskRow());
        Ui.AddHelp(form, "Recorte um raster ou shapefile de pontos/polígonos usando os polígonos de outro shapefile. As camadas vetoriais precisam estar no mesmo sistema de coordenadas.");
        var fieldBlock = new StackPanel();
        fieldBlock.Children.Add(fieldLabel);
        fieldBlock.Children.Add(field);
        form.Children.Add(fieldBlock);
        Ui.Section(form, "Saída");
        form.Children.Add(outputLabel);
        form.Children.Add(OutputRow());
        rasterOptions.Margin = new Thickness(0, 8, 0, 0);
        Ui.Field(rasterOptions, "Prefixo dos arquivos", prefix);
        Ui.Field(rasterOptions, "Sufixo dos arquivos", suffix);
        Ui.Field(rasterOptions, "NoData de saída (opcional)", nodata);
        rasterOptions.Children.Add(crop);
        rasterOptions.Children.Add(allTouched);
        form.Children.Add(rasterOptions);
        Ui.AddHelp(form, "Rasters geram um GeoTIFF por polígono. Vetores geram um shapefile com as feições recortadas e seus atributos.");

        scroller = (ScrollViewer)Ui.Scroll(form);
        var footer = Ui.IconActionFooter(run, cancel);
        DockPanel.SetDock(footer, Dock.Bottom);
        Children.Add(footer);
        Children.Add(scroller);
        run.Click += async (_, _) => await owner.Execute(RunAsync, keepToolEnabled: true);
        cancel.Click += (_, _) => owner.CancelCurrentOperation();
        cancel.IsEnabled = false;
        Unloaded += (_, _) => { if (running) owner.CancelCurrentOperation(); };
        UpdateInputMode();
    }

    private static bool IsRaster(string path) => Path.GetExtension(path) is string extension
        && (extension.Equals(".asc", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".tif", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".tiff", StringComparison.OrdinalIgnoreCase));

    private UIElement MaskRow()
    {
        var row = new DockPanel { LastChildFill = true };
        var browse = Ui.IconButton("Selecionar shapefile de recorte", CommandIconKind.Open, BrowseMask);
        browse.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(browse, Dock.Right);
        row.Children.Add(browse);
        row.Children.Add(mask);
        return row;
    }

    private UIElement OutputRow()
    {
        output.IsReadOnly = true;
        var row = new DockPanel { LastChildFill = true };
        Button browse = outputBrowse = Ui.IconButton("Selecionar pasta de saída", CommandIconKind.Folder, BrowseOutput);
        browse.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(browse, Dock.Right);
        row.Children.Add(browse);
        row.Children.Add(output);
        return row;
    }

    private void UpdateInputMode()
    {
        if (input.SelectedIndex < 0) return;
        bool sourceIsRaster = IsRaster(inputs[input.SelectedIndex]);
        if (sourceIsRaster != lastSourceWasRaster) outputWasChosen = false;
        lastSourceWasRaster = sourceIsRaster;
        fieldLabel.Visibility = field.Visibility = sourceIsRaster ? Visibility.Visible : Visibility.Collapsed;
        rasterOptions.Visibility = sourceIsRaster ? Visibility.Visible : Visibility.Collapsed;
        outputLabel.Text = sourceIsRaster ? "Pasta de saída" : "Shapefile de saída";
        if (outputBrowse?.Content is CommandIcon icon) icon.Kind = sourceIsRaster ? CommandIconKind.Folder : CommandIconKind.SaveAs;
        if (outputBrowse != null) outputBrowse.ToolTip = sourceIsRaster ? "Selecionar pasta de saída" : "Selecionar shapefile de saída";
        if (!outputWasChosen)
        {
            string resolved = owner.Session.Resolve(inputs[input.SelectedIndex]);
            output.Text = sourceIsRaster
                ? Path.Combine(Path.GetDirectoryName(resolved) ?? Environment.CurrentDirectory, Path.GetFileNameWithoutExtension(resolved) + "_recortes")
                : Path.Combine(Path.GetDirectoryName(resolved) ?? Environment.CurrentDirectory, Path.GetFileNameWithoutExtension(resolved) + "_clip.shp");
        }
    }

    private void BrowseOutput()
    {
        if (input.SelectedIndex < 0) return;
        if (IsRaster(inputs[input.SelectedIndex]))
        {
            string? folder = Ui.PickFolder();
            if (folder != null) output.Text = Path.GetFullPath(folder);
        }
        else
        {
            var picker = new SaveFileDialog { Title = "Salvar shapefile recortado", Filter = "Shapefile (*.shp)|*.shp", FileName = Path.GetFileName(output.Text), DefaultExt = ".shp", AddExtension = true, OverwritePrompt = true };
            if (picker.ShowDialog(owner) == true) output.Text = Path.GetFullPath(picker.FileName);
        }
        if (!IsRaster(inputs[input.SelectedIndex]) && !Path.GetExtension(output.Text).Equals(".shp", StringComparison.OrdinalIgnoreCase))
            output.Text = Path.ChangeExtension(output.Text, ".shp");
        outputWasChosen = true;
    }

    private async void BrowseMask()
    {
        var picker = new OpenFileDialog { Title = "Selecionar shapefile de recorte", Filter = "Shapefile (*.shp)|*.shp", CheckFileExists = true };
        if (picker.ShowDialog(owner) != true) return;
        string path = Path.GetFullPath(picker.FileName);
        try
        {
            var result = await Task.Run(() =>
            {
                var layer = ShapefileReader.Read(path, Path.GetFileNameWithoutExtension(path));
                if (layer.Features.Length == 0 || layer.Features.Any(feature => feature.Type != 5))
                    throw new InvalidDataException("O shapefile de recorte precisa conter apenas polígonos.");
                string dbfPath = Path.ChangeExtension(path, ".dbf");
                var fields = File.Exists(dbfPath) ? DbfTable.Read(dbfPath).Fields.Select(item => item.Name).ToArray() : [];
                return fields;
            });
            mask.Text = path;
            field.ItemsSource = result;
            field.SelectedIndex = result.Length > 0 ? 0 : -1;
            field.IsEnabled = result.Length > 0;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            Ui.Alert("Shapefile de recorte inválido", ex.Message, Ui.MessageTone.Error);
        }
    }

    private async Task RunAsync()
    {
        if (input.SelectedIndex < 0) throw new InvalidOperationException("Selecione a camada de entrada.");
        string sourcePath = inputs[input.SelectedIndex];
        if (!File.Exists(owner.Session.Resolve(sourcePath))) throw new InvalidOperationException("A camada de entrada não foi encontrada.");
        if (!File.Exists(mask.Text)) throw new InvalidOperationException("Selecione um shapefile de recorte existente.");
        if (string.Equals(Path.GetFullPath(mask.Text), Path.GetFullPath(owner.Session.Resolve(sourcePath)), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("A camada de entrada não pode ser a mesma do shapefile de recorte.");
        if (string.IsNullOrWhiteSpace(output.Text)) throw new InvalidOperationException("Selecione uma saída.");

        string shapePath = Path.GetFullPath(mask.Text);
        string outputPath = Path.GetFullPath(output.Text);
        running = true;
        scroller.IsEnabled = false;
        run.IsEnabled = false;
        cancel.IsEnabled = true;
        try
        {
            if (IsRaster(sourcePath))
            {
                if (field.SelectedIndex < 0) throw new InvalidOperationException("O shapefile de recorte precisa ter um campo DBF para nomear as saídas raster.");
                float? nodataValue = null;
                if (!string.IsNullOrWhiteSpace(nodata.Text))
                {
                    if (!float.TryParse(nodata.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) || !float.IsFinite(parsed))
                        throw new InvalidOperationException("NoData inválido. Informe um valor numérico finito ou deixe o campo vazio.");
                    nodataValue = parsed;
                }
                var options = new RasterShapeClipOptions(shapePath, field.SelectedIndex, outputPath,
                    crop.IsChecked == true, allTouched.IsChecked == true, prefix.Text, suffix.Text, nodataValue);
                await owner.RunRasterShapeClip(sourcePath, options);
            }
            else
            {
                string resolvedSource = owner.Session.Resolve(sourcePath);
                if (string.Equals(outputPath, resolvedSource, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Escolha uma saída diferente da camada de entrada.");
                var progress = owner.StartTableOperation("Recortando camada vetorial…");
                progress.Report(new TableProgress(5, "Intersectando feições com o polígono de recorte…"));
                var result = await Task.Run(() => VectorShapeClipper.Clip(resolvedSource, shapePath, outputPath), owner.OperationCancellation);
                progress.Report(new TableProgress(90, "Registrando shapefile de saída…"));
                await owner.RegisterVectorOutput(outputPath, sourcePath);
                progress.Report(new TableProgress(100, "Clip concluído."));
                Ui.Alert("Clip concluído", $"Foram salvas {result:N0} feições no shapefile:\n{outputPath}", Ui.MessageTone.Information);
            }
        }
        finally { running = false; scroller.IsEnabled = true; run.IsEnabled = true; cancel.IsEnabled = false; }
    }
}

internal static class VectorShapeClipper
{
    internal static int Clip(string sourcePath, string maskPath, string outputPath)
    {
        EnsureSameProjection(sourcePath, maskPath);
        var maskFeatures = Shapefile.ReadAllFeatures(maskPath).ToArray();
        if (maskFeatures.Length == 0 || maskFeatures.Any(feature => feature.Geometry is not (Polygon or MultiPolygon)))
            throw new InvalidDataException("O shapefile de recorte precisa conter apenas polígonos.");
        Geometry maskGeometry = UnaryUnionOp.Union(maskFeatures.Select(feature => feature.Geometry).ToArray());
        var sourceFeatures = Shapefile.ReadAllFeatures(sourcePath).ToArray();
        if (sourceFeatures.Length == 0) throw new InvalidDataException("A camada de entrada não contém feições.");
        GeometryFactory factory = sourceFeatures[0].Geometry.Factory;
        var clipped = new List<IFeature>();
        foreach (IFeature feature in sourceFeatures)
        {
            Geometry geometry = feature.Geometry;
            Geometry? result = geometry switch
            {
                NPoint or MultiPoint => ClipPoints(geometry, maskGeometry, factory),
                Polygon or MultiPolygon => ClipPolygons(geometry, maskGeometry, factory),
                _ => throw new NotSupportedException("O Clip vetorial aceita camadas de pontos ou polígonos.")
            };
            if (result == null || result.IsEmpty) continue;
            var attributes = new AttributesTable();
            foreach (string name in feature.Attributes.GetNames()) attributes.Add(name, feature.Attributes[name]);
            clipped.Add(new Feature(result, attributes));
        }
        if (clipped.Count == 0) throw new InvalidDataException("Nenhuma feição de entrada intersecta os polígonos de recorte.");
        string fullOutput = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullOutput)!);
        if (new[] { ".shp", ".shx", ".dbf", ".prj", ".cpg" }.Any(extension =>
            string.Equals(Path.ChangeExtension(fullOutput, extension), sourcePath, StringComparison.OrdinalIgnoreCase)
            || string.Equals(Path.ChangeExtension(fullOutput, extension), maskPath, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("A saída não pode substituir a camada de entrada nem o shapefile de recorte.");
        foreach (string extension in new[] { ".shp", ".shx", ".dbf", ".prj", ".cpg" })
        {
            string old = Path.ChangeExtension(fullOutput, extension);
            if (File.Exists(old)) File.Delete(old);
        }
        Shapefile.WriteAllFeatures(clipped, fullOutput);
        foreach (string extension in new[] { ".prj", ".cpg" })
        {
            string sidecar = Path.ChangeExtension(sourcePath, extension);
            if (File.Exists(sidecar)) File.Copy(sidecar, Path.ChangeExtension(fullOutput, extension), true);
        }
        return clipped.Count;
    }

    private static Geometry? ClipPoints(Geometry source, Geometry mask, GeometryFactory factory)
    {
        if (source is NPoint) return mask.Covers(source) ? source : null;
        var multiPoint = (MultiPoint)source;
        var inside = Enumerable.Range(0, multiPoint.NumGeometries).Select(multiPoint.GetGeometryN).Cast<NPoint>()
            .Where(point => mask.Covers(point)).ToArray();
        if (inside.Length == 0) return null;
        return factory.CreateMultiPoint(inside);
    }

    private static Geometry? ClipPolygons(Geometry source, Geometry mask, GeometryFactory factory)
    {
        Geometry intersection = source.Intersection(mask);
        var polygons = new List<Polygon>();
        CollectPolygons(intersection, polygons);
        return polygons.Count switch { 0 => null, 1 => polygons[0], _ => factory.CreateMultiPolygon(polygons.ToArray()) };
    }

    private static void CollectPolygons(Geometry geometry, List<Polygon> output)
    {
        if (geometry is Polygon polygon) output.Add(polygon);
        else if (geometry is GeometryCollection collection)
            foreach (Geometry nested in collection.Geometries) CollectPolygons(nested, output);
    }

    private static void EnsureSameProjection(string sourcePath, string maskPath)
    {
        string sourcePrj = Path.ChangeExtension(sourcePath, ".prj"), maskPrj = Path.ChangeExtension(maskPath, ".prj");
        if (File.Exists(sourcePrj) != File.Exists(maskPrj))
            throw new InvalidDataException("As duas camadas precisam informar o mesmo sistema de coordenadas.");
        if (!File.Exists(sourcePrj)) return;
        static string Normalize(string path) => string.Concat(File.ReadAllText(path).Where(character => !char.IsWhiteSpace(character))).ToUpperInvariant();
        if (!string.Equals(Normalize(sourcePrj), Normalize(maskPrj), StringComparison.Ordinal))
            throw new InvalidDataException("As duas camadas precisam estar no mesmo sistema de coordenadas. Reprojete uma delas antes do Clip.");
    }
}

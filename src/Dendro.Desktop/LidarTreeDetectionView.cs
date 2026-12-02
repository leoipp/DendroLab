using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Dendro.Core.Tabular;

namespace Dendro.Desktop;

internal sealed class LidarTreeDetectionView : DockPanel
{
    private readonly MainWindow owner;
    private readonly TextBox input = Ui.Input(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
    private readonly TextBox output = Ui.Input(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ARVORES_LIDAR"));
    private readonly TextBox epsg = Ui.Input("31983"), grid = Ui.Input("0.25"), percentile = Ui.Input("85"), radius = Ui.Input("0.45"), sigma = Ui.Input("0.25"), nms = Ui.Input("2.25"), minHeight = Ui.Input("9"), minPoints = Ui.Input("3"), blockSize = Ui.Input("100"), buffer = Ui.Input("3");
    private readonly ComboBox algorithm = new() { MinWidth = 250, ItemsSource = new[] { "P85 + NMS (GRID SEARCH)", "Janela variável (Popescu & Wynne)", "Picos 3D + espaçamento (inspirado em Li 2012)" }, SelectedIndex = 0 };
    private readonly CheckBox recursive = new() { Content = "Incluir subpastas" };
    private readonly Button run = Ui.Button("Executar", () => { }, Ui.ActionEmphasis.Primary), cancel = Ui.Button("Cancelar", () => { });
    private ScrollViewer? scroller;
    private bool running;

    internal LidarTreeDetectionView(MainWindow owner)
    {
        this.owner = owner;
        var form = Ui.Form(); form.Children.Add(owner.ToolHeader("Detecção de árvores individuais — LiDAR"));
        Ui.Section(form, "Arquivos");
        Ui.Field(form, "Pasta com arquivos LAS/LAZ", FolderRow(input, "Selecionar…"));
        Ui.AddHelp(form, "Detecta ápices em nuvens LAS/LAZ normalizadas usando superfície P85, suavização gaussiana e supressão não máxima. A leitura LAZ é feita diretamente por uma biblioteca nativa empacotada com o DENDRO; não requer LAStools. O Z deve ser altura normalizada em metros.");
        Ui.Field(form, "Pasta de saída", FolderRow(output, "Selecionar…"));
        Ui.Field(form, "EPSG das coordenadas (0 = sem CRS)", epsg); form.Children.Add(recursive);
        Ui.Section(form, "Parâmetros do modelo");
        Ui.Field(form, "Algoritmo de detecção", algorithm);
        Ui.Field(form, "Tamanho da grade (m)", grid); Ui.Field(form, "Percentil da superfície", percentile);
        Ui.Field(form, "Raio de vizinhança (m)", radius); Ui.Field(form, "Sigma gaussiano (pixels)", sigma);
        Ui.Field(form, "Distância NMS (m)", nms); Ui.Field(form, "Altura mínima normalizada (m)", minHeight);
        Ui.Field(form, "Mínimo de pontos por célula", minPoints);
        Ui.Section(form, "Processamento em blocos");
        Ui.Field(form, "Tamanho do bloco (m)", blockSize); Ui.Field(form, "Buffer do bloco (m)", buffer);
        Ui.AddHelp(form, "P85 + NMS reproduz a configuração selecionada no GRID SEARCH. Janela variável adapta a separação ao porte do ápice. Pontos 3D + espaçamento aplica busca de máximos e espaçamento adaptativo diretamente às coordenadas, sem rasterizar. Os métodos têm pressupostos diferentes; compare o resultado com árvores de referência da área antes de usar em inventário.");
        Ui.AddHelp(form, "Saídas: shapefile de pontos 3D com CRS e atributos, GeoJSON 3D, CSV das árvores e resumo por arquivo. Com projeto aberto, o shapefile é adicionado ao mapa. Os pontos são lidos diretamente do LAS/LAZ e distribuídos em arquivos temporários por bloco; apenas um bloco é carregado em memória de cada vez. O limite é 2 milhões de pontos filtrados por bloco: reduza o tamanho do bloco se esse limite for atingido.");
        scroller = (ScrollViewer)Ui.Scroll(form); var footer = Ui.IconActionFooter(run, cancel); DockPanel.SetDock(footer, Dock.Bottom); Children.Add(footer); Children.Add(scroller);
        run.Click += async (_, _) => await owner.Execute(RunAsync, keepToolEnabled: true);
        cancel.Click += (_, _) => owner.CancelCurrentOperation(); cancel.IsEnabled = false;
        Unloaded += (_, _) => { if (running) owner.CancelCurrentOperation(); };
    }

    private UIElement FolderRow(TextBox field, string label)
    {
        var row = new DockPanel { LastChildFill = true };
        var browse = Ui.IconButton("Selecionar pasta", CommandIconKind.Folder, () => { string? selected = Ui.PickFolder(); if (selected != null) field.Text = Path.GetFullPath(selected); });
        DockPanel.SetDock(browse, Dock.Right); browse.Margin = new Thickness(6, 0, 0, 0); row.Children.Add(browse); row.Children.Add(field); return row;
    }

    private async Task RunAsync()
    {
        LidarTreeDetectionOptions options = ReadOptions(); running = true; if (scroller != null) scroller.IsEnabled = false; run.IsEnabled = false; cancel.IsEnabled = true;
        try
        {
            var progress = owner.StartTableOperation("Detecção de árvores LiDAR…");
            bool ok = await LidarTreeDetection.RunAsync(options, new Progress<string>(owner.Log),
                new Progress<int>(v => progress.Report(new TableProgress(v, "Detecção de árvores LiDAR…"))), owner.OperationCancellation);
            string shapefile = Path.Combine(options.OutputFolder, "ARVORES_LIDAR_ITS.shp");
            if (owner.Session.IsOpen) await owner.RegisterVectorOutput(shapefile, shapefile);
            else owner.Log($"Shapefile de árvores salvo: {shapefile}");
            owner.Log(ok ? "Detecção ITS concluída." : "Detecção ITS concluída com falhas em alguns arquivos; confira o resumo.");
        }
        finally { running = false; if (scroller != null) scroller.IsEnabled = true; run.IsEnabled = true; cancel.IsEnabled = false; }
    }

    private LidarTreeDetectionOptions ReadOptions()
    {
        static double Number(TextBox field, string label, double min, bool inclusive = false)
        { string raw = field.Text.Trim().Replace(',', '.'); if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !double.IsFinite(v) || (inclusive ? v < min : v <= min)) throw new InvalidOperationException($"{label}: informe um valor {(inclusive ? "maior ou igual" : "maior")} a {min}."); return v; }
        static int Integer(TextBox field, string label, int min = 0)
        { if (!int.TryParse(field.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) || v < min) throw new InvalidOperationException($"{label}: informe um inteiro maior ou igual a {min}."); return v; }
        return new(input.Text.Trim(), output.Text.Trim(), Integer(epsg, "EPSG"), recursive.IsChecked == true,
            Number(grid, "Tamanho da grade", 0), Integer(percentile, "Percentil", 1), Number(radius, "Raio", 0), Number(sigma, "Sigma", 0, true),
            Number(nms, "Distância NMS", 0), Number(minHeight, "Altura mínima", 0, true), Integer(minPoints, "Mínimo de pontos", 1),
            Number(blockSize, "Tamanho do bloco", 0), Number(buffer, "Buffer", 0, true), algorithm.SelectedIndex switch
            { 1 => LidarTreeAlgorithm.VariableWindowLocalMax, 2 => LidarTreeAlgorithm.PointCloudSpacing, _ => LidarTreeAlgorithm.PercentileSurfaceNms });
    }
}

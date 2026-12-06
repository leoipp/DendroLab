using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Dendro.Core.Tabular;

namespace Dendro.Desktop;

internal sealed class LidarPipelineView : DockPanel
{
    private readonly MainWindow owner;
    private readonly TextBox workBase = Ui.Input(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
    private readonly TextBox inputSubfolder = Ui.Input("NP");
    private readonly ListBox projects = new() { Height = 130, SelectionMode = SelectionMode.Extended };
    private readonly TextBox buffer = Ui.Input("50"), noiseStep = Ui.Input("100"), isolated = Ui.Input("5"), dtmResolution = Ui.Input("1"), density = Ui.Input("5"), gridResolution = Ui.Input("17");
    private readonly CheckBox cubicEnabled = new() { Content = "Gerar média cúbica por arquivo XYZ" };
    private readonly TextBox cubicCell = Ui.Input("17"), cubicEpsg = Ui.Input("0"), cubicMin = Ui.Input("1"), cubicSuffix = Ui.Input("_CUB");
    private readonly ComboBox cubicFormat = FormatCombo();
    private readonly CheckBox stdEnabled = new() { Content = "Gerar desvio padrão por arquivo XYZ" };
    private readonly TextBox stdCell = Ui.Input("17"), stdEpsg = Ui.Input("0"), stdMin = Ui.Input("2"), stdSuffix = Ui.Input("_STDDEV");
    private readonly ComboBox stdFormat = FormatCombo();
    private readonly CheckBox convertTiff = new() { Content = "Converter todos os ASCII do pipeline para GeoTIFF" };
    private readonly TextBox tiffEpsg = Ui.Input("0");
    private readonly CheckBox mosaicEnabled = new() { Content = "Mosaicar GeoTIFFs ao final do pipeline" };
    private readonly TextBox mosaicSuffixes = Ui.Input("");
    private readonly TextBox mosaicEpsg = Ui.Input("0");
    private readonly ComboBox mosaicMethod = new() { MinWidth = 220, ItemsSource = new[] { "first — primeiro válido", "last — último válido", "max — maior valor", "min — menor valor", "mean — média nas sobreposições" }, SelectedIndex = 0 };
    private readonly CheckBox treeEnabled = new() { Content = "Detectar árvores individuais após normalizar as nuvens" };
    private readonly StackPanel treeSettings = new() { Visibility = Visibility.Collapsed };
    private readonly TextBox treeEpsg = Ui.Input("31983"), treeGrid = Ui.Input("0,25"), treeMinimumHeight = Ui.Input("9"), treeNmsDistance = Ui.Input("2,25"), treeBlockSize = Ui.Input("100");
    private readonly TextBox treeBlockBuffer = Ui.Input("8");
    private readonly ComboBox treeAlgorithm = new() { MinWidth = 260, ItemsSource = new[] { "P85 + NMS", "Janela variável (Popescu & Wynne)", "Picos 3D + espaçamento" }, SelectedIndex = 0 };
    private readonly CheckBox cleanupEnabled = new() { Content = "Ao terminar cada projeto, remover intermediários e manter os GeoTIFFs e, se gerado, o shapefile de árvores" };
    private readonly Button run = Ui.Button("Executar", () => { }, Ui.ActionEmphasis.Primary);
    private readonly Button cancel = Ui.Button("Cancelar", () => { });
    private ScrollViewer? formScroller;
    private FrameworkElement? tiffEpsgField;

    internal LidarPipelineView(MainWindow owner)
    {
        this.owner = owner;
        var form = Ui.Form();
        form.Children.Add(owner.ToolHeader("Pré-processamento LiDAR"));
        Ui.Section(form, "Configuração do processamento");
        var folderRow = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 8, 0, 2) };
        var browse = Ui.IconButton("Selecionar pasta-base", CommandIconKind.Folder, ChooseWorkBase); DockPanel.SetDock(browse, Dock.Right); browse.Margin = new Thickness(6, 0, 0, 0); folderRow.Children.Add(browse); folderRow.Children.Add(workBase);
        Ui.Field(form, "Pasta-base (cada projeto é uma subpasta)", folderRow);
        Ui.AddHelp(form, "Executa o pipeline LAStools por projeto: catálogo, divisão em tiles, remoção de ruído, classificação do terreno, DTM, redução de densidade, normalização, CHM, DSM e métricas. O caminho dos executáveis é definido em Configurações > Ferramentas LiDAR.");
        var refresh = Ui.Button("Atualizar projetos", RefreshProjects, Ui.ActionEmphasis.Secondary, size: Ui.ActionSize.Small);
        var selectSelected = Ui.Button("Marcar selecionados", () => SetSelectedProjects(true), Ui.ActionEmphasis.Secondary, size: Ui.ActionSize.Small);
        var deselectSelected = Ui.Button("Desmarcar selecionados", () => SetSelectedProjects(false), Ui.ActionEmphasis.Secondary, size: Ui.ActionSize.Small);
        var selectAll = Ui.Button("Marcar todos", () => SetAllProjects(true), Ui.ActionEmphasis.Secondary, size: Ui.ActionSize.Small);
        var deselectAll = Ui.Button("Desmarcar todos", () => SetAllProjects(false), Ui.ActionEmphasis.Secondary, size: Ui.ActionSize.Small);
        var projectActions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 4) };
        projectActions.Children.Add(refresh); projectActions.Children.Add(selectSelected); projectActions.Children.Add(deselectSelected);
        projectActions.Children.Add(selectAll); projectActions.Children.Add(deselectAll); form.Children.Add(projectActions);
        Ui.Field(form, "Projetos (marque um ou mais)", projects);
        Ui.AddHelp(form, "Selecione linhas com Ctrl ou Shift e use Marcar selecionados ou Desmarcar selecionados. As caixas individuais e as ações para todos continuam disponíveis.");
        Ui.Field(form, "Subpasta de arquivos LAS/LAZ originais dentro de cada projeto", inputSubfolder);

        Ui.Section(form, "Parâmetros do pipeline");
        Ui.Field(form, "Buffer de tiling (m)", buffer); Ui.Field(form, "Passo do filtro de ruído (m)", noiseStep);
        Ui.Field(form, "Mínimo de vizinhos para não marcar como ruído", isolated); Ui.Field(form, "Resolução do DTM (m)", dtmResolution);
        Ui.Field(form, "Densidade alvo para thinning (pontos/m²)", density); Ui.Field(form, "Resolução das métricas de dossel (m)", gridResolution);

        Ui.Section(form, "Saídas opcionais");
        var cubicSettings = new StackPanel { Visibility = Visibility.Collapsed };
        AddMetricFields(cubicSettings, "Média cúbica", cubicCell, cubicEpsg, cubicFormat, cubicMin, cubicSuffix);
        cubicEnabled.Checked += (_, _) => cubicSettings.Visibility = Visibility.Visible;
        cubicEnabled.Unchecked += (_, _) => cubicSettings.Visibility = Visibility.Collapsed;
        form.Children.Add(cubicEnabled); form.Children.Add(cubicSettings);
        var stdSettings = new StackPanel { Visibility = Visibility.Collapsed };
        AddMetricFields(stdSettings, "Desvio padrão", stdCell, stdEpsg, stdFormat, stdMin, stdSuffix);
        stdEnabled.Checked += (_, _) => stdSettings.Visibility = Visibility.Visible;
        stdEnabled.Unchecked += (_, _) => stdSettings.Visibility = Visibility.Collapsed;
        form.Children.Add(stdEnabled); form.Children.Add(stdSettings);
        convertTiff.Checked += (_, _) => tiffEpsgField!.Visibility = Visibility.Visible;
        convertTiff.Unchecked += (_, _) => tiffEpsgField!.Visibility = Visibility.Collapsed;
        form.Children.Add(convertTiff);
        tiffEpsgField = (FrameworkElement)Ui.Field(form, "EPSG da conversão ASCII → GeoTIFF (0 = sem CRS)", tiffEpsg);
        tiffEpsgField.Visibility = Visibility.Collapsed;
        Ui.AddHelp(form, "A conversão interna gera float32 sem compressão. Informe o EPSG para atribuir um CRS; 0 mantém o raster sem CRS. Média cúbica e desvio padrão são calculados internamente em C#.");

        var mosaicSettings = new StackPanel { Visibility = Visibility.Collapsed };
        Ui.Field(mosaicSettings, "Sufixo(s) final(is) (separados por vírgula ou ponto e vírgula)", mosaicSuffixes);
        Ui.Field(mosaicSettings, "Sobreposição", mosaicMethod);
        Ui.Field(mosaicSettings, "EPSG se os TIFs não tiverem CRS (0 = não atribuir)", mosaicEpsg);
        Ui.AddHelp(mosaicSettings, "Ex.: p90;max. O app procura os sufixos após o último sublinhado, dentro de cada pasta, e mosaica cada grupo com pelo menos dois TIFs. Deixe vazio para usar todos os sufixos encontrados. O EPSG informado só define o CRS dos TIFs sem CRS; não reprojeta coordenadas. Os mosaicos *_mosaic.tif são gravados na própria pasta dos tiles; os originais são mantidos.");
        mosaicEnabled.Checked += (_, _) => mosaicSettings.Visibility = Visibility.Visible;
        mosaicEnabled.Unchecked += (_, _) => mosaicSettings.Visibility = Visibility.Collapsed;
        form.Children.Add(mosaicEnabled); form.Children.Add(mosaicSettings);

        Ui.Section(form, "Árvores individuais e limpeza do projeto");
        treeEnabled.Checked += (_, _) => treeSettings.Visibility = Visibility.Visible;
        treeEnabled.Unchecked += (_, _) => treeSettings.Visibility = Visibility.Collapsed;
        form.Children.Add(treeEnabled);
        Ui.Field(treeSettings, "Algoritmo", treeAlgorithm);
        Ui.Field(treeSettings, "EPSG das coordenadas de saída", treeEpsg);
        Ui.Field(treeSettings, "Tamanho da grade P85 (m)", treeGrid);
        Ui.Field(treeSettings, "Altura mínima da árvore (m)", treeMinimumHeight);
        Ui.Field(treeSettings, "Distância mínima entre árvores (m)", treeNmsDistance);
        Ui.Field(treeSettings, "Tamanho do bloco ITS (m)", treeBlockSize);
        Ui.Field(treeSettings, "Buffer dos blocos ITS (m)", treeBlockBuffer);
        Ui.AddHelp(treeSettings, "A detecção usa as nuvens normalizadas de 06norm e roda dentro do pipeline. O shapefile final fica em 10trees. O buffer deve ser ≥ 8 m para o algoritmo de janela variável; para P85 + NMS, use pelo menos a distância NMS + 0,45 m.");
        form.Children.Add(treeSettings);
        form.Children.Add(cleanupEnabled);
        Ui.AddHelp(form, "A limpeza atua apenas nas pastas geradas pelo pipeline (00info a 10trees). Mantém as nuvens originais na subpasta de entrada, todos os .tif/.tiff das pastas do pipeline e os componentes do shapefile de árvores se a detecção estiver habilitada. Remove arquivos temporários, LAZ intermediários, ASCII, TXT, CSV e GeoJSON gerados nessas pastas.");

        formScroller = (ScrollViewer)Ui.Scroll(form);
        var footer = Ui.IconActionFooter(run, cancel);
        DockPanel.SetDock(footer, Dock.Bottom);
        Children.Add(footer);
        Children.Add(formScroller);
        run.Click += async (_, _) => await owner.Execute(RunPipelineAsync, keepToolEnabled: true);
        cancel.Click += (_, _) => owner.CancelCurrentOperation();
        cancel.IsEnabled = false;
        RefreshProjects();
    }

    private void ChooseWorkBase()
    {
        string? selected = Ui.PickFolder(); if (selected == null) return;
        workBase.Text = Path.GetFullPath(selected); RefreshProjects();
    }

    private void RefreshProjects()
    {
        projects.Items.Clear();
        try
        {
            if (!Directory.Exists(workBase.Text.Trim())) return;
            foreach (string folder in Directory.EnumerateDirectories(workBase.Text.Trim()).OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase))
                projects.Items.Add(new CheckBox { Content = Path.GetFileName(folder), Tag = folder, Margin = new Thickness(4, 2, 4, 2) });
        }
        catch (Exception ex) { owner.Log("Não foi possível listar projetos: " + ex.Message); }
    }

    private void SetAllProjects(bool selected)
    {
        foreach (CheckBox item in projects.Items.OfType<CheckBox>()) item.IsChecked = selected;
    }

    private void SetSelectedProjects(bool selected)
    {
        foreach (CheckBox item in projects.SelectedItems.OfType<CheckBox>()) item.IsChecked = selected;
    }

    private async Task RunPipelineAsync()
    {
        LidarPipelineOptions options = ReadOptions();
        if (formScroller != null) formScroller.IsEnabled = false;
        run.IsEnabled = false; cancel.IsEnabled = true;
        try
        {
            var progress = owner.StartTableOperation("Pré-processamento LiDAR…");
            var log = new Progress<string>(owner.Log);
            var pct = new Progress<int>(value => progress.Report(new TableProgress(value, "Pré-processamento LiDAR…")));
            bool success = await LidarPipelineRunner.RunAsync(options, log, pct, owner.OperationCancellation);
            if (options.DetectTrees && owner.Session.IsOpen)
            {
                foreach (string project in options.Projects)
                {
                    string shapefile = Path.Combine(options.WorkBase, project, "10trees", "ARVORES_LIDAR_ITS.shp");
                    if (!File.Exists(shapefile)) continue;
                    try { await owner.RegisterVectorOutput(shapefile, shapefile); }
                    catch (Exception ex) { owner.Log($"Árvores detectadas, mas não foi possível adicionar {shapefile} ao mapa: {ex.Message}"); }
                }
            }
            owner.Log(success ? "Pipeline LiDAR concluído." : "Pipeline LiDAR finalizado com falhas; confira o histórico.");
        }
        finally
        {
            if (formScroller != null) formScroller.IsEnabled = true;
            run.IsEnabled = true; cancel.IsEnabled = false;
        }
    }

    private LidarPipelineOptions ReadOptions()
    {
        string[] selected = projects.Items.Cast<CheckBox>().Where(item => item.IsChecked == true).Select(item => item.Content?.ToString() ?? "").Where(name => name.Length > 0).ToArray();
        int ReadInt(TextBox field, string name, int min = 0)
        {
            if (!int.TryParse(field.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) || value < min) throw new InvalidOperationException($"{name}: informe um inteiro maior ou igual a {min}.");
            return value;
        }
        double ReadDouble(TextBox field, string name, double min, bool inclusive = false)
        {
            string text = field.Text.Trim().Replace(',', '.');
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value) || (inclusive ? value < min : value <= min)) throw new InvalidOperationException($"{name}: informe um valor {(inclusive ? "maior ou igual" : "maior")} a {min}.");
            return value;
        }
        LidarMetricPipelineOptions Metric(TextBox cell, TextBox epsg, ComboBox format, TextBox min, TextBox suffix, int required)
        {
            return new(ReadDouble(cell, "Tamanho da célula", 0), ReadInt(epsg, "EPSG", 0), (LidarRasterFormat)(format.SelectedIndex), Math.Max(required, ReadInt(min, "Mínimo de pontos", required)), suffix.Text);
        }
        int epsg = ReadInt(tiffEpsg, "EPSG da conversão", 0);
        int mosaicEpsgValue = ReadInt(mosaicEpsg, "EPSG do mosaico", 0);
        string[] selectedSuffixes = mosaicSuffixes.Text.Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(value => value.TrimStart('_')).Where(value => value.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (selectedSuffixes.Any(value => value.Any(ch => ch is '/' or '\\' or '*' or '?' or ':' or '"' or '<' or '>' or '|')))
            throw new InvalidOperationException("Os sufixos podem conter apenas texto do nome do arquivo, sem curingas ou separadores de pasta.");
        LidarTreeDetectionOptions treeOptions = treeEnabled.IsChecked == true
            ? new LidarTreeDetectionOptions("", "", ReadInt(treeEpsg, "EPSG das árvores"), false,
                GridSize: ReadDouble(treeGrid, "Tamanho da grade ITS", 0),
                NmsDistance: ReadDouble(treeNmsDistance, "Distância mínima entre árvores", 0),
                MinimumHeight: ReadDouble(treeMinimumHeight, "Altura mínima da árvore", 0, true),
                BlockSize: ReadDouble(treeBlockSize, "Tamanho do bloco ITS", 0),
                BlockBuffer: ReadDouble(treeBlockBuffer, "Buffer dos blocos ITS", 0, true),
                Algorithm: treeAlgorithm.SelectedIndex switch
                {
                    1 => LidarTreeAlgorithm.VariableWindowLocalMax,
                    2 => LidarTreeAlgorithm.PointCloudSpacing,
                    _ => LidarTreeAlgorithm.PercentileSurfaceNms,
                })
            : new LidarTreeDetectionOptions("", "", 0, false);
        return new(LidarToolPreferences.Current.S("lastools_path"), workBase.Text.Trim(), inputSubfolder.Text.Trim(), selected,
            ReadInt(buffer, "Buffer", 0), ReadInt(noiseStep, "Passo do filtro", 1), ReadInt(isolated, "Mínimo de vizinhos", 1), ReadInt(dtmResolution, "Resolução do DTM", 1),
            ReadDouble(density, "Densidade alvo", 0), ReadInt(gridResolution, "Resolução das métricas", 1),
            cubicEnabled.IsChecked == true, Metric(cubicCell, cubicEpsg, cubicFormat, cubicMin, cubicSuffix, 1),
            stdEnabled.IsChecked == true, Metric(stdCell, stdEpsg, stdFormat, stdMin, stdSuffix, 2), convertTiff.IsChecked == true, epsg,
            mosaicEnabled.IsChecked == true, selectedSuffixes, (RasterMosaicMethod)Math.Clamp(mosaicMethod.SelectedIndex, 0, 4), mosaicEpsgValue,
            treeEnabled.IsChecked == true, treeOptions, cleanupEnabled.IsChecked == true);
    }

    private static ComboBox FormatCombo() => new() { MinWidth = 180, ItemsSource = new[] { "GeoTIFF", "ASCII (.asc)", "GeoTIFF + ASCII" }, SelectedIndex = 0 };
    private static void AddMetricFields(Panel panel, string label, TextBox cell, TextBox epsg, ComboBox format, TextBox min, TextBox suffix)
    {
        Ui.Field(panel, $"{label}: tamanho de célula (m)", cell); Ui.Field(panel, $"{label}: EPSG (0 = sem CRS)", epsg);
        Ui.Field(panel, $"{label}: formato", format); Ui.Field(panel, $"{label}: mínimo de pontos", min); Ui.Field(panel, $"{label}: sufixo", suffix);
    }
}

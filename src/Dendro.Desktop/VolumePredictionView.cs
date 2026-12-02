using System.IO;
using System.Windows;
using System.Windows.Controls;
using Dendro.Core.NeuralNetworks;
using Dendro.Core.Tabular;

namespace Dendro.Desktop;

internal sealed class VolumePredictionView : DockPanel
{
    private sealed record RasterOption(string Path, string Label)
    {
        public override string ToString() => Label;
    }
    private sealed record InputRaster(string Feature, ComboBox Raster);
    private readonly MainWindow owner;
    private readonly TextBox modelPath = Ui.Input(), rasterFolder = Ui.Input();
    private readonly TextBox outputFolder = Ui.Input(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Predicoes_VTCC"));
    private readonly TextBox outputName = Ui.Input();
    private readonly ComboBox shapeSelector = Ui.Combo([]), ageField = Ui.Combo([]), regimeField = Ui.Combo([]), regionalField = Ui.Combo([]), summaryKeyField = Ui.Combo([]);
    private readonly CheckBox uncertainty = new() { Content = "Gerar raster de incerteza (desvio-padrão entre árvores)", IsChecked = true };
    private readonly StackPanel rasterFields = new();
    private readonly TextBlock modelSummary = Ui.Text("Selecione um modelo Random Forest .pkl para carregá-lo automaticamente.");
    private readonly Button execute = Ui.Button("Executar", () => { }, Ui.ActionEmphasis.Primary);
    private readonly Button cancel = Ui.Button("Cancelar", () => { });
    private ScrollViewer? formScroller;
    private SklearnRandomForestModel? model;
    private InputRaster[] inputs = [];
    private string[] shapefiles = [];
    private DbfTable? shapeDbf;
    private string? selectedShape;
    private bool isRunning;

    internal VolumePredictionView(MainWindow owner)
    {
        this.owner = owner;
        modelPath.IsReadOnly = true;
        var form = Ui.Form();
        form.Children.Add(owner.ToolHeader("Predição de volume LiDAR"));

        Ui.Section(form, "Modelo Random Forest");
        AddPathField(form, "Modelo treinado (.pkl)", modelPath, "Selecionar…", () => Ui.PickFile("Modelo Random Forest do Mestrado (*.pkl)|*.pkl"), LoadModel, CommandIconKind.Open);
        Ui.AddHelp(form, "Estima VTCC (m³/ha) por pixel usando P90, curtose cúbica e desvio padrão LiDAR. Idade, regime e regional são lidos dos atributos do shapefile; as categorias one-hot e interações seguem o modelo treinado.");
        form.Children.Add(modelSummary);
        Ui.AddHelp(form, "Compatível com o modelo joblib exportado pelo treinamento do Mestrado. MLP .pt não é carregado.");

        Ui.Section(form, "Rasters LiDAR");
        Ui.Field(form, "Pasta para detecção automática", CreateFolderRow(rasterFolder, "Selecionar…", () => Ui.PickFolder()));
        var detect = Ui.Button("Detectar rasters", DetectRasters, Ui.ActionEmphasis.Secondary, size: Ui.ActionSize.Small);
        var refresh = Ui.Button("Atualizar de Conteúdos", RefreshRasterOptions, Ui.ActionEmphasis.Secondary, size: Ui.ActionSize.Small);
        var detectRow = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 4) };
        detectRow.Children.Add(refresh); detectRow.Children.Add(detect); form.Children.Add(detectRow);
        Ui.Field(form, "Rasters base (P90, curtose cúbica e desvio padrão)", rasterFields);

        Ui.Section(form, "Atributos do povoamento");
        shapefiles = owner.Session.Files.Where(path => Path.GetExtension(path).Equals(".shp", StringComparison.OrdinalIgnoreCase)).ToArray();
        shapeSelector.ItemsSource = shapefiles.Select(path => $"{owner.Session.ContentName(path)} — {path}").ToArray();
        if (shapeSelector.Items.Count > 0) shapeSelector.SelectedIndex = 0;
        Ui.Field(form, "Shapefile de polígonos do projeto", shapeSelector);
        Ui.Field(form, "Campo de idade (meses)", ageField);
        Ui.Field(form, "Campo de regime", regimeField);
        Ui.Field(form, "Campo de regional", regionalField);
        Ui.Field(form, "Chave para resumo Excel", summaryKeyField);
        ageField.ToolTip = "Valor numérico em meses, igual à unidade usada no treinamento. Aceita zero; valores negativos são inválidos. Exemplo: 72 meses.";
        regimeField.ToolTip = "Use uma categoria presente no treinamento: Alto fuste ou Talhadia. Os códigos P e R também são convertidos para Alto fuste e Talhadia.";
        regionalField.ToolTip = "Use uma categoria presente no treinamento do modelo; normalmente GN, NE ou RD.";
        summaryKeyField.ToolTip = "Cada valor distinto deste campo do shapefile formará um grupo no Excel, com quantidade de pixels, média, mediana e desvio padrão do volume estimado.";
        Ui.AddHelp(form, "Os valores de regime devem corresponder às categorias do treinamento (Alto fuste ou Talhadia; P/R também é reconhecido). Regional deve usar GN, NE ou RD. Os polígonos recebem a predição dos pixels cujo centro está dentro deles.");

        Ui.Section(form, "Saídas");
        Ui.Field(form, "Pasta de saída", CreateFolderRow(outputFolder, "Selecionar pasta…", () => Ui.PickFolder()));
        Ui.Field(form, "Nome-base (opcional)", outputName);
        form.Children.Add(uncertainty);
        Ui.AddHelp(form, "O DENDRO cria internamente as features one-hot e todos os termos de interação definidos pelo modelo. São gravados *_volume_estimado.tif, *_resumo_volume.xlsx e, se marcado, *_volume_incerteza.tif; o Excel agrupa os pixels pela chave escolhida e resume quantidade, média, mediana e desvio padrão. NoData = -9999.");

        formScroller = (ScrollViewer)Ui.Scroll(form);
        var footer = Ui.IconActionFooter(execute, cancel);
        DockPanel.SetDock(footer, Dock.Bottom);
        Children.Add(footer); Children.Add(formScroller);
        execute.Click += async (_, _) => await owner.Execute(RunAsync, keepToolEnabled: true);
        cancel.Click += (_, _) => owner.CancelCurrentOperation();
        cancel.IsEnabled = false;
        shapeSelector.SelectionChanged += (_, _) => LoadShapeFields();
        if (shapeSelector.SelectedIndex >= 0) LoadShapeFields();
        Unloaded += (_, _) => { if (isRunning) owner.CancelCurrentOperation(); };
    }

    private void LoadModel()
    {
        if (string.IsNullOrWhiteSpace(modelPath.Text))
        {
            Ui.Alert("Modelo necessário", "Selecione um arquivo .pkl para carregá-lo.", Ui.MessageTone.Warning);
            return;
        }
        try
        {
            model = SklearnRandomForestModel.Load(modelPath.Text.Trim());
            regimeField.ToolTip = "Categorias esperadas pelo modelo: " + TrainingCategories("Regime") + ". P e R também são convertidos para Alto fuste e Talhadia.";
            regionalField.ToolTip = "Categorias esperadas pelo modelo: " + TrainingCategories("REGIONAL") + ".";
            inputs = VolumeRasterPredictor.RasterFeatures(model.FeatureNames).Select(feature => new InputRaster(feature, CreateRasterSelector())).ToArray();
            rasterFields.Children.Clear();
            foreach (var input in inputs)
                Ui.Field(rasterFields, input.Feature, CreateRasterRow(input));
            RefreshRasterOptions();
            modelSummary.Text = $"Random Forest carregado · {model.TreeCount:N0} árvores · {model.FeatureNames.Length:N0} features · {inputs.Length:N0} rasters base.";
            owner.Log($"Modelo de predição carregado: {Path.GetFileName(modelPath.Text)} · {model.TreeCount:N0} árvores.");
        }
        catch (Exception ex)
        {
            model = null; inputs = []; rasterFields.Children.Clear(); modelSummary.Text = "Não foi possível carregar o modelo.";
            Ui.Error(ex);
        }
    }

    private void LoadShapeFields()
    {
        if (shapeSelector.SelectedIndex < 0 || shapeSelector.SelectedIndex >= shapefiles.Length)
        {
            selectedShape = null; shapeDbf = null;
            SetFieldChoices([], null, null, null, null);
            return;
        }
        try
        {
            selectedShape = Path.GetFullPath(owner.Session.Resolve(shapefiles[shapeSelector.SelectedIndex]));
            shapeDbf = DbfTable.Read(Path.ChangeExtension(selectedShape, ".dbf"));
            string[] fields = shapeDbf.Fields.Select(field => field.Name).ToArray();
            SetFieldChoices(fields,
                GuessField(fields, "idade", "age"), GuessField(fields, "regime", "manejo"), GuessField(fields, "regional", "regiao", "region"),
                GuessField(fields, "cdprojeto", "idprojeto", "projeto", "talhao", "lote")
                    ?? fields.FirstOrDefault(field => Canonical(field) == "id"));
        }
        catch (Exception ex)
        {
            selectedShape = null; shapeDbf = null; SetFieldChoices([], null, null, null, null); Ui.Error(ex);
        }
    }

    private void SetFieldChoices(string[] fields, string? age, string? regime, string? regional, string? key)
    {
        ageField.ItemsSource = fields; ageField.SelectedItem = age;
        regimeField.ItemsSource = fields; regimeField.SelectedItem = regime;
        regionalField.ItemsSource = fields; regionalField.SelectedItem = regional;
        summaryKeyField.ItemsSource = fields; summaryKeyField.SelectedItem = key;
        if (ageField.SelectedIndex < 0 && fields.Length > 0) ageField.SelectedIndex = 0;
        if (regimeField.SelectedIndex < 0 && fields.Length > 0) regimeField.SelectedIndex = 0;
        if (regionalField.SelectedIndex < 0 && fields.Length > 0) regionalField.SelectedIndex = 0;
        if (summaryKeyField.SelectedIndex < 0 && fields.Length > 0) summaryKeyField.SelectedIndex = 0;
    }

    private static string? GuessField(string[] fields, params string[] tokens) => fields.FirstOrDefault(field =>
        tokens.Any(token => Canonical(field).Contains(Canonical(token), StringComparison.Ordinal)));

    private void DetectRasters()
    {
        if (model == null) { Ui.Alert("Modelo necessário", "Selecione um arquivo .pkl para carregá-lo.", Ui.MessageTone.Warning); return; }
        if (string.IsNullOrWhiteSpace(rasterFolder.Text))
        {
            string? folder = Ui.PickFolder(); if (folder == null) return;
            rasterFolder.Text = Path.GetFullPath(folder);
        }
        try
        {
            var found = VolumeRasterPredictor.DetectRasterPaths(rasterFolder.Text.Trim(), model.FeatureNames);
            foreach (var input in inputs) SetRasterPath(input, found.GetValueOrDefault(input.Feature, ""));
            string[] missing = inputs.Where(input => string.IsNullOrWhiteSpace(GetRasterPath(input))).Select(input => input.Feature).ToArray();
            owner.Log(missing.Length == 0
                ? $"Rasters base detectados em {Path.GetFullPath(rasterFolder.Text)}."
                : $"Detecção parcial; selecione os rasters de: {string.Join(", ", missing)}.");
        }
        catch (Exception ex) { Ui.Error(ex); }
    }

    private ComboBox CreateRasterSelector() => new()
    {
        IsEditable = false,
        IsTextSearchEnabled = true,
        DisplayMemberPath = nameof(RasterOption.Label),
        SelectedValuePath = nameof(RasterOption.Path),
        MinWidth = 180,
    };

    private DockPanel CreateRasterRow(InputRaster input)
    {
        var row = new DockPanel { LastChildFill = true };
        var browse = Ui.IconButton("Selecionar arquivo raster", CommandIconKind.Open, () =>
        {
            string? path = Ui.PickFile("Raster numérico (*.tif;*.tiff;*.asc)|*.tif;*.tiff;*.asc");
            if (path != null) SetRasterPath(input, Path.GetFullPath(path));
        });
        browse.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(browse, Dock.Right);
        row.Children.Add(browse);
        row.Children.Add(input.Raster);
        return row;
    }

    private void RefreshRasterOptions()
    {
        RasterOption[] options = owner.Session.Files
            .Where(path => Path.GetExtension(path) is string extension
                && (extension.Equals(".tif", StringComparison.OrdinalIgnoreCase)
                    || extension.Equals(".tiff", StringComparison.OrdinalIgnoreCase)
                    || extension.Equals(".asc", StringComparison.OrdinalIgnoreCase)))
            .Select(path =>
            {
                string fullPath = Path.GetFullPath(owner.Session.Resolve(path));
                return new RasterOption(fullPath, $"{owner.Session.ContentName(path)} — {fullPath}");
            })
            .DistinctBy(option => option.Path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        foreach (InputRaster input in inputs)
        {
            string previous = GetRasterPath(input);
            input.Raster.ItemsSource = options;
            SetRasterPath(input, previous);
        }
    }

    private static string GetRasterPath(InputRaster input) => input.Raster.SelectedItem is RasterOption selected
        ? selected.Path
        : "";

    private static void SetRasterPath(InputRaster input, string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            input.Raster.SelectedItem = null;
            return;
        }
        string fullPath = Path.GetFullPath(path);
        var options = (input.Raster.ItemsSource as IEnumerable<RasterOption>)?.ToList() ?? [];
        RasterOption? selected = options.FirstOrDefault(option => string.Equals(option.Path, fullPath, StringComparison.OrdinalIgnoreCase));
        if (selected == null)
        {
            selected = new RasterOption(fullPath, $"{Path.GetFileName(fullPath)} — {fullPath}");
            options.Add(selected);
            input.Raster.ItemsSource = options;
        }
        input.Raster.SelectedItem = selected;
    }

    private async Task RunAsync()
    {
        var activeModel = model ?? throw new InvalidOperationException("Selecione um arquivo .pkl para carregá-lo automaticamente.");
        if (selectedShape == null || shapeDbf == null) throw new InvalidOperationException("Selecione um shapefile do projeto que contenha os polígonos e seus atributos.");
        if (ageField.SelectedItem is not string age || regimeField.SelectedItem is not string regime || regionalField.SelectedItem is not string regional
            || summaryKeyField.SelectedItem is not string summaryKey)
            throw new InvalidOperationException("Selecione os campos de idade, regime, regional e a chave para o resumo Excel.");
        if (new[] { age, regime, regional }.Distinct(StringComparer.OrdinalIgnoreCase).Count() != 3)
            throw new InvalidOperationException("Idade, regime e regional precisam vir de três campos diferentes do shapefile.");
        var paths = inputs.Where(input => !string.IsNullOrWhiteSpace(GetRasterPath(input))).ToDictionary(input => input.Feature,
            input => Path.GetFullPath(GetRasterPath(input)), StringComparer.Ordinal);
        string[] required = VolumeRasterPredictor.RasterFeatures(activeModel.FeatureNames);
        string referenceRaster = required.FirstOrDefault(paths.ContainsKey) is string first && first == required[0]
            ? paths[first]
            : throw new InvalidOperationException("Selecione o raster P90 para definir a grade de saída.");
        string output = Path.GetFullPath(outputFolder.Text.Trim());
        string shapePath = selectedShape;
        string? outputBaseName = string.IsNullOrWhiteSpace(outputName.Text) ? null : outputName.Text.Trim();
        bool generateUncertainty = uncertainty.IsChecked == true;
        CancellationToken cancellationToken = owner.OperationCancellation;
        isRunning = true; formScroller!.IsEnabled = false; execute.IsEnabled = false; cancel.IsEnabled = true;
        try
        {
            var progress = owner.StartTableOperation("Predição espacial do VTCC…");
            owner.Log($"Iniciando predição espacial: 3 rasters LiDAR + campos {age}, {regime} e {regional} do shapefile {Path.GetFileName(selectedShape)}.");
            var result = await Task.Run(() => VolumeRasterPredictor.Generate(activeModel, paths, referenceRaster,
                shapePath, age, regime, regional, summaryKey, output, outputBaseName,
                generateUncertainty, progress, cancellationToken), cancellationToken);
            int epsg = GeoTiffReader.ReadNumericRaster(referenceRaster).Epsg;
            await owner.RegisterVolumePredictionOutputs(result.Outputs, epsg);
            owner.Log($"Predição VTCC concluída: média {result.Mean:N2} m³/ha, mínimo {result.Minimum:N2}, máximo {result.Maximum:N2}; {result.ValidPixels:N0} pixels preditos sobre {result.Width:N0} × {result.Height:N0}.");
        }
        finally { isRunning = false; formScroller.IsEnabled = true; execute.IsEnabled = true; cancel.IsEnabled = false; }
    }

    private static string Canonical(string value) => new string(value.Normalize(System.Text.NormalizationForm.FormD)
        .Where(ch => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark)
        .Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private string TrainingCategories(string field)
    {
        string[] categories = model?.OheCategories.FirstOrDefault(pair => Canonical(pair.Key) == Canonical(field)).Value ?? [];
        return categories.Length == 0 ? "não informadas" : string.Join(", ", categories);
    }

    private static void AddPathField(Panel panel, string label, TextBox path, string action, Func<string?> pick, Action? afterSelection = null, CommandIconKind icon = CommandIconKind.Open) =>
        Ui.Field(panel, label, CreateFileRow(path, action, pick, icon, afterSelection));

    private static DockPanel CreateFileRow(TextBox path, string action, Func<string?> pick, CommandIconKind icon, Action? afterSelection = null)
    {
        var row = new DockPanel { LastChildFill = true };
        var button = Ui.IconButton(action, icon, () =>
        {
            string? selected = pick();
            if (selected == null) return;
            path.Text = Path.GetFullPath(selected);
            afterSelection?.Invoke();
        });
        button.Margin = new Thickness(6, 0, 0, 0); DockPanel.SetDock(button, Dock.Right); row.Children.Add(button); row.Children.Add(path);
        return row;
    }

    private static DockPanel CreateFolderRow(TextBox path, string action, Func<string?> pick) => CreateFileRow(path, action, pick, CommandIconKind.Folder);
}

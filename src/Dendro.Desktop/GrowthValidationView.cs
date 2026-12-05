using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Dendro.Core.Configuration;
using Dendro.Core.Regression;
using Dendro.Core.Statistics;

namespace Dendro.Desktop;

internal sealed class GrowthValidationView : ToolFormView
{
    internal sealed class CurveChoice
    {
        public string Id { get; init; } = "";
        public bool Selected { get; set; }
        public string PlotGroup { get; set; } = "";
        public string Name { get; init; } = "";
        public string Unit => FromChart ? "Gráfico" : Curve.AgeUnit;
        public GrowthCurve Curve { get; init; } = null!;
        public bool FromChart { get; init; }
        public string Path { get; init; } = "";
        public string Issue { get; init; } = "";
        public string SiteIndexSymbol { get; init; } = "";
        public string SiteIndexVariantIssue { get; init; } = "";
        public bool IsSiteIndexVariant { get; init; }
    }

    private readonly MainWindow owner;
    private readonly ProjectSession session;
    private readonly ObservableCollection<CurveChoice> choices = new();
    private CurveChoice[] sourceChoices = [];
    private SiteIndexGuideValues[] siteIndexGuides = [];
    private readonly ComboBox siteIndexGuide = new();
    private readonly CheckBox confirmSiteIndex = new()
    {
        Content = "Confirmo que o IS usado pela equação corresponde à variável, à idade-base e à unidade da curva-guia.",
        Margin = new Thickness(2, 3, 2, 6),
    };
    private readonly TextBlock siteIndexNotice = Ui.Text("", 12);
    private readonly DataGrid grid = new()
    {
        AutoGenerateColumns = false,
        IsReadOnly = false,
        CanUserAddRows = false,
        Height = 310,
        MinRowHeight = 36,
        RowHeaderWidth = 0,
        HeadersVisibility = DataGridHeadersVisibility.Column,
        EnableColumnVirtualization = false,
        MinColumnWidth = 45,
        AllowDrop = true,
    };
    private Point? dragStart;
    private CurveChoice? dragChoice;
    private readonly TextBox minimum = Ui.Input("0,5"),
        maximum = Ui.Input("15");
    private readonly ComboBox method = Ui.Combo([
            "ICA instantâneo (derivada da curva)",
            "ICA anual (diferença em 1 ano)",
        ]);

    public GrowthValidationView(MainWindow owner, ProjectSession session)
    {
        this.owner = owner;
        this.session = session;

        var form = Ui.Form();
        SetForm(form);
        form.Children.Add(owner.ToolHeader("ICA e IMA"));
        Ui.AddHelp(form, "Selecione modelos cadastrados em Crescimento e produção. As idades do intervalo e os incrementos do resultado são expressos em anos.");
        Ui.Section(form,"Curvas de origem");
        var siteIndexPanel = new StackPanel();
        Ui.Field(siteIndexPanel, "Referência de IS para curvas que usam IS", siteIndexGuide);
        siteIndexPanel.Children.Add(confirmSiteIndex);
        siteIndexPanel.Children.Add(siteIndexNotice);
        form.Children.Add(siteIndexPanel);
        siteIndexGuide.SelectionChanged += (_, _) => RefreshChoices();
        var check = new FrameworkElementFactory(typeof(CheckBox));
        check.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        check.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        check.SetValue(FrameworkElement.MarginProperty, new Thickness(0));
        check.SetValue(Control.PaddingProperty, new Thickness(0));
        check.SetBinding(CheckBox.IsCheckedProperty, new Binding("Selected")
        {
            Mode = BindingMode.TwoWay,
            UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
        });
        grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Usar",
            CellTemplate = new DataTemplate { VisualTree = check },
            Width = 45,
        });
        grid.Columns.Add(
            new DataGridTextColumn
            {
                Header = "Curva",
                Binding = new Binding("Name"),
                IsReadOnly = true,
                Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                MinWidth = 170,
            }
        );
        grid.Columns.Add(
            new DataGridTextColumn
            {
                Header = "Gráfico",
                Binding = new Binding("PlotGroup"),
                IsReadOnly = true,
                Width = 85,
            }
        );
        grid.Columns.Add(
            new DataGridTextColumn
            {
                Header = "Idade",
                Binding = new Binding("Unit"),
                IsReadOnly = true,
                Width = 70,
            }
        );
        var view = CollectionViewSource.GetDefaultView(choices);
        view.GroupDescriptions.Add(new PropertyGroupDescription("PlotGroup"));
        grid.ItemsSource = view;
        var groupHeader = new FrameworkElementFactory(typeof(TextBlock));
        groupHeader.SetBinding(TextBlock.TextProperty, new Binding("Name") { StringFormat = "{0} — modelos no mesmo gráfico" });
        groupHeader.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        groupHeader.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 8, 4, 5));
        var groupPanel = new FrameworkElementFactory(typeof(StackPanel));
        var headerBorder = new FrameworkElementFactory(typeof(Border));
        headerBorder.SetValue(Border.BackgroundProperty, System.Windows.Media.Brushes.AliceBlue);
        headerBorder.SetValue(Border.BorderBrushProperty, System.Windows.Media.Brushes.SteelBlue);
        headerBorder.SetValue(Border.BorderThicknessProperty, new Thickness(3, 0, 0, 1));
        headerBorder.AppendChild(groupHeader);
        groupPanel.AppendChild(headerBorder);
        groupPanel.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        var groupStyle = new Style(typeof(GroupItem));
        groupStyle.Setters.Add(new Setter(Control.TemplateProperty,
            new ControlTemplate(typeof(GroupItem)) { VisualTree = groupPanel }));
        grid.GroupStyle.Add(new GroupStyle { ContainerStyle = groupStyle });
        grid.PreviewMouseLeftButtonDown += GridMouseDown;
        grid.PreviewMouseMove += GridMouseMove;
        grid.PreviewMouseLeftButtonUp += (_, _) => { dragStart = null; dragChoice = null; };
        grid.DragOver += GridDragOver;
        grid.Drop += GridDrop;
        form.Children.Add(grid);
        var actions = new WrapPanel();
        actions.Children.Add(Ui.Button("Selecionar todos", () =>
        {
            foreach (var choice in choices) choice.Selected = true;
            grid.Items.Refresh();
        }));
        actions.Children.Add(Ui.Button("Atualizar curvas disponíveis", Refresh));
        form.Children.Add(actions);
        Ui.AddHelp(form, "Cada modelo começa em um gráfico separado. As nove opções de IS de um mesmo modelo e guia começam agrupadas para comparação; arraste curvas entre grupos para reorganizar os gráficos.");
        Ui.Section(form,"Intervalo e cálculo");
        var ages = new Grid();
        ages.ColumnDefinitions.Add(new ColumnDefinition());
        ages.ColumnDefinitions.Add(new ColumnDefinition());
        var minimumPanel = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        var maximumPanel = new StackPanel();
        Ui.Field(minimumPanel, "Idade mínima (anos)", minimum);
        Ui.Field(maximumPanel, "Idade máxima (anos)", maximum);
        Grid.SetColumn(maximumPanel, 1);
        ages.Children.Add(minimumPanel);
        ages.Children.Add(maximumPanel);
        form.Children.Add(ages);
        Ui.Field(form, "Definição do ICA", method);
        Ui.AddHelp(form, "IMA = produção / idade. O cruzamento do ICA instantâneo com o IMA pode ser máximo ou mínimo; ausência de cruzamento vale apenas para o intervalo informado.");
        SetPrimaryAction(Ui.AsyncButton("Analisar ICA e IMA", () => owner.Execute(Run)));
        Refresh();
    }

    private void Refresh()
    {
        sourceChoices = Available(session, includeChartFits: false);
        siteIndexGuides = SiteIndexGuideCatalog.Load(session);
        bool hasSiteIndexCurves = sourceChoices.Any(choice => choice.SiteIndexSymbol.Length > 0);
        siteIndexGuide.ItemsSource = new[] { "Usar IS fixo salvo na equação" }
            .Concat(siteIndexGuides.Select(guide => guide.Label)).ToArray();
        if (siteIndexGuide.Items.Count > 0 && siteIndexGuide.SelectedIndex < 0)
            siteIndexGuide.SelectedIndex = 0;
        siteIndexGuide.IsEnabled = hasSiteIndexCurves && siteIndexGuides.Length > 0;
        siteIndexGuide.Visibility = hasSiteIndexCurves ? Visibility.Visible : Visibility.Collapsed;
        siteIndexNotice.Visibility = hasSiteIndexCurves && siteIndexGuides.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        siteIndexNotice.Text = siteIndexGuides.Length == 0
            ? "Não há nove curvas-guia salvas com idade-base compatível. Reaplique as nove curvas em um gráfico e salve-o para disponibilizá-las aqui."
            : "Ao escolher uma curva-guia, as equações com IS serão expandidas em até nove opções; marque quais deseja analisar.";
        RefreshChoices();
    }

    private void RefreshChoices()
    {
        choices.Clear();
        int index = 1;
        bool useGuide = siteIndexGuide.SelectedIndex > 0
            && siteIndexGuide.SelectedIndex <= siteIndexGuides.Length;
        SiteIndexGuideValues? guide = useGuide ? siteIndexGuides[siteIndexGuide.SelectedIndex - 1] : null;
        confirmSiteIndex.Visibility = guide is null ? Visibility.Collapsed : Visibility.Visible;
        if (guide is not null)
            confirmSiteIndex.Content = $"Confirmo que o IS usado pela equação corresponde a {guide.SourceY} na idade-base {guide.BaseAgeYears:G6} anos e na mesma unidade.";

        foreach (var choice in sourceChoices)
        {
            if (guide is not null && choice.SiteIndexSymbol.Length > 0)
            {
                string plotGroup = $"Gráfico {index++} · {choice.Name}";
                for (int level = 0; level < guide.IndexValues.Length; level++)
                {
                    string curveName = $"{choice.Name} · IS {guide.IndexValues[level]:G6} · {guide.ClassNames[level]}, curva {guide.CurveNumbers[level]}";
                    var fixedInputs = new Dictionary<string, double>(choice.Curve.FixedInputs ?? new Dictionary<string, double>(), StringComparer.Ordinal)
                    {
                        [choice.SiteIndexSymbol] = guide.IndexValues[level],
                    };
                    var curve = choice.Curve with { Name = curveName, FixedInputs = fixedInputs };
                    choices.Add(new CurveChoice
                    {
                        Id = choice.Id + $":site-index:{siteIndexGuide.SelectedIndex - 1}:{level}",
                        Name = curveName,
                        PlotGroup = plotGroup,
                        Curve = curve,
                        FromChart = choice.FromChart,
                        Path = choice.Path,
                        Issue = choice.SiteIndexVariantIssue,
                        SiteIndexSymbol = choice.SiteIndexSymbol,
                        SiteIndexVariantIssue = choice.SiteIndexVariantIssue,
                        IsSiteIndexVariant = true,
                    });
                }
            }
            else
                choices.Add(new CurveChoice
                {
                    Id = choice.Id,
                    Name = choice.Name,
                    PlotGroup = $"Gráfico {index++}",
                    Curve = choice.Curve,
                    FromChart = choice.FromChart,
                    Path = choice.Path,
                    Issue = choice.Issue,
                    SiteIndexSymbol = choice.SiteIndexSymbol,
                    SiteIndexVariantIssue = choice.SiteIndexVariantIssue,
                });
        }
        grid.Items.Refresh();
    }

    private void GridMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        var row = ItemsControl.ContainerFromElement(grid, e.OriginalSource as DependencyObject) as DataGridRow;
        dragChoice = row?.Item as CurveChoice;
        dragStart = dragChoice is null ? null : e.GetPosition(grid);
    }

    private void GridMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (dragStart is not Point start || dragChoice is not CurveChoice source || e.LeftButton != System.Windows.Input.MouseButtonState.Pressed)
            return;
        Point current = e.GetPosition(grid);
        if (Math.Abs(current.X - start.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(current.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;
        dragStart = null;
        dragChoice = null;
        DragDrop.DoDragDrop(grid, source, DragDropEffects.Move);
    }

    private void GridDragOver(object sender, DragEventArgs e)
    {
        var target = ChoiceAt(e.OriginalSource as DependencyObject);
        e.Effects = e.Data.GetDataPresent(typeof(CurveChoice)) && target is not null
            && !ReferenceEquals(target, e.Data.GetData(typeof(CurveChoice)))
            ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void GridDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(CurveChoice)) is CurveChoice source && ChoiceAt(e.OriginalSource as DependencyObject) is CurveChoice target)
        {
            grid.CommitEdit(DataGridEditingUnit.Cell, true);
            grid.CommitEdit(DataGridEditingUnit.Row, true);
            string from = source.PlotGroup;
            string to = target.PlotGroup;
            var moving = source.Selected
                ? choices.Where(c => c.Selected && c.PlotGroup == from).ToArray()
                : [source];
            foreach (var choice in moving) choice.PlotGroup = to;
            CollectionViewSource.GetDefaultView(choices).Refresh();
        }
        e.Handled = true;
    }

    private CurveChoice? ChoiceAt(DependencyObject? element) => element is null
        ? null
        : (ItemsControl.ContainerFromElement(grid, element) as DataGridRow)?.Item as CurveChoice;

    internal static CurveChoice[] Available(ProjectSession session, bool includeChartFits = true)
    {
        var choices = new List<CurveChoice>();
        foreach (var chart in (includeChartFits ? session.Meta.Arr("charts").OfType<JsonObject>() : Enumerable.Empty<JsonObject>()))
        {
            var fits = chart["fits"] as JsonArray ?? [];
            for (int fitIndex = 0; fitIndex < fits.Count; fitIndex++)
            {
                var fit = fits[fitIndex] as JsonObject;
                if (fit is null || !fit.B("converged")) continue;
                string name = session.ContentName(chart.S("path"), chart) + " · " + fit.S("group") + " · " + fit.S("model");
                var fixedInputs = new Dictionary<string, double>(StringComparer.Ordinal);
                int predictorCount = (int)fit.N("predictor_count", 1);
                for (int predictor = 1; predictor < predictorCount; predictor++)
                {
                    string symbol = "x" + (predictor + 1);
                    if (fit[$"{symbol}_mean"] is not null && double.IsFinite(fit.N($"{symbol}_mean")))
                        fixedInputs[symbol] = fit.N($"{symbol}_mean");
                }
                string formula = System.Text.RegularExpressions.Regex.Replace(fit.S("formula"), @"\b(?:x1|x|t)\b", "t");
                choices.Add(new()
                {
                    Id = ChartView.Identity(chart) + ":fit:" + fitIndex,
                    Name = name,
                    Path = chart.S("path"),
                    FromChart = true,
                    Curve = new(name, formula,
                        Enumerable.Range(0, (int)fit.N("parameters", 2)).Select(i => fit.N("b" + i)).ToArray(),
                        "anos", "t", 1, fixedInputs),
                });
            }
        }
        var equations = session
                .Data!.Obj("curvas_crescimento")
                .Arr("equacoes")
                .OfType<JsonObject>()
                .ToArray();
        for (int equationIndex = 0; equationIndex < equations.Length; equationIndex++)
        {
            var model = equations[equationIndex];
            var inputs = ModelDefinition.Inputs(model, true);
            var ageInputs = inputs.OfType<JsonObject>().Where(i => i.S("simbolo") == "t").ToArray();
            var input = ageInputs.Length == 1 ? ageInputs[0] : null;
            var extraInputs = inputs.OfType<JsonObject>().Where(i => i.S("simbolo") != "t").ToArray();
            string siteIndexSymbol = extraInputs.FirstOrDefault(i => i.S("coluna").Equals("IS", StringComparison.OrdinalIgnoreCase))?.S("simbolo") ?? "";
            var fixedInputs = new Dictionary<string, double>(StringComparer.Ordinal);
            var savedFixedInputs = model["fixed_inputs"] as JsonObject;
            foreach (var extra in extraInputs)
                if (savedFixedInputs?[extra.S("simbolo")] is not null && double.IsFinite(savedFixedInputs.N(extra.S("simbolo"))))
                    fixedInputs[extra.S("simbolo")] = savedFixedInputs.N(extra.S("simbolo"));
            string unit = input?.S("coluna") switch
            {
                "idade_meses" => "meses",
                "idade_anos" => "anos",
                _ => input?.S("unidade") ?? model.S("unidade_idade", "meses"),
            };
            string ageIssue =
                input is null || unit is not ("anos" or "meses")
                    ? "ICA/IMA requer uma entrada t de idade, em anos ou meses."
                    : "";
            string missingInputsIssue = extraInputs.Any(i => !fixedInputs.ContainsKey(i.S("simbolo")))
                ? "As entradas adicionais precisam de valores fixos para comparar curvas."
                : "";
            string siteIndexVariantIssue = extraInputs.Any(i => i.S("simbolo") != siteIndexSymbol && !fixedInputs.ContainsKey(i.S("simbolo")))
                ? "As demais entradas adicionais precisam de valores fixos para comparar curvas."
                : "";
            string issue = ageIssue.Length > 0 ? ageIssue : missingInputsIssue;
            string name =
                model.S("codigo")
                + " · "
                + ModelDefinition.Name(model, true)
                + " · "
                + model.N("ano")
                + (model.B("vigente") ? " · vigente" : "");
            choices.Add(
                new()
                {
                    Id = $"model:{model.S("codigo")}:{model.S("modelo")}:{model.N("ano")}:{equationIndex}",
                    Name = name,
                    Issue = issue,
                    SiteIndexSymbol = siteIndexSymbol,
                    SiteIndexVariantIssue = siteIndexVariantIssue,
                    Curve = new(
                        name,
                        ModelDefinition.FormulaText(model, true),
                        Enumerable
                            .Range(0, RegressionEngine.MaximumParameters)
                            .Where(i => model["b" + i] is not null)
                            .Select(i => model.N("b" + i))
                            .ToArray(),
                        unit,
                        input?.S("simbolo", "t") ?? "t",
                        input?.N("fator", 1) ?? 1,
                        fixedInputs
                    ),
                }
            );
        }
        return choices.ToArray();
    }

    private async Task Run()
    {
        grid.CommitEdit(DataGridEditingUnit.Cell, true);
        grid.CommitEdit(DataGridEditingUnit.Row, true);
        var selected = choices.Where(c => c.Selected).ToArray();
        if (selected.Length is < 1 or > 12)
            throw new InvalidOperationException("Selecione de 1 a 12 curvas.");
        if (selected.Any(choice => choice.IsSiteIndexVariant) && confirmSiteIndex.IsChecked != true)
            throw new InvalidOperationException("Confirme que o IS da equação e a curva-guia usam a mesma variável, idade-base e unidade.");
        if (selected.Any(c => c.Issue.Length > 0))
            throw new InvalidOperationException(selected.First(c => c.Issue.Length > 0).Issue);
        owner.Progress.IsIndeterminate = true;
        var results = new List<(AnalysisReport Report, JsonObject Definition)>();
        foreach (var group in selected.GroupBy(c => c.PlotGroup))
        {
            string title = "ICA e IMA · " + string.Join(" / ", group.Select(c => c.Name));
            var definition = new JsonObject
            {
                ["kind"] = "increments",
                ["path"] = "",
                ["title"] = title,
                ["curves"] = JsonSerializer.SerializeToNode(group.Select(c => c.Curve).ToArray()),
                ["plot_groups"] = new JsonArray(group.Select(c => (JsonNode?)JsonValue.Create(c.PlotGroup)).ToArray()),
                ["min_age"] = Ui.Number(minimum.Text),
                ["max_age"] = Ui.Number(maximum.Text),
                ["annual"] = method.SelectedIndex == 1,
            };
            results.Add((await AnalysisDocuments.Compute(session, definition), definition));
        }
        foreach (var result in results)
            AnalysisDocuments.Show(owner, session, result.Report, result.Definition);
        owner.Log($"ICA e IMA: {results.Count} gráfico(s), cada um com diagnóstico separado.");
    }
}

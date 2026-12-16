using System.Data;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace Dendro.Desktop;

internal sealed class ModelsView : DockPanel, IContextRibbonActions
{
    private readonly MainWindow owner;
    private readonly ProjectSession session;
    private readonly bool growth;
    private readonly DataGrid grid = new();
    private readonly Button editButton;
    private readonly Button? duplicateButton;
    private readonly Button removeButton;
    private readonly Button? inverseButton;
    private readonly Button? activateButton;
    private readonly Button? deactivateButton;
    private readonly Button? volumeVigencyButton;
    private readonly Button? editVersionButton;
    private readonly StackPanel ribbonActions = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    public bool UseRibbonActions => true;
    public string RibbonTabHeader => "Tabela";
    private JsonArray Rows =>
        growth
            ? session.Data!.Obj("curvas_crescimento").Arr("equacoes")
            : session.Data!.Obj("volume").Arr("equacoes");

    public ModelsView(MainWindow owner, ProjectSession session, bool growth)
    {
        this.owner = owner;
        this.session = session;
        this.growth = growth;
        grid.IsReadOnly = true;
        grid.CanUserAddRows = false;
        grid.SelectionMode = DataGridSelectionMode.Extended;
        grid.SelectionUnit = DataGridSelectionUnit.FullRow;
        DataGridClipboard.Attach(grid);
        grid.AutoGeneratingColumn += (_, args) =>
        {
            if (args.PropertyName == "__source_index") args.Cancel = true;
        };
        Button Action(string label, CommandIconKind icon, Action click) =>
            ContextRibbonActions.Action(owner, label, icon, click);
        var newButton = Action("Novo modelo", CommandIconKind.New, () =>
        {
            _ = owner.Execute(() => Edit(-1));
        });
        editButton = Action("Editar selecionado", CommandIconKind.Rename, () =>
        {
            _ = owner.Execute(() => Edit(SelectedSourceIndex()));
        });
        if (!growth)
        {
            duplicateButton = Action("Duplicar", CommandIconKind.Copy, () =>
            {
                int index = SelectedSourceIndex();
                if (index < 0 || index >= Rows.Count || Rows[index] is not JsonObject selected)
                    return;
                var copy = (JsonObject)selected.DeepClone();
                copy["codigo"] = "";
                _ = owner.Execute(() => Edit(-1, copy));
            });
            volumeVigencyButton = Action("Tornar vigentes selecionados", CommandIconKind.Activate,
                () => _ = owner.Execute(ToggleSelectedVolumeVigency));
        }
        removeButton = Action("Excluir selecionados", CommandIconKind.Remove, () =>
        {
            _ = owner.Execute(RemoveSelected);
        });
        if (!growth)
        {
            ribbonActions.Children.Add(ContextRibbonActions.Group(owner, "Modelo",
                newButton, editButton, duplicateButton!));
            ribbonActions.Children.Add(ContextRibbonActions.Separator());
            ribbonActions.Children.Add(ContextRibbonActions.Group(owner, "Vigência", volumeVigencyButton!));
            ribbonActions.Children.Add(ContextRibbonActions.Separator());
            ribbonActions.Children.Add(ContextRibbonActions.Group(owner, "Catálogo", removeButton));
        }
        if (growth)
        {
            var exportButton = Action("Exportar", CommandIconKind.Export,
                () => _ = owner.Execute(() => TableGridExport.Export(owner, grid, "Modelos_de_crescimento_e_producao.xlsx")));
            inverseButton = Action("Calibração inversa", CommandIconKind.Statistics, () =>
            {
                int index = SelectedSourceIndex();
                if (index < 0 || Rows[index] is not JsonObject selected) return;
                _ = owner.Execute(() => GrowthInverseCalibration.Open(session, selected));
            });
            editVersionButton = Action("Editar ano e vigência", CommandIconKind.Updates, () =>
                _ = owner.Execute(() => EditVersion(SelectedSourceIndex())));
            activateButton = Action("Tornar vigente para este ID", CommandIconKind.Activate, () =>
            {
                _ = owner.Execute(ActivateSelectedGrowthModels);
            });
            deactivateButton = Action("Desabilitar vigente", CommandIconKind.Deactivate, () =>
            {
                _ = owner.Execute(DeactivateSelectedGrowthModels);
            });
            ribbonActions.Children.Add(ContextRibbonActions.Group(owner, "Modelo", newButton, editButton));
            ribbonActions.Children.Add(ContextRibbonActions.Separator());
            ribbonActions.Children.Add(ContextRibbonActions.Group(owner, "Vigência e calibração", inverseButton, editVersionButton, activateButton, deactivateButton));
            ribbonActions.Children.Add(ContextRibbonActions.Separator());
            ribbonActions.Children.Add(ContextRibbonActions.Group(owner, "Catálogo", removeButton, exportButton));
        }
        Children.Add(grid);
        grid.SelectionChanged += (_, _) => UpdateActionStates();
        grid.MouseDoubleClick += async (_, _) =>
        {
            int index = SelectedSourceIndex();
            if (index >= 0) await Edit(index);
        };
        Refresh();
    }

    public void AttachRibbonActions(Panel target) => ContextRibbonActions.Attach(ribbonActions, target);
    public void DetachRibbonActions() => ContextRibbonActions.Detach(ribbonActions);

    private void UpdateActionStates()
    {
        bool hasSelection = grid.SelectedItems.Count > 0;
        int index = SelectedSourceIndex();
        bool singleSelection = grid.SelectedItems.Count == 1 && index >= 0 && index < Rows.Count;
        editButton.IsEnabled = singleSelection;
        if (duplicateButton != null)
            duplicateButton.IsEnabled = singleSelection;
        removeButton.IsEnabled = hasSelection;
        if (volumeVigencyButton != null)
        {
            int[] selected = SelectedSourceIndexes();
            bool allCurrent = selected.Length > 0 && selected.All(selectedIndex => Rows[selectedIndex]!.B("vigente", true));
            string label = allCurrent ? "Desabilitar selecionados" : "Tornar vigentes selecionados";
            volumeVigencyButton.Content = label;
            volumeVigencyButton.Tag = allCurrent ? CommandIconKind.Deactivate : CommandIconKind.Activate;
            volumeVigencyButton.IsEnabled = hasSelection;
            volumeVigencyButton.ToolTip = allCurrent
                ? "Desabilita os modelos selecionados para que não sejam usados no processamento."
                : "Habilita os modelos selecionados para uso no processamento.";
            System.Windows.Automation.AutomationProperties.SetName(volumeVigencyButton, label);
        }
        if (activateButton != null)
        {
            int[] selectedGrowthRows = SelectedSourceIndexes();
            bool hasInactiveSelection = selectedGrowthRows.Any(selectedIndex =>
                selectedIndex >= 0 && selectedIndex < Rows.Count && !Rows[selectedIndex]!.B("vigente", true));
            activateButton.IsEnabled = hasInactiveSelection;
            if (growth)
            {
                string actionLabel = selectedGrowthRows.Length > 1
                    ? "Tornar vigentes as versões selecionadas"
                    : "Tornar vigente para este ID";
                System.Windows.Automation.AutomationProperties.SetName(activateButton, actionLabel);
                activateButton.ToolTip = selectedGrowthRows.Length > 1
                    ? actionLabel + ". Ativa uma versão por ID; selecione no máximo uma versão de cada ID."
                    : "Torna vigente a versão selecionada para o ID dela.";
            }
            else activateButton.ToolTip = "Habilita os modelos selecionados para uso no processamento.";
        }
        if (deactivateButton != null)
        {
            int[] selectedGrowthRows = SelectedSourceIndexes();
            bool hasCurrent = selectedGrowthRows.Any(selectedIndex =>
                selectedIndex >= 0 && selectedIndex < Rows.Count && Rows[selectedIndex]!.B("vigente", true));
            deactivateButton.IsEnabled = hasCurrent;
            deactivateButton.ToolTip = growth
                ? selectedGrowthRows.Length > 1
                    ? "Desabilita a vigência das versões selecionadas."
                    : "Desabilita a vigência desta versão."
                : "Desabilita os modelos selecionados para que não sejam usados no processamento.";
        }
        if (inverseButton != null)
            inverseButton.IsEnabled = singleSelection;
        if (editVersionButton != null)
            editVersionButton.IsEnabled = singleSelection;
    }

    private int SelectedSourceIndex() => grid.SelectedItem is DataRowView row
        ? Convert.ToInt32(row.Row["__source_index"], System.Globalization.CultureInfo.InvariantCulture)
        : -1;

    private int[] SelectedSourceIndexes() => grid.SelectedItems.OfType<DataRowView>()
        .Select(row => Convert.ToInt32(row.Row["__source_index"], System.Globalization.CultureInfo.InvariantCulture))
        .Where(index => index >= 0 && index < Rows.Count)
        .Distinct()
        .ToArray();

    private async Task SetSelectedVolumeVigency(bool current)
    {
        int[] indices = SelectedSourceIndexes();
        if (indices.Length == 0) return;
        await session.Mutate(new JsonObject
        {
            ["op"] = "volume_set_vigency",
            ["indices"] = new JsonArray(indices.Select(index => (JsonNode?)JsonValue.Create(index)).ToArray()),
            ["vigente"] = current,
        });
        Refresh();
        owner.Log(current
            ? $"{indices.Length:N0} modelo(s) volumétrico(s) habilitado(s) e tornado(s) vigente(s)."
            : $"Vigência removida de {indices.Length:N0} modelo(s) volumétrico(s). Eles não serão usados no processamento.");
    }

    private Task ToggleSelectedVolumeVigency()
    {
        int[] indices = SelectedSourceIndexes();
        if (indices.Length == 0) return Task.CompletedTask;
        bool makeCurrent = indices.Any(index => !Rows[index]!.B("vigente", true));
        return SetSelectedVolumeVigency(makeCurrent);
    }

    private async Task ActivateSelectedGrowthModels()
    {
        int[] indices = SelectedSourceIndexes();
        if (indices.Length == 0) return;
        if (indices.Any(index => Rows[index] is not JsonObject))
            throw new InvalidOperationException("Uma das versões selecionadas não está disponível no catálogo.");

        var duplicateIds = indices.Select(index => Rows[index]!.S("codigo"))
            .GroupBy(id => id, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToArray();
        if (duplicateIds.Length > 0)
            throw new InvalidOperationException(
                "Selecione apenas uma versão de cada ID para torná-las vigentes ao mesmo tempo. IDs repetidos: "
                + string.Join(", ", duplicateIds.Take(8))
                + (duplicateIds.Length > 8 ? $" e mais {duplicateIds.Length - 8:N0}." : "."));

        await session.Mutate(new()
        {
            ["op"] = "curve_activate_many",
            ["indices"] = new JsonArray(indices.Select(index => (JsonNode?)JsonValue.Create(index)).ToArray()),
        });
        Refresh();
        owner.Log($"{indices.Length:N0} versão(ões) de crescimento e produção tornada(s) vigente(s), uma por ID.");
    }

    private async Task DeactivateSelectedGrowthModels()
    {
        int[] indices = SelectedSourceIndexes();
        if (indices.Length == 0) return;
        await session.Mutate(new()
        {
            ["op"] = "curve_deactivate_many",
            ["indices"] = new JsonArray(indices.Select(index => (JsonNode?)JsonValue.Create(index)).ToArray()),
        });
        Refresh();
        owner.Log($"Vigência desabilitada para {indices.Length:N0} versão(ões) de crescimento e produção.");
    }

    private async Task RemoveSelected()
    {
        int[] indices = grid.SelectedItems.Cast<DataRowView>()
            .Select(row => Convert.ToInt32(row.Row["__source_index"], System.Globalization.CultureInfo.InvariantCulture))
            .Distinct()
            .OrderByDescending(index => index)
            .ToArray();
        if (indices.Length == 0) return;
        string label = growth ? "modelos de crescimento e produção" : "modelos volumétricos";
        if (!Ui.Confirm("Excluir selecionados", $"Excluir {indices.Length:N0} {label} do catálogo?", "Excluir", destructive: true)) return;

        foreach (int index in indices)
            await session.Mutate(new()
            {
                ["op"] = growth ? "curve_remove" : "model_remove",
                ["index"] = index,
            });
        Refresh();
        owner.Log($"{indices.Length:N0} {label} excluídos do catálogo.");
    }

    private void Refresh()
    {
        var t = new DataTable();
        int maxBeta = Math.Max(3, Rows.OfType<JsonObject>().SelectMany(r => r.AsObject().Select(p => p.Key))
            .Select(key => Regex.Match(key, "^b(\\d+)$"))
            .Where(match => match.Success && int.TryParse(match.Groups[1].Value, out int n) && n is >= 3 and <= 31)
            .Select(match => int.Parse(match.Groups[1].Value)).DefaultIfEmpty(2).Max());
        var columns = new[] { "ID", "Modelo", "Ano", "Vigente" }
            .Concat(Enumerable.Range(0, maxBeta + 1).Select(i => "b" + i))
            .Concat(growth ? ["Fórmula", "Entradas esperadas", "Referência X2 / IS"] : ["Fórmula", "Entradas esperadas"]);
        foreach (var name in columns)
            t.Columns.Add(name);
        if (!growth) t.Columns.Add("Tipo de volume");
        t.Columns.Add("__source_index", typeof(int));
        for (int rowIndex = 0; rowIndex < Rows.Count; rowIndex++)
        {
            if (Rows[rowIndex] is not JsonObject r) continue;
            var inputs = r["entradas"] as JsonArray ?? DefaultInputs(growth);
            var values = new List<object?>
            {
                r.S("codigo"),
                r.S("modelo_nome", r.S("modelo", growth ? "" : "Schumacher–Hall")),
                growth ? r.N("ano").ToString() : "",
                r.B("vigente", true) ? "Sim" : "Não"
            };
            for (int i = 0; i <= maxBeta; i++) values.Add(r["b" + i] == null ? "" : r.N("b" + i).ToString("G12"));
            values.AddRange([
                r.S("formula", growth ? "" : "exp(b0 + b1*log(x1) + b2*log(x2))"),
                string.Join(
                    "; ",
                    inputs.Select(n =>
                        $"{n!.S("simbolo")} = {n.S("origem")}.{n.S("coluna")} [{n.S("unidade")}] × {n.N("fator", 1)}"
                    )
                )
            ]);
            if (growth) values.Add(FixedInputReferenceSummary(r));
            else values.Add(r.S("tipo_volume", "VTCC"));
            values.Add(rowIndex);
            t.Rows.Add(values.ToArray());
        }
        if (!growth) t.Columns["Tipo de volume"]!.SetOrdinal(1);
        grid.ItemsSource = t.DefaultView;
        UpdateActionStates();
    }

    internal static JsonArray DefaultInputs(bool growth) =>
        growth
            ? new JsonArray(
                new JsonObject
                {
                    ["simbolo"] = "t",
                    ["origem"] = "calculado",
                    ["coluna"] = "idade_meses",
                    ["unidade"] = "meses",
                    ["fator"] = 1,
                    ["agregacao"] = "media",
                }
            )
            : new JsonArray(
                new JsonObject
                {
                    ["simbolo"] = "x1",
                    ["origem"] = "calculado",
                    ["coluna"] = "dap_cm",
                    ["unidade"] = "cm",
                    ["fator"] = 1,
                },
                new JsonObject
                {
                    ["simbolo"] = "x2",
                    ["origem"] = "calculado",
                    ["coluna"] = "altura_m",
                    ["unidade"] = "m",
                    ["fator"] = 1,
                }
            );

    internal async Task Edit(int index, JsonObject? template = null)
    {
        if (index >= Rows.Count)
            return;
        var row = index >= 0 ? Rows[index]!.AsObject() : template ?? new JsonObject();
        var metadata = (
            await WorkspaceOperations.Run(
                new() { ["op"] = "metadata", ["project"] = session.Data!.DeepClone() }
            )
        )["result"]!.AsObject();
        var form = Ui.Form();
        var id = Ui.Input(row.S("codigo"));
        Ui.Field(form, "ID da equação", id);
        var volumeType = Ui.Combo(["VTCC", "VCCC", "VTSC", "VCSC"], row.S("tipo_volume", "VTCC"));
        string[] volumeModes = volumeType.SelectedItem?.ToString() == "VTCC" ? ["direto"] : ["direto", "razao"];
        var volumeMode = Ui.Combo(volumeModes, row.S("modo_saida", "direto"));
        if (!growth)
        {
            Ui.Field(form, "Tipo de volume", volumeType);
            Ui.Field(form, "Como calcular", volumeMode);
            Ui.AddHelp(form, "Tipos: VTCC = volume total com casca; VCCC = volume comercial com casca; VTSC = volume total sem casca; VCSC = volume comercial sem casca. Cada ID aceita no máximo um modelo por tipo, portanto até quatro estimativas.");
            Ui.AddHelp(form, "Direto: a fórmula gera o volume e pode usar estimativas anteriores como entrada. Razão: a fórmula gera uma proporção entre 0 e 1, multiplicada automaticamente pelo último tipo calculado na sequência VTCC → VCCC → VTSC → VCSC.");
        }
        var name = Ui.Input(row.S("modelo_nome", growth ? "Gompertz" : "Schumacher–Hall"));
        Ui.Field(form, "Nome do modelo", name);
        var b0 = Ui.Input(row.N("b0", growth ? 300 : 0).ToString());
        var b1 = Ui.Input(row.N("b1", 1).ToString());
        var b2 = Ui.Input(row.N("b2", growth ? .03 : 1).ToString());
        Ui.Field(form, "b0", b0);
        Ui.Field(form, "b1", b1);
        Ui.Field(form, "b2", b2);
        var extraCoefficientPanel = new StackPanel();
        var extraCoefficientInputs = new Dictionary<string, TextBox>(StringComparer.Ordinal);
        ComboBox? model = null;
        var year = Ui.Input(row.N("ano", DateTime.Now.Year).ToString());
        var current = new CheckBox
        {
            Content = "Versão vigente para este ID",
            IsChecked = row.B("vigente", true),
        };
        var definitions = metadata["growth"]!.AsArray();
        if (growth)
        {
            model = Ui.Combo(
                definitions.Select(n => n!.S("name")).Append("Personalizado"),
                definitions.FirstOrDefault(n => n!.S("id") == row.S("modelo"))?.S("name")
            );
            Ui.Field(form, "Modelo de crescimento e produção", model);
            Ui.Field(form, "Ano da versão", year);
            form.Children.Add(current);
        }
        string defaultFormula = growth
            ? definitions
                .FirstOrDefault(n => n!.S("id") == row.S("modelo", "gompertz"))
                ?.S("formula")
                ?? "b0 * exp(-exp(b1 - b2*t))"
            : "exp(b0 + b1*log(x1) + b2*log(x2))";
        var formula = Ui.Input(row.S("formula", defaultFormula));
        Ui.Field(form, "Fórmula", formula);
        form.Children.Add(extraCoefficientPanel);
        void SyncAdditionalCoefficients()
        {
            var names = Regex.Matches(formula.Text, @"\bb(?:[3-9]|[12]\d|3[01])\b").Select(m => m.Value)
                .Concat(row.AsObject().Select(p => p.Key).Where(key => Regex.IsMatch(key, @"^b(?:[3-9]|[12]\d|3[01])$")))
                .Distinct(StringComparer.Ordinal).OrderBy(key => int.Parse(key.AsSpan(1))).ToArray();
            foreach (string key in names)
                if (!extraCoefficientInputs.ContainsKey(key))
                {
                    var input = Ui.Input(row[key] is null ? "" : row.N(key).ToString("G12", System.Globalization.CultureInfo.CurrentCulture));
                    extraCoefficientInputs.Add(key, input);
                    Ui.Field(extraCoefficientPanel, key, input);
                }
        }
        SyncAdditionalCoefficients();
        formula.TextChanged += (_, _) => SyncAdditionalCoefficients();
        var inputs = row["entradas"]?.DeepClone().AsArray() ?? DefaultInputs(growth);
        var bindings = new StructuredEditor(
            new JsonObject { ["entradas"] = inputs },
            growthInputs: growth
        );
        form.Children.Add(
            Ui.Text(growth ? "Entradas e agregação por parcela" : "Entradas por árvore")
        );
        form.Children.Add(bindings);
        var siteIndexInputs = new Dictionary<string, TextBox>(StringComparer.Ordinal);
        if (growth)
        {
            string summary = FixedInputReferenceSummary(row);
            if (summary.Length > 0)
            {
                Ui.Section(form, "Referência das entradas fixas salvas no ajuste");
                Ui.Field(form, "X2 / IS", Ui.Text(summary, 12));
                Ui.AddHelp(form, "Esta referência é mantida fixa ao comparar ou projetar a curva. Modelos antigos podem não ter o critério de origem registrado.");
            }
            var siteIndexPredictors = inputs.OfType<JsonObject>()
                .Where(input => input.S("simbolo") != "t" && input.S("coluna").Equals("IS", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (siteIndexPredictors.Length > 0)
            {
                Ui.Section(form, "IS de referência para projeção");
                Ui.AddHelp(form, "Informe o IS fixo que esta equação usará no Ativo biológico. Ele vale para todas as unidades que usam este ID. Para calcular a média geral ou a média de um intervalo do ajuste, cadastre a curva pela janela do ajuste salvo; aqui é possível preencher ou corrigir o valor de referência manualmente.");
                var savedValues = row["fixed_inputs"] as JsonObject;
                var savedReferences = row["fixed_input_references"] as JsonObject;
                foreach (var predictor in siteIndexPredictors)
                {
                    string symbol = predictor.S("simbolo");
                    string currentValue = savedValues?[symbol]?.ToString()
                        ?? savedReferences?[symbol]?["value"]?.ToString()
                        ?? "";
                    var reference = Ui.Input(currentValue);
                    siteIndexInputs.Add(symbol, reference);
                    Ui.Field(form, $"IS fixo ({symbol})", reference);
                }
            }
        }
        var customId = Ui.Input(row.S("modelo", "personalizado"));
        if (growth)
            Ui.Field(form, "Identificador do modelo personalizado", customId);
        if (model != null)
            model.SelectionChanged += (_, _) =>
            {
                if (model.SelectedIndex < definitions.Count && model.SelectedIndex >= 0)
                {
                    var definition = definitions[model.SelectedIndex]!;
                    formula.Text = definition.S("formula");
                    name.Text = definition.S("name");
                }
            };
        if (!growth)
            volumeType.SelectionChanged += (_, _) =>
            {
                string selectedType = volumeType.SelectedItem?.ToString() ?? "VTCC";
                if (selectedType == "VTCC")
                {
                    volumeMode.ItemsSource = new[] { "direto" };
                    volumeMode.SelectedIndex = 0;
                }
                else
                {
                    volumeMode.ItemsSource = new[] { "direto", "razao" };
                    if (volumeMode.SelectedIndex < 0) volumeMode.SelectedIndex = 0;
                }
            };
        var apply = Ui.Button(index < 0 ? "Cadastrar modelo" : "Salvar modelo", () => { });
        var cancel = Ui.Button("Cancelar", () => { });
        cancel.IsCancel = true;
        var window = Ui.Dialog(
            growth ? "Modelo de crescimento e produção" : "Modelo volumétrico",
            Ui.WithFooter(Ui.Scroll(form), cancel, apply),
            760,
            850
        );
        apply.Click += async (_, _) =>
        {
            apply.IsEnabled = false;
            try
            {
                var request = new JsonObject
                {
                    ["op"] = growth ? "curve_set" : "model_set",
                    ["index"] = index,
                    ["id"] = id.Text.Trim(),
                    ["name"] = name.Text.Trim(),
                    ["b0"] = Ui.Number(b0.Text),
                    ["b1"] = Ui.Number(b1.Text),
                    ["b2"] = Ui.Number(b2.Text),
                    ["formula"] = formula.Text,
                    ["inputs"] = bindings.Read()["entradas"]!.DeepClone(),
                };
                if (!growth)
                {
                    var coefficients = new JsonObject();
                    foreach (var (key, input) in extraCoefficientInputs)
                        if (!string.IsNullOrWhiteSpace(input.Text)) coefficients[key] = Ui.Number(input.Text);
                    request["coefficients"] = coefficients;
                    request["volume_type"] = volumeType.SelectedItem?.ToString() ?? "VTCC";
                    request["volume_mode"] = volumeMode.SelectedItem?.ToString() ?? "direto";
                }
                if (growth)
                {
                    var coefficients = new JsonObject();
                    foreach (var (key, input) in extraCoefficientInputs)
                        if (!string.IsNullOrWhiteSpace(input.Text)) coefficients[key] = Ui.Number(input.Text);
                    request["coefficients"] = coefficients;
                    request["year"] = (int)Ui.Number(year.Text);
                    request["current"] = current.IsChecked == true;
                    bool custom = model!.SelectedIndex >= definitions.Count;
                    request["model"] = custom
                        ? customId.Text.Trim()
                        : definitions[model.SelectedIndex]!.S("id");
                    if (custom)
                        request["definition"] = new JsonObject
                        {
                            ["id"] = customId.Text.Trim(),
                            ["name"] = name.Text,
                            ["formula"] = formula.Text,
                            ["unit"] = "meses",
                            ["inputs"] = request["inputs"]!.DeepClone(),
                        };
                    if (siteIndexInputs.Count > 0)
                    {
                        var fixedValues = row["fixed_inputs"] is JsonObject oldValues
                            ? (JsonObject)oldValues.DeepClone() : new JsonObject();
                        var references = row["fixed_input_references"] is JsonObject oldReferences
                            ? (JsonObject)oldReferences.DeepClone() : new JsonObject();
                        foreach (var (symbol, input) in siteIndexInputs)
                        {
                            if (!double.TryParse(input.Text, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.CurrentCulture, out double value) || !double.IsFinite(value))
                                throw new InvalidOperationException($"Informe um valor de IS numérico e finito para {symbol}.");
                            double previousValue = Dendro.Core.JsonExtensions.Number(fixedValues[symbol], double.NaN);
                            fixedValues[symbol] = value;
                            if (!double.IsFinite(previousValue) || previousValue != value || references[symbol] is null)
                                references[symbol] = new JsonObject
                                {
                                    ["metadata_version"] = 1,
                                    ["column"] = "IS",
                                    ["method"] = "custom",
                                    ["value"] = value,
                                    ["count"] = 0,
                                };
                        }
                        request["fixed_inputs"] = fixedValues;
                        request["fixed_input_references"] = references;
                    }
                }
                await session.Mutate(request);
                Refresh();
                window.Close();
            }
            catch (Exception ex)
            {
                Ui.Error(ex);
            }
            finally
            {
                apply.IsEnabled = true;
            }
        };
        window.ShowDialog();
    }

    private static string FixedInputReferenceSummary(JsonObject model)
    {
        var values = model["fixed_inputs"] as JsonObject;
        if (values is null || values.Count == 0) return "";
        var references = model["fixed_input_references"] as JsonObject;
        return string.Join("; ", values.Select(pair =>
        {
            double value = Dendro.Core.JsonExtensions.Number(pair.Value, double.NaN);
            string number = double.IsFinite(value) ? value.ToString("G12", System.Globalization.CultureInfo.CurrentCulture) : "inválido";
            if (references?[pair.Key] is not JsonObject reference)
                return $"{pair.Key} = {number} (referência antiga sem critério registrado)";
            string method = reference.S("method") switch
            {
                "fit_mean" => $"média geral do ajuste, {reference.N("count"):N0} observações",
                "interval_mean" => $"média no intervalo de {reference.S("x1_column")} {reference.N("x1_min"):G6}–{reference.N("x1_max"):G6} {reference.S("x1_unit")} ({reference.N("count"):N0} observações)",
                "custom" => "valor informado",
                _ => "critério não identificado",
            };
            var source = reference["source_table"] as JsonObject;
            string sourcePath = source?.S("path") ?? "";
            string sourceLabel = sourcePath.Length > 0
                ? $" · origem: {System.IO.Path.GetFileName(sourcePath)} / {source.S("sheet")}, cabeçalho {source.N("header_row", 1)}"
                : "";
            string objective = reference.S("objective");
            string objectiveLabel = objective.Length > 0 ? $" · ajuste: {objective}, grupo {reference.S("group", "Global")}" : "";
            return $"{pair.Key} = {number} · {method}{sourceLabel}{objectiveLabel}";
        }));
    }

    private Task EditVersion(int index)
    {
        if (!growth || index < 0 || index >= Rows.Count || Rows[index] is not JsonObject row)
            return Task.CompletedTask;

        var year = Ui.Input(row.N("ano").ToString(System.Globalization.CultureInfo.InvariantCulture));
        var current = new CheckBox
        {
            Content = "Versão vigente para este ID",
            IsChecked = row.B("vigente", true),
            Margin = new Thickness(2, 7, 2, 5),
        };
        var form = Ui.Form();
        var idField = Ui.Input(row.S("codigo"));
        idField.IsReadOnly = true;
        Ui.Field(form, "ID", idField);
        Ui.Field(form, "Ano da versão", year);
        form.Children.Add(current);

        var save = Ui.Button("Salvar ano e vigência", () => { });
        var cancel = Ui.Button("Cancelar", () => { });
        var window = Ui.Dialog(
            "Editar ano e vigência",
            Ui.WithFooter(Ui.Scroll(form), cancel, save),
            480,
            360);
        cancel.Click += (_, _) => window.Close();
        save.Click += (_, _) =>
        {
            save.IsEnabled = false;
            try
            {
                if (!int.TryParse(year.Text, out int versionYear) || versionYear is < 1800 or > 9999)
                    throw new InvalidOperationException("Informe o ano da versão entre 1800 e 9999.");
                string id = row.S("codigo"), family = row.S("modelo");
                if (Rows.OfType<JsonObject>().Where((_, i) => i != index)
                    .Any(other => other.S("codigo") == id
                        && other.S("modelo") == family
                        && other.N("ano") == versionYear))
                    throw new InvalidOperationException("Já existe uma versão desse ID, modelo e ano.");

                row["ano"] = versionYear;
                row["vigente"] = current.IsChecked == true;
                if (current.IsChecked == true)
                    foreach (var other in Rows.OfType<JsonObject>().Where((other, i) => i != index
                        && other.S("codigo") == id))
                        other["vigente"] = false;
                session.Touch();
                Refresh();
                window.Close();
            }
            catch (Exception ex) { Ui.Error(ex); }
            finally { save.IsEnabled = true; }
        };
        window.ShowDialog();
        return Task.CompletedTask;
    }
}

using System.Data;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dendro.Core.Regression;

namespace Dendro.Desktop;

internal sealed class SiteIndexModelsView : DockPanel, IContextRibbonActions
{
    private readonly MainWindow owner;
    private readonly ProjectSession session;
    private readonly DataGrid grid = new();
    private readonly Button editButton;
    private readonly Button removeButton;
    private readonly Button currentButton;
    private readonly Button deactivateButton;
    private readonly StackPanel ribbonActions = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    public bool UseRibbonActions => true;
    public string RibbonTabHeader => "Tabela";
    private JsonArray Models => session.Meta.Arr("site_index_models");

    internal SiteIndexModelsView(MainWindow owner, ProjectSession session)
    {
        this.owner = owner;
        this.session = session;
        LastChildFill = true;

        editButton = ContextRibbonActions.Action(owner, "Editar selecionado", CommandIconKind.Rename, () => _ = owner.Execute(() => Edit(SelectedModelIndex())));
        currentButton = ContextRibbonActions.Action(owner, "Tornar vigente", CommandIconKind.Activate, () => _ = owner.Execute(ActivateSelected));
        deactivateButton = ContextRibbonActions.Action(owner, "Desabilitar vigente", CommandIconKind.Deactivate, () => _ = owner.Execute(DeactivateSelected));
        removeButton = ContextRibbonActions.Action(owner, "Excluir selecionados", CommandIconKind.Remove, () => _ = owner.Execute(RemoveSelected));
        ribbonActions.Children.Add(ContextRibbonActions.Group(owner, "Modelo",
            editButton, currentButton, deactivateButton));
        ribbonActions.Children.Add(ContextRibbonActions.Separator());
        ribbonActions.Children.Add(ContextRibbonActions.Group(owner, "Catálogo",
            removeButton,
            ContextRibbonActions.Action(owner, "Exportar", CommandIconKind.Export,
                () => _ = owner.Execute(() => TableGridExport.Export(owner, grid, "Modelos_de_indice_de_sitio.xlsx")))));

        grid.AutoGenerateColumns = false;
        grid.IsReadOnly = true;
        grid.CanUserAddRows = false;
        grid.SelectionMode = DataGridSelectionMode.Extended;
        grid.SelectionUnit = DataGridSelectionUnit.FullRow;
        DataGridClipboard.Attach(grid);
        grid.MinColumnWidth = 75;
        grid.Columns.Add(Column("ID", "ID", 100));
        grid.Columns.Add(Column("Modelo", "Modelo", 175));
        grid.Columns.Add(Column("Ano", "Ano", 65));
        grid.Columns.Add(Column("Vigente", "Vigente", 65));
        grid.Columns.Add(Column("b0", "b0", 80));
        grid.Columns.Add(Column("b1", "b1", 80));
        grid.Columns.Add(Column("b2", "b2", 80));
        grid.Columns.Add(Column("b3", "b3", 80));
        grid.Columns.Add(Column("Fórmula", "Fórmula", new DataGridLength(1, DataGridLengthUnitType.Star)));
        grid.Columns.Add(Column("Entradas esperadas", "Entradas esperadas", 180));
        grid.Columns.Add(Column("Espécie / material", "Espécie / material", 150));
        grid.Columns.Add(Column("Idade-base", "Idade-base", 85));
        grid.Columns.Add(Column("Unidade", "Unidade", 70));
        grid.SelectionChanged += (_, _) => UpdateActions();
        grid.MouseDoubleClick += async (_, _) => { if (SelectedModelIndex() >= 0) await Edit(SelectedModelIndex()); };
        Children.Add(grid);
        Refresh();
    }

    public void AttachRibbonActions(Panel target) => ContextRibbonActions.Attach(ribbonActions, target);
    public void DetachRibbonActions() => ContextRibbonActions.Detach(ribbonActions);

    private static DataGridTextColumn Column(string header, string binding, double width) =>
        new() { Header = header, Binding = new System.Windows.Data.Binding(binding), Width = width };

    private static DataGridTextColumn Column(string header, string binding, DataGridLength width) =>
        new() { Header = header, Binding = new System.Windows.Data.Binding(binding), Width = width };

    private void Refresh()
    {
        var table = new DataTable();
        foreach (string column in new[] { "ID", "Modelo", "Ano", "Vigente", "b0", "b1", "b2", "b3", "Fórmula", "Entradas esperadas", "Espécie / material", "Idade-base", "Unidade" })
            table.Columns.Add(column);
        table.Columns.Add("__source_index", typeof(int));
        for (int index = 0; index < Models.Count; index++)
        {
            if (Models[index] is not JsonObject row) continue;
            double[] coefficients = (row["coefficients"] as JsonArray ?? []).Select(value => JsonExtensions.Number(value)).ToArray();
            string inputs = string.Join("; ", (row["entradas"] as JsonArray ?? []).OfType<JsonObject>()
                .Select(input => $"{input.S("simbolo")} = {input.S("origem")}.{input.S("coluna")} [{input.S("unidade")}] × {input.N("fator", 1):G5}"));
            table.Rows.Add(row.S("codigo"), row.S("modelo"), row.N("ano"), row.B("vigente", true) ? "Sim" : "Não",
                Coefficient(coefficients, 0), Coefficient(coefficients, 1), Coefficient(coefficients, 2), Coefficient(coefficients, 3),
                row.S("formula"), inputs, row.S("species"), row.N("reference_age"), row.S("age_unit"), index);
        }
        grid.ItemsSource = table.DefaultView;
        UpdateActions();
    }

    private static string Coefficient(double[] values, int index) => index < values.Length ? values[index].ToString("G8") : "";

    private void UpdateActions()
    {
        int index = SelectedModelIndex();
        bool singleSelected = grid.SelectedItems.Count == 1 && index >= 0 && index < Models.Count;
        int[] selected = SelectedModelIndices();
        editButton.IsEnabled = singleSelected;
        removeButton.IsEnabled = selected.Length > 0;
        currentButton.IsEnabled = selected.Any(selectedIndex => !Models[selectedIndex]!.B("vigente", true));
        deactivateButton.IsEnabled = selected.Any(selectedIndex => Models[selectedIndex]!.B("vigente", true));
        string label = selected.Length > 1 ? "Tornar vigentes as versões selecionadas" : "Tornar vigente para este ID";
        System.Windows.Automation.AutomationProperties.SetName(currentButton, label);
        currentButton.ToolTip = selected.Length > 1
            ? label + ". Ativa uma versão por ID; selecione no máximo uma versão de cada ID."
            : label;
        deactivateButton.ToolTip = selected.Length > 1
            ? "Desabilita a vigência das versões selecionadas."
            : "Desabilita a vigência desta versão.";
    }

    private int SelectedModelIndex() => grid.SelectedItem is DataRowView row
        ? Convert.ToInt32(row.Row["__source_index"], System.Globalization.CultureInfo.InvariantCulture)
        : -1;

    private int[] SelectedModelIndices() => grid.SelectedItems.OfType<DataRowView>()
        .Select(row => Convert.ToInt32(row.Row["__source_index"], System.Globalization.CultureInfo.InvariantCulture))
        .Where(index => index >= 0 && index < Models.Count)
        .Distinct()
        .ToArray();

    private Task Edit(int index)
    {
        if (index < 0 || index >= Models.Count || Models[index] is not JsonObject model) return Task.CompletedTask;
        var code = Ui.Input(model.S("codigo"));
        var modelName = Ui.Input(model.S("modelo"));
        var name = Ui.Input(model.S("name"));
        var year = Ui.Input(model.N("ano").ToString());
        var species = Ui.Input(model.S("species"));
        var referenceAge = Ui.Input(model.N("reference_age").ToString(System.Globalization.CultureInfo.InvariantCulture));
        var unit = Ui.Combo(["anos", "meses"], model.S("age_unit"));
        var formula = Ui.Input(model.S("formula"));
        var current = new CheckBox { Content = "Versão vigente para este ID", IsChecked = model.B("vigente", true), Margin = new Thickness(2, 7, 2, 5) };
        var coefficientValues = (model["coefficients"] as JsonArray ?? []).ToArray();
        var coefficients = coefficientValues.Select(value => Ui.Input(JsonExtensions.Number(value).ToString("G17", System.Globalization.CultureInfo.InvariantCulture))).ToArray();
        string[] sourcePredictors = (model["source_predictors"] as JsonArray ?? []).Select(value => value?.GetValue<string>() ?? "").ToArray();
        var ageColumn = Ui.Input(sourcePredictors.FirstOrDefault() ?? "");

        var form = Ui.Form();
        Ui.Section(form, "Identificação da equação");
        Ui.Field(form, "ID da equação", code);
        Ui.Field(form, "Nome do modelo", name);
        Ui.Field(form, "Modelo", modelName);
        Ui.Field(form, "Ano da versão", year);
        form.Children.Add(current);
        Ui.Section(form, "Índice de sítio");
        Ui.Field(form, "Espécie / material genético", species);
        Ui.Field(form, "Idade-base", referenceAge);
        Ui.Field(form, "Unidade de idade", unit);
        Ui.Section(form, "Equação e entradas");
        Ui.Field(form, "Fórmula", formula);
        for (int i = 0; i < coefficients.Length; i++) Ui.Field(form, "b" + i, coefficients[i]);
        Ui.Field(form, "Coluna de idade (t)", ageColumn);
        var save = Ui.Button("Salvar modelo", () => { });
        var cancel = Ui.Button("Cancelar", () => { });
        var window = Ui.Dialog("Editar modelo de índice de sítio", Ui.WithToolbar(Ui.Scroll(form), cancel, save), 720, 840);
        cancel.Click += (_, _) => window.Close();
        save.Click += (_, _) =>
        {
            save.IsEnabled = false;
            try
            {
                string id = code.Text.Trim(), displayName = name.Text.Trim(), family = modelName.Text.Trim();
                if (id.Length is < 1 or > 31 || id.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_')))
                    throw new InvalidOperationException("Use um ID de até 31 caracteres com letras, números, hífen ou sublinhado.");
                if (displayName.Length is < 1 or > 120 || family.Length is < 1 or > 120)
                    throw new InvalidOperationException("Informe o nome e o modelo.");
                if (!int.TryParse(year.Text, out int versionYear) || versionYear is < 1800 or > 9999)
                    throw new InvalidOperationException("Informe o ano da versão entre 1800 e 9999.");
                if (Models.OfType<JsonObject>().Where((_, i) => i != index).Any(row => row.S("codigo").Equals(id, StringComparison.OrdinalIgnoreCase) && row.N("ano") == versionYear))
                    throw new InvalidOperationException("Já existe uma versão desse ID para o ano informado.");
                double baseAge = Ui.Number(referenceAge.Text);
                if (!double.IsFinite(baseAge) || baseAge <= 0) throw new InvalidOperationException("A idade-base deve ser positiva.");
                string ageUnit = unit.SelectedItem?.ToString() ?? "";
                if (ageUnit is not ("anos" or "meses")) throw new InvalidOperationException("Selecione anos ou meses.");
                if (string.IsNullOrWhiteSpace(ageColumn.Text)) throw new InvalidOperationException("Informe a coluna de idade (t).");
                var values = coefficients.Select(field => Ui.Number(field.Text)).ToArray();
                var predictorColumns = new JsonArray(JsonValue.Create(ageColumn.Text.Trim()));
                var updated = new SavedRegressionModel(model.S("id"), displayName, 1, formula.Text.Trim(), values,
                    predictorColumns.Select(value => value!.GetValue<string>()).ToArray());
                RegressionApplication.Validate(updated);

                model["codigo"] = id; model["name"] = displayName; model["modelo"] = family;
                model["ano"] = versionYear; model["vigente"] = current.IsChecked == true;
                model["species"] = species.Text.Trim(); model["reference_age"] = baseAge; model["age_unit"] = ageUnit;
                model["formula"] = updated.Formula;
                model["coefficients"] = new JsonArray(values.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());
                for (int i = 0; i < values.Length; i++) model["b" + i] = values[i];
                model["source_predictors"] = predictorColumns.DeepClone();
                model["entradas"] = new JsonArray(new JsonObject
                {
                    ["simbolo"] = "t", ["origem"] = "entrada", ["coluna"] = ageColumn.Text.Trim(),
                    ["unidade"] = ageUnit, ["fator"] = 1, ["agregacao"] = "media",
                });
                if (current.IsChecked == true)
                    foreach (var other in Models.OfType<JsonObject>().Where((other, i) => i != index && other.S("codigo") == id)) other["vigente"] = false;
                RegressionApplication.ValidateCatalog(Models);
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

    private Task ActivateSelected()
    {
        int[] selectedIndices = SelectedModelIndices();
        if (selectedIndices.Length == 0) return Task.CompletedTask;
        string[] ids = selectedIndices.Select(index => Models[index]!.S("codigo")).ToArray();
        var duplicateIds = ids.GroupBy(id => id, StringComparer.Ordinal).Where(group => group.Count() > 1)
            .Select(group => group.Key).ToArray();
        if (duplicateIds.Length > 0)
            throw new InvalidOperationException("Selecione apenas uma versão de cada ID. IDs repetidos: " + string.Join(", ", duplicateIds.Take(8))
                + (duplicateIds.Length > 8 ? $" e mais {duplicateIds.Length - 8:N0}." : "."));
        var selectedById = selectedIndices.ToDictionary(index => Models[index]!.S("codigo"), index => index, StringComparer.Ordinal);
        for (int i = 0; i < Models.Count; i++)
            if (Models[i] is JsonObject item && selectedById.TryGetValue(item.S("codigo"), out int selectedIndex))
                item["vigente"] = i == selectedIndex;
        session.Touch();
        Refresh();
        owner.Log($"{selectedIndices.Length:N0} versão(ões) de índice de sítio tornada(s) vigente(s), uma por ID.");
        return Task.CompletedTask;
    }

    private Task DeactivateSelected()
    {
        int[] selectedIndices = SelectedModelIndices();
        if (selectedIndices.Length == 0) return Task.CompletedTask;
        foreach (int index in selectedIndices)
            if (Models[index] is JsonObject model)
                model["vigente"] = false;
        session.Touch();
        Refresh();
        owner.Log($"Vigência desabilitada para {selectedIndices.Length:N0} modelo(s) de índice de sítio.");
        return Task.CompletedTask;
    }

    private Task RemoveSelected()
    {
        int[] indices = grid.SelectedItems.Cast<DataRowView>()
            .Select(row => Convert.ToInt32(row.Row["__source_index"], System.Globalization.CultureInfo.InvariantCulture))
            .Distinct()
            .OrderByDescending(index => index)
            .ToArray();
        if (indices.Length == 0) return Task.CompletedTask;
        string names = string.Join(", ", indices.Take(3).Select(index => Models[index]?.S("name", Models[index]?.S("codigo") ?? "") ?? ""));
        string suffix = indices.Length > 3 ? $" e mais {indices.Length - 3:N0}" : "";
        if (!Ui.Confirm("Excluir modelos de índice de sítio", $"Excluir {indices.Length:N0} modelo(s) selecionado(s) do catálogo?\n\n{names}{suffix}", "Excluir", true)) return Task.CompletedTask;
        foreach (int index in indices) Models.RemoveAt(index);
        session.Touch();
        Refresh();
        owner.Log($"{indices.Length:N0} modelo(s) excluídos do catálogo de índice de sítio.");
        return Task.CompletedTask;
    }
}

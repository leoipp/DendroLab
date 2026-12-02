using System.IO;
using System.Windows;
using System.Windows.Controls;
using Dendro.Core.Tabular;

namespace Dendro.Desktop;

internal sealed class PairedMeasurementsView : ToolFormView
{
    private sealed record SourceChoice(string Name, string ProjectPath, TableSource Table);

    private readonly MainWindow owner;
    private readonly ProjectSession session;
    private readonly ComboBox source = Ui.Combo([]), date = Ui.Combo([]), aggregation = Ui.Combo([
        "Somar valores repetidos", "Calcular a média", "Usar o maior valor", "Usar o menor valor", "Exigir um único valor"
    ]);
    private readonly ComboBox format = Ui.Combo(["Amplo · uma linha por chave", "Longitudinal · uma linha por par"]),
        pairing = Ui.Combo(["Sequenciais · i1–i2, i2–i3…", "Todos os pares · i1–i2, i1–i3…"]);
    private readonly ListBox values = new() { SelectionMode = SelectionMode.Multiple, MinHeight = 100, MaxHeight = 190 };
    private readonly CheckBox trees = new() { Content = "Árvore", IsChecked = true };
    private readonly CheckBox plots = new() { Content = "Parcela" };
    private readonly CheckBox stands = new() { Content = "Talhão" };
    private readonly CheckBox lots = new() { Content = "Lote" };
    private readonly CheckBox projects = new() { Content = "Projeto" };
    private readonly TextBox outputName = Ui.Input("Medicoes_pareadas");
    private readonly TextBlock status = Ui.Text("");
    private readonly TextBlock keySummary = Ui.Text("");
    private string[] treeKeyColumns = [], plotKeyColumns = [], standKeyColumns = [], lotKeyColumns = [], projectKeyColumns = [];
    private string[] standBaseKeyColumns = [], lotBaseKeyColumns = [];
    private SourceChoice[] choices = [];
    private bool loading;

    internal PairedMeasurementsView(MainWindow owner, ProjectSession session)
    {
        this.owner = owner;
        this.session = session;
        SetForm(BuildForm());

        source.SelectionChanged += async (_, _) =>
        {
            if (!loading) await owner.Execute(LoadColumns);
        };
    }

    private StackPanel BuildForm()
    {
        var form = Ui.Form();
        form.Children.Add(owner.ToolHeader("Parear medições"));
        Ui.Section(form, "Origem e período");
        Ui.Field(form, "Tabela com as medições", source);
        Ui.Field(form, "Coluna de ano ou data de medição", date);
        Ui.Field(form, "Campos que serão comparados ao longo do tempo (selecione vários)", values);
        Ui.Section(form, "Nível do pareamento");
        var levelChoices = new WrapPanel { Margin = new Thickness(0, 2, 0, 4) };
        foreach (var check in new[] { trees, plots, stands, lots, projects })
        {
            check.Margin = new Thickness(0, 2, 18, 2);
            levelChoices.Children.Add(check);
        }
        form.Children.Add(levelChoices);
        form.Children.Add(keySummary);
        Ui.AddHelp(form, "Selecione um ou mais níveis. Árvore, parcela, talhão e lote usam as chaves de Projeto > Configurações > Identificação. A data é removida da identidade para encontrar a mesma unidade em ocasiões distintas; a origem não é acrescentada automaticamente. Projeto usa Contexto_ID ou Grupo. Uma tabela separada é criada para cada nível selecionado.");
        Ui.Section(form, "Formato do resultado");
        Ui.Field(form, "Organização das medições", format);
        Ui.Field(form, "Pares longitudinais", pairing);
        Ui.AddHelp(form, "Amplo mantém uma linha por chave e cria colunas para cada ano. Longitudinal cria uma linha por chave e par de ocasiões, com valores de i1 e i2 lado a lado. Sequenciais compara ocasiões vizinhas; todos os pares gera todas as combinações, como i1–i2, i1–i3 e i2–i3.");
        format.SelectionChanged += (_, _) => pairing.IsEnabled = format.SelectedIndex == 1;
        pairing.IsEnabled = false;
        Ui.Field(form, "Quando houver mais de um registro para a mesma chave e ano", aggregation);
        Ui.AddHelp(form, "Soma é adequada a volumes por árvore quando o resultado é por parcela. Para indicadores por hectare ou valores repetidos da parcela, escolha Média. Exigir um único valor evita agregar e interrompe a operação ao encontrar duplicatas.");
        Ui.Section(form, "Resultado");
        Ui.Field(form, "Nome base das tabelas", outputName);
        SetPrimaryAction(Ui.AsyncButton("Gerar dados pareados", () => owner.Execute(Run)));
        form.Children.Add(status);
        return form;
    }

    internal async Task Initialize(string? selectedPath = null)
    {
        loading = true;
        choices = await Task.Run(() => BuildChoices(selectedPath));
        source.ItemsSource = choices.Select(c => c.Name).ToArray();
        int selected = selectedPath == null ? -1 : Array.FindIndex(choices, c =>
            string.Equals(c.ProjectPath, selectedPath, StringComparison.OrdinalIgnoreCase));
        if (selected < 0)
        {
            string latest = session.Meta.Arr("processing_results").OrderByDescending(r => r.S("created")).FirstOrDefault().S("path");
            selected = Array.FindIndex(choices, c => string.Equals(c.ProjectPath, latest, StringComparison.OrdinalIgnoreCase));
        }
        source.SelectedIndex = selected >= 0 ? selected : choices.Length > 0 ? 0 : -1;
        loading = false;
        if (source.SelectedIndex >= 0) await LoadColumns();
        else status.Text = "Adicione uma tabela de medições ao projeto para começar.";
    }

    private SourceChoice[] BuildChoices(string? selectedPath)
    {
        var result = new List<SourceChoice>();
        foreach (string path in session.Files.Where(session.IsTabular))
        {
            string resolved = session.Resolve(path);
            string[] tables;
            try { tables = TableStore.Tables(resolved); }
            catch (IOException) { continue; }
            catch (InvalidDataException) { continue; }
            foreach (string table in tables)
            {
                var options = session.ExcelOptions(path);
                var source = new TableSource(resolved, table,
                    session.IsSpreadsheet(path) ? (int)options.N("header_row", 1) : 1);
                string display = session.ContentName(path) + (tables.Length > 1 ? " · " + table : "");
                result.Add(new(display, path, source));
            }
        }
        return result.ToArray();
    }

    private async Task LoadColumns()
    {
        if (source.SelectedIndex < 0 || source.SelectedIndex >= choices.Length) return;
        var selected = choices[source.SelectedIndex];
        string[] columns = await Task.Run(() =>
        {
            using var cursor = new TableCursor(selected.Table);
            return cursor.Columns;
        });
        var config = session.Data!;
        var inputMap = config.At("arquivo_entrada.colunas");
        string Resolve(string token) => inputMap?[token] is System.Text.Json.Nodes.JsonValue
            ? inputMap.S(token) : token;
        string mappedDate = config.At("arquivo_entrada.colunas").S("data_medicao", "Data_Medicao");
        string[] dateNames = [mappedDate, "Data_Medicao", "Data de medição", "Ano_Medicao", "Data", "Ano", "year"];
        string[] tree = config.At("identificacao.arvore") is System.Text.Json.Nodes.JsonArray treeConfig
            ? treeConfig.Select(n => Resolve(n!.GetValue<string>())).ToArray() : [];
        string[] plot = config.At("identificacao.parcela") is System.Text.Json.Nodes.JsonArray plotConfig
            ? plotConfig.Select(n => Resolve(n!.GetValue<string>())).ToArray() : [];
        string[] candidates = dateNames.Select(Resolve).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        string selectedDate = candidates.FirstOrDefault(candidate => columns.Contains(candidate, StringComparer.OrdinalIgnoreCase))
            ?? columns.FirstOrDefault(c => c.Contains("data", StringComparison.OrdinalIgnoreCase) || c.Contains("ano", StringComparison.OrdinalIgnoreCase))
            ?? "";
        loading = true;
        date.ItemsSource = columns;
        date.SelectedItem = selectedDate;
        values.ItemsSource = columns;
        values.SelectedItems.Clear();
        string[] preferredValues = ["VTCC_m3_ha", "Volume_m3_ha", "VTCC_ha", "Fustes_ha", "VMI_m3_fuste", "VMI", "Idade_anos"];
        foreach (string field in preferredValues.Where(field => columns.Contains(field, StringComparer.Ordinal)))
            values.SelectedItems.Add(field);
        if (values.SelectedItems.Count == 0)
        {
            string? volume = columns.FirstOrDefault(c => c.Contains("volume", StringComparison.OrdinalIgnoreCase));
            if (volume != null) values.SelectedItems.Add(volume);
        }
        var excludedDates = dateNames.Concat(candidates).ToHashSet(StringComparer.OrdinalIgnoreCase);
        treeKeyColumns = tree.Distinct(StringComparer.Ordinal)
            .Where(key => columns.Contains(key, StringComparer.Ordinal) && !excludedDates.Contains(key)).ToArray();
        plotKeyColumns = plot.Distinct(StringComparer.Ordinal)
            .Where(key => columns.Contains(key, StringComparer.Ordinal) && !excludedDates.Contains(key)).ToArray();
        if (plotKeyColumns.Length == 0 && columns.Contains("Parcela", StringComparer.Ordinal))
            plotKeyColumns = new[] { "Talhão", "Parcela", "Lote" }
                .Where(key => columns.Contains(key, StringComparer.Ordinal)).ToArray();
        string[] ConfiguredKeys(string level, string fallback) =>
            (config.At($"identificacao.{level}") is System.Text.Json.Nodes.JsonArray configured
                ? configured.Select(node => Resolve(node!.GetValue<string>())).ToArray()
                : [Resolve(fallback)])
            .Distinct(StringComparer.Ordinal)
            .Where(key => columns.Contains(key, StringComparer.Ordinal))
            .ToArray();
        standBaseKeyColumns = ConfiguredKeys("talhao", inputMap.S("talhao", "Talhão"));
        lotBaseKeyColumns = ConfiguredKeys("lote", inputMap.S("lote", "Lote"));
        string[] contextColumns = new[] { "Contexto_ID", "Base_Origem", "Tipo_Inventario" }
            .Where(key => columns.Contains(key, StringComparer.Ordinal)).ToArray();
        projectKeyColumns = contextColumns.Length > 0 ? contextColumns
            : columns.Contains("Grupo", StringComparer.Ordinal) ? ["Grupo"] : [];
        standBaseKeyColumns = standBaseKeyColumns.Where(key => !excludedDates.Contains(key)).ToArray();
        lotBaseKeyColumns = lotBaseKeyColumns.Where(key => !excludedDates.Contains(key)).ToArray();
        UpdateKeySummary();
        loading = false;
        status.Text = columns.Length == 0 ? "A origem não tem colunas disponíveis." : "Chaves carregadas das configurações do projeto.";
    }

    private void UpdateKeySummary()
    {
        standKeyColumns = standBaseKeyColumns;
        lotKeyColumns = lotBaseKeyColumns;
        keySummary.Text = "Chaves encontradas · árvore: " + FormatKeys(treeKeyColumns)
            + " · parcela: " + FormatKeys(plotKeyColumns)
            + " · talhão: " + FormatKeys(standKeyColumns)
            + " · lote: " + FormatKeys(lotKeyColumns)
            + " · projeto: " + FormatKeys(projectKeyColumns);
    }

    private async Task Run()
    {
        if (source.SelectedIndex < 0 || source.SelectedIndex >= choices.Length)
            throw new InvalidOperationException("Selecione uma tabela com medições.");
        var selected = choices[source.SelectedIndex];
        if (date.SelectedItem is not string dateColumn)
            throw new InvalidOperationException("Selecione a coluna de ano/data.");
        string[] selectedValues = values.SelectedItems.Cast<string>().ToArray();
        if (selectedValues.Length == 0)
            throw new InvalidOperationException("Selecione um ou mais campos para comparar ao longo do tempo.");
        string[] levels = new[]
        {
            (trees, "arvore", "Árvores", treeKeyColumns),
            (plots, "parcela", "Parcelas", plotKeyColumns),
            (stands, "talhao", "Talhões", standKeyColumns),
            (lots, "lote", "Lotes", lotKeyColumns),
            (projects, "projeto", "Projeto", projectKeyColumns),
        }.Where(item => item.Item1.IsChecked == true).Select(item => item.Item2).ToArray();
        if (levels.Length == 0) throw new InvalidOperationException("Selecione ao menos um nível: árvore, parcela, talhão, lote ou projeto.");
        foreach (var item in new[]
        {
            (trees, "arvore", treeKeyColumns), (plots, "parcela", plotKeyColumns),
            (stands, "talhao", standKeyColumns), (lots, "lote", lotKeyColumns),
        }.Where(item => item.Item1.IsChecked == true && item.Item3.Length == 0))
            throw new InvalidOperationException($"Não há chaves de {item.Item2} disponíveis nessa origem.");
        string baseName = TableTools.SuggestedName(outputName.Text);
        string formatSuffix = format.SelectedIndex == 1 ? " · Longitudinal" : "";
        var levelLabels = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["arvore"] = "Árvores", ["parcela"] = "Parcelas", ["talhao"] = "Talhões", ["lote"] = "Lotes", ["projeto"] = "Projeto",
        };
        string[] proposed = levels.Select(level => TableTools.SuggestedName(baseName + " · " + levelLabels[level] + formatSuffix)).ToArray();
        string bank = session.Resolve(session.Meta.S("database_path"));
        var existing = await Task.Run(() => TableStore.Tables(bank));
        if (proposed.Any(name => existing.Contains(name, StringComparer.Ordinal)))
            throw new InvalidOperationException("Já existe uma tabela com esse nome no banco do projeto. Informe outro nome base.");
        var options = new PairedMeasurementOptions(
            dateColumn, selectedValues, treeKeyColumns, plotKeyColumns, levels,
            new[] { "sum", "mean", "max", "min", "unique" }[aggregation.SelectedIndex < 0 ? 0 : aggregation.SelectedIndex],
            format.SelectedIndex == 1 ? "longitudinal" : "wide",
            pairing.SelectedIndex == 1 ? "all" : "sequential",
            standKeyColumns, lotKeyColumns, projectKeyColumns
        );
        string folder = session.ProjectWorkFolder();
        var cancellation = owner.OperationCancellation;
        var progress = owner.StartTableOperation(format.SelectedIndex == 1 ? "Organizando pares longitudinais…" : "Pareando medições por chave e ano…");
        PairedMeasurementsResult? result = null;
        try
        {
            result = await Task.Run(() => PairedMeasurements.Create(selected.Table, folder, baseName, options, cancellation, progress));
            await session.AddTableResults(result.Tables, selected.ProjectPath, selected.Table.Table);
        }
        finally
        {
            foreach (var table in result?.Tables ?? [])
                if (File.Exists(table.Path)) File.Delete(table.Path);
        }
        if (result == null) return;
        foreach (var table in result.Tables)
        {
            string reference = Path.Combine(session.Meta.S("database_path"), Path.GetFileName(table.Path));
            session.RenameContent(reference, table.Table);
            await owner.OpenTable(reference, table.Table);
        }
        string resultFormat = format.SelectedIndex == 1
            ? pairing.SelectedIndex == 1 ? "longitudinal · todos os pares" : "longitudinal · pares sequenciais"
            : "amplo";
        status.Text = $"Formato {resultFormat} · {result.ReadRows:N0} linhas lidas · {result.InvalidDates:N0} datas inválidas · {result.EmptyKeys:N0} chaves vazias · {result.DuplicateKeyYears:N0} chave/ano repetidos · N por unidade e ocasião incluído.";
        owner.Log($"Pareamento {resultFormat} concluído: {string.Join("; ", result.Tables.Select(t => $"{t.Table}: {t.Rows:N0} linhas"))}. {selectedValues.Length:N0} campos comparados; N por unidade e ocasião incluído.");
    }

    private static string FormatKeys(string[] keys) => keys.Length == 0 ? "não configuradas na origem" : string.Join(", ", keys);
}

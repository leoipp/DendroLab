using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Dendro.Core.Regression;

namespace Dendro.Desktop;

internal sealed partial class ChartView
{
    private sealed record FitBatchTarget(JsonObject Chart, CheckBox Check);
    private sealed record FitBatchModel(JsonObject Model, CheckBox Check);

    private async Task GenerateFitBatch()
    {
        if (!fitting)
            throw new InvalidOperationException("O ajuste em lote está disponível em Ajuste de regressão.");

        var objectiveSettings = Collect();
        var charts = session.Meta.Arr("charts").OfType<JsonObject>()
            .Select(chart => chart.DeepClone().AsObject()).ToArray();
        if (charts.Length == 0)
            throw new InvalidOperationException("Crie ao menos um gráfico antes de iniciar o ajuste em lote.");

        var targetChecks = new List<FitBatchTarget>();
        foreach (var chart in charts)
        {
            var check = new CheckBox
            {
                Content = new TextBlock { Text = GraphLabel(chart), TextWrapping = TextWrapping.Wrap },
                IsChecked = Identity(chart) == Identity(config),
                Margin = new Thickness(4, 6, 4, 6),
                    MinHeight = 28,
            };
            targetChecks.Add(new(chart, check));
        }

        var modelChecks = (metadata["models"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Select(model => new FitBatchModel(
                model.DeepClone().AsObject(),
                new CheckBox
                {
                    Content = $"{model.S("name")} ({(int)model.N("predictors", 1)}P)",
                    Margin = new Thickness(4, 6, 4, 6),
                    MinHeight = 28,
                }
            )).ToArray();
        if (modelChecks.Length == 0)
            throw new InvalidOperationException("Não há modelos de regressão cadastrados.");

        string[] columns = x2.Items.Cast<object>().Select(item => item.ToString() ?? "")
            .Where(value => value.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
        var x2Batch = Ui.Combo(columns, x2.SelectedItem?.ToString());
        var x3Batch = Ui.Combo(columns, x3.SelectedItem?.ToString());
        var x2FieldBatch = new StackPanel();
        Ui.Field(x2FieldBatch, "Variável X2 usada nos modelos 2P e 3P", x2Batch);
        var x3FieldBatch = new StackPanel();
        Ui.Field(x3FieldBatch, "Variável X3 usada nos modelos 3P", x3Batch);

        var showCurrentBatch = new CheckBox
        {
            Content = "Mostrar curva vigente do catálogo em cada gráfico",
            IsChecked = config.B("show_current_curve"),
            Margin = new Thickness(2, 5, 2, 5),
        };
        var currentSourceBatch = Ui.Combo(["Regressão salva", "Índice de sítio", "Crescimento e produção"]);
        currentSourceBatch.SelectedIndex = Math.Clamp((int)config.N("current_curve_source"), 0, 2);
        currentSourceBatch.IsEnabled = showCurrentBatch.IsChecked == true;
        showCurrentBatch.Checked += (_, _) => currentSourceBatch.IsEnabled = true;
        showCurrentBatch.Unchecked += (_, _) => currentSourceBatch.IsEnabled = false;
        var saveBatchRegressions = new CheckBox
        {
            Content = "Salvar automaticamente os ajustes convergidos em Regressões salvas",
            IsChecked = false,
            Margin = new Thickness(2, 5, 2, 5),
        };

        var count = Ui.Text("");
        var message = Ui.Text("");
        void UpdateBatchSelection()
        {
            var selectedModels = modelChecks.Where(item => item.Check.IsChecked == true).ToArray();
            int maxPredictors = selectedModels.Select(item => (int)item.Model.N("predictors", 1)).DefaultIfEmpty(1).Max();
            x2FieldBatch.Visibility = maxPredictors >= 2 ? Visibility.Visible : Visibility.Collapsed;
            x3FieldBatch.Visibility = maxPredictors >= 3 ? Visibility.Visible : Visibility.Collapsed;
            count.Text = $"{targetChecks.Count(item => item.Check.IsChecked == true)} gráfico(s) · {selectedModels.Length} modelo(s) selecionado(s).";
        }
        foreach (var item in modelChecks)
        {
            item.Check.Checked += (_, _) =>
            {
                message.Text = "";
                UpdateBatchSelection();
            };
            item.Check.Unchecked += (_, _) => UpdateBatchSelection();
        }
        foreach (var item in targetChecks)
        {
            item.Check.Checked += (_, _) => UpdateBatchSelection();
            item.Check.Unchecked += (_, _) => UpdateBatchSelection();
        }

        var modelList = new StackPanel();
        foreach (var item in modelChecks)
            modelList.Children.Add(item.Check);
        var graphList = new StackPanel();
        foreach (var item in targetChecks)
            graphList.Children.Add(item.Check);
        var modelBox = BatchList(modelList, 210);
        var graphBox = BatchList(graphList, 210);
        var form = Ui.Form();
        Ui.Section(form, "Regressão em lote");
        Ui.AddHelp(form, "Selecione os modelos e os gráficos que deseja ajustar. Cada resultado será aberto como um documento de Ajuste de regressão; eixos, filtros e grupos vêm do gráfico de origem.");
        Ui.Section(form, "1. Modelos de regressão");
        form.Children.Add(BatchSelection(modelChecks.Select(item => item.Check)));
        form.Children.Add(modelBox);
        Ui.Section(form, "2. Gráficos de origem");
        form.Children.Add(BatchSelection(targetChecks.Select(item => item.Check)));
        form.Children.Add(graphBox);
        Ui.Section(form, "Variáveis dos modelos");
        form.Children.Add(x2FieldBatch);
        form.Children.Add(x3FieldBatch);
        Ui.Section(form, "Curva de referência vigente");
        form.Children.Add(showCurrentBatch);
        Ui.Field(form, "Catálogo", currentSourceBatch);
        Ui.AddHelp(form, "O nome de cada gráfico em Conteúdos deve corresponder ao ID do modelo. Em Regressão salva, usa-se a versão salva mais recente com ID ou nome correspondente.");
        Ui.Section(form, "Salvar resultados");
        form.Children.Add(saveBatchRegressions);
        Ui.AddHelp(form, "Quando habilitado, cada ajuste convergido é salvo automaticamente em Regressões salvas para uso posterior em Aplicar regressões. O DENDRO gera IDs distintos usando gráfico, modelo, grupo e função objetivo.");

        Window? dialog = null;
        var cancel = Ui.Button("Cancelar", () => dialog!.DialogResult = false);
        cancel.IsCancel = true;
        var run = Ui.Button("Ajustar gráficos selecionados", () =>
        {
            int selectedGraphs = targetChecks.Count(item => item.Check.IsChecked == true);
            int selectedModels = modelChecks.Count(item => item.Check.IsChecked == true);
            if (selectedGraphs == 0)
                message.Text = "Selecione ao menos um gráfico.";
            else if (selectedModels == 0)
                message.Text = "Selecione ao menos um modelo.";
            else if (modelChecks.Any(item => item.Check.IsChecked == true && item.Model.N("predictors", 1) >= 2)
                && x2Batch.SelectedItem is not string)
                message.Text = "Selecione a variável X2.";
            else if (modelChecks.Any(item => item.Check.IsChecked == true && item.Model.N("predictors", 1) >= 3)
                && x3Batch.SelectedItem is not string)
                message.Text = "Selecione a variável X3.";
            else dialog!.DialogResult = true;
        });
        run.IsDefault = true;
        dialog = Ui.Dialog("Ajuste de regressão em lote", BatchDialogBody(form, count, message, cancel, run), 820, 780);
        UpdateBatchSelection();
        if (dialog.ShowDialog() != true)
            return;

        var selectedTargets = targetChecks.Where(item => item.Check.IsChecked == true).ToArray();
        var selected = modelChecks.Where(item => item.Check.IsChecked == true)
            .Select(item => item.Model).ToArray();
        int predictorCount = selected.Max(item => (int)item.N("predictors", 1));
        int[] predictorCounts = selected.Select(item => (int)item.N("predictors", 1)).Distinct().Order().ToArray();
        string[] modelIds = selected.Select(item => item.S("id")).ToArray();
        var cancellation = owner.OperationCancellation;
        owner.StartTableOperation("Preparando ajuste de regressão em lote…");
        var completed = new List<JsonObject>();
        int failures = 0;

        for (int i = 0; i < selectedTargets.Length; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var target = selectedTargets[i].Chart;
            owner.StatusText.Text = $"Ajustando gráfico {i + 1}/{selectedTargets.Length}: {GraphLabel(target)}";
            try
            {
                var chart = target.DeepClone().AsObject();
                var xVariables = new JsonArray(chart.S("x"));
                if (predictorCount >= 2)
                    xVariables.Add(x2Batch.SelectedItem?.ToString());
                if (predictorCount >= 3)
                    xVariables.Add(x3Batch.SelectedItem?.ToString());
                if (xVariables.Select(item => item?.GetValue<string>() ?? "")
                    .Distinct(StringComparer.Ordinal).Count() != predictorCount)
                    throw new InvalidOperationException("X1, X2 e X3 devem ser colunas diferentes.");
                chart["x_variables"] = xVariables;
                chart["predictor_count"] = predictorCount;
                chart["fit_predictors"] = new JsonArray(predictorCounts.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());
                chart["fit_model_ids"] = new JsonArray(modelIds.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());
                foreach (string key in new[] { "fit_objectives", "weight_exponent", "projection_i2", "projection_y1", "projection_y2" })
                    if (objectiveSettings[key] is JsonNode setting) chart[key] = setting.DeepClone();
                    else chart.Remove(key);
                chart["fitting"] = true;
                chart["show_current_curve"] = showCurrentBatch.IsChecked == true;
                chart["current_curve_source"] = Math.Max(0, currentSourceBatch.SelectedIndex);
                chart["frontier"] = 0;
                chart["selected_fit"] = -1;
                chart["selected_fits"] = new JsonArray();
                chart.Remove("fits");
                chart.Remove("fit_signature");
                var request = chart.DeepClone().AsObject();
                request["path"] = session.Resolve(chart.S("path"));
                var result = await WorkspaceOperations.Run(new()
                {
                    ["op"] = "fit",
                    ["project"] = session.Data!.DeepClone(),
                    ["chart"] = request,
                    ["model"] = -2,
                }, cancellation: cancellation);
                cancellation.ThrowIfCancellationRequested();
                var fitted = result["result"]!["chart"]!.DeepClone().AsObject();
                fitted["path"] = target.S("path");
                fitted["fitting"] = true;
                fitted["x_variables"] = xVariables.DeepClone();
                fitted["predictor_count"] = predictorCount;
                fitted["fit_mode"] = "batch";
                fitted["show_current_curve"] = showCurrentBatch.IsChecked == true;
                fitted["current_curve_source"] = Math.Max(0, currentSourceBatch.SelectedIndex);
                var displayModel = (metadata["models"] as JsonArray ?? []).OfType<JsonObject>()
                    .FirstOrDefault(model => model.N("predictors", 1) == predictorCount);
                if (displayModel is not null)
                {
                    fitted["model"] = 0;
                    fitted["model_id"] = displayModel.S("id");
                    fitted["formula"] = displayModel.S("formula");
                    fitted["parameters"] = displayModel.N("parameters", 2);
                }
                if (fitted["fits"] is JsonArray fits)
                {
                    fitted["selected_fits"] = new JsonArray(Enumerable.Range(0, fits.Count)
                        .Select(index => (JsonNode?)JsonValue.Create(index)).ToArray());
                    fitted["selected_fit"] = fits.Count > 0 ? 0 : -1;
                }
                session.StoreChart(fitted);
                completed.Add(fitted);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failures++;
                owner.Log($"Falha no ajuste de {GraphLabel(target)}: {ex.Message}");
            }
            owner.SetProgress((i + 1) * 92.0 / selectedTargets.Length);
        }

        if (completed.Count == 0)
            throw new InvalidOperationException($"Nenhum gráfico foi ajustado. {failures} falha(s); consulte o Histórico.");
        int savedRegressions = saveBatchRegressions.IsChecked == true
            ? SaveBatchRegressions(completed)
            : 0;
        for (int i = 0; i < completed.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            await owner.OpenChart(completed[i].S("path"), true, completed[i], false);
            owner.SetProgress(92 + (i + 1) * 8.0 / completed.Count);
        }
        owner.StatusText.Text = $"Ajuste em lote concluído: {completed.Count} gráfico(s) aberto(s), {failures} falha(s)."
            + (saveBatchRegressions.IsChecked == true ? $" {savedRegressions} regressão(ões) salva(s)." : "");
        owner.Log(owner.StatusText.Text);
    }

    private int SaveBatchRegressions(IEnumerable<JsonObject> charts)
    {
        var catalog = session.Meta.Arr(RegressionApplication.StorageKey);
        RegressionApplication.ValidateCatalog(catalog);
        var usedIds = catalog.OfType<JsonObject>().Select(model => model.S("id"))
            .ToHashSet(StringComparer.Ordinal);
        var additions = new List<JsonObject>();
        foreach (var chart in charts)
        {
            if (chart["fits"] is not JsonArray fits) continue;
            foreach (var fit in fits.OfType<JsonObject>().Where(RegressionApplication.CanSave))
            {
                string modelId = FitIdToken(fit.S("model_id", fit.S("model")), 16);
                string group = FitIdToken(fit.S("group", "Global"), 10);
                string objective = FitIdToken(fit.S("objective_id", "ols"), 8);
                string baseId = $"{DefaultEquationId(chart, 24)}_{modelId}_{group}_{objective}";
                string id = UniqueFitId(baseId, usedIds);
                string groupName = fit.S("group") is "" or "Global" ? "" : $" · {fit.S("group")}";
                string objectiveName = fit.S("objective_name") is { Length: > 0 } name ? $" · {name}" : "";
                string savedName = $"{fit.S("model", "Modelo")}{groupName} · {chart.S("title", "Gráfico")}{objectiveName}";
                if (savedName.Length > 120) savedName = savedName[..120].Trim();
                var model = RegressionApplication.FromFit(chart, fit, savedName, id);
                additions.Add(RegressionApplication.Write(model));
            }
        }
        if (catalog.Count + additions.Count > 1000)
            throw new InvalidOperationException($"O catálogo aceita até 1.000 regressões salvas; há {catalog.Count} e o lote geraria mais {additions.Count}.");
        foreach (var model in additions) catalog.Add(model);
        if (additions.Count > 0) session.Touch();
        RegressionApplication.ValidateCatalog(catalog);
        if (additions.Count == 0)
            owner.Log("O ajuste em lote não produziu regressões convergidas para salvar.");
        else
            owner.Log($"{additions.Count:N0} regressão(ões) convergida(s) salva(s) automaticamente em Regressões salvas.");
        return additions.Count;
    }

    private static string FitIdToken(string value, int maxLength)
    {
        var token = new System.Text.StringBuilder(maxLength);
        bool separator = false;
        foreach (char character in value)
        {
            if (char.IsAsciiLetterOrDigit(character))
            {
                if (separator && token.Length > 0 && token.Length < maxLength) token.Append('_');
                separator = false;
                if (token.Length < maxLength) token.Append(character);
            }
            else separator = true;
        }
        return token.Length == 0 ? "fit" : token.ToString().Trim('_');
    }

    private static string UniqueFitId(string baseId, HashSet<string> usedIds)
    {
        string candidate = baseId.Length <= 64 ? baseId : baseId[..64];
        int suffix = 2;
        while (!usedIds.Add(candidate))
        {
            string ending = "_" + suffix++;
            candidate = baseId[..Math.Min(baseId.Length, 64 - ending.Length)] + ending;
        }
        return candidate;
    }
}

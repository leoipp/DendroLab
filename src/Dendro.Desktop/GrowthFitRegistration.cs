using System.IO;
using System.Text.RegularExpressions;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Dendro.Core.Regression;
using Dendro.Core.Tabular;

namespace Dendro.Desktop;

internal static class GrowthFitRegistration
{
    public static bool CanRegister(JsonObject fit) =>
        fit.B("converged") && fit.N("predictor_count", 1) is >= 1 and <= 3
        && fit.N("parameters") is >= 1 and <= RegressionEngine.MaximumParameters;

    public static Task Open(MainWindow owner, ProjectSession session, JsonObject chart, JsonObject fit)
    {
        if (!CanRegister(fit))
            throw new InvalidOperationException($"Cadastre ajustes convergidos 1P, 2P ou 3P com até {RegressionEngine.MaximumParameters} coeficientes.");

        string guessedUnit = chart.S("x").Contains("mes", StringComparison.OrdinalIgnoreCase) ? "meses" : "anos";
        var id = Ui.Input(ChartView.DefaultEquationId(chart));
        string defaultName = fit.S("model", "Modelo")
            + (fit.S("group") is "" or "Global" ? "" : " · " + fit.S("group"));
        var name = Ui.Input(defaultName);
        var year = Ui.Input(DateTime.Now.Year.ToString());
        var ageUnit = Ui.Combo(["anos", "meses"], guessedUnit);
        int predictorCount = (int)fit.N("predictor_count", 1);
        var additionalInputs = new JsonArray();
        var xVariables = chart["x_variables"] as JsonArray ?? new JsonArray(chart.S("x"));
        for (int index = 1; index < predictorCount; index++)
        {
            string symbol = "x" + (index + 1);
            string column = xVariables.ElementAtOrDefault(index)?.GetValue<string>() ?? "";
            additionalInputs.Add(new JsonObject
            {
                ["simbolo"] = symbol,
                ["origem"] = "entrada",
                ["coluna"] = column,
                ["unidade"] = InferUnit(column),
                ["fator"] = 1,
                ["agregacao"] = "media",
            });
        }
        var inputEditor = predictorCount > 1
            ? new StructuredEditor(additionalInputs, "entradas", growthInputs: true, iconArrayActions: true)
            : null;
        string x2Column = xVariables.ElementAtOrDefault(1)?.GetValue<string>() ?? "";
        bool isSiteIndex = predictorCount > 1 && x2Column.Equals("IS", StringComparison.OrdinalIgnoreCase);
        var referenceMode = Ui.Combo(["Média geral do ajuste", "Média de IS no intervalo de idade", "Valor informado"]);
        referenceMode.SelectedIndex = 0;
        var generalPanel = new StackPanel();
        var intervalPanel = new StackPanel { Visibility = Visibility.Collapsed };
        var customPanel = new StackPanel { Visibility = Visibility.Collapsed };
        string x1Column = xVariables.ElementAtOrDefault(0)?.GetValue<string>() ?? chart.S("x");
        string x1Unit = InferUnit(x1Column);
        var intervalMinimum = Ui.Input("");
        var intervalMaximum = Ui.Input("");
        var customReference = Ui.Input(fit.N("x2_mean").ToString("G12", System.Globalization.CultureInfo.CurrentCulture));
        var intervalResult = Ui.Text("Informe o intervalo e calcule a média das observações do gráfico.", 12);
        double? calculatedIntervalMean = null;
        (double Minimum, double Maximum)? calculatedIntervalBounds = null;
        int intervalCount = 0;
        void UpdateReferenceMode()
        {
            generalPanel.Visibility = referenceMode.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
            intervalPanel.Visibility = referenceMode.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            customPanel.Visibility = referenceMode.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
        }
        referenceMode.SelectionChanged += (_, _) => UpdateReferenceMode();
        intervalMinimum.TextChanged += (_, _) => { calculatedIntervalMean = null; calculatedIntervalBounds = null; intervalCount = 0; intervalResult.Text = "O intervalo mudou; recalcule a média."; };
        intervalMaximum.TextChanged += (_, _) => { calculatedIntervalMean = null; calculatedIntervalBounds = null; intervalCount = 0; intervalResult.Text = "O intervalo mudou; recalcule a média."; };
        var form = Ui.Form();
        Ui.Section(form, "Identificação da curva");
        Ui.Field(form, "ID da equação", id);
        Ui.Field(form, "Nome do modelo", name);
        Ui.Field(form, "Ano da versão", year);
        Ui.Field(form, "Unidade de X", ageUnit);
        Ui.AddHelp(form, "O ajuste será salvo como um modelo personalizado em Crescimento e produção. t será ligada à idade calculada. Para 2P/3P, revise o mapeamento de X2/X3: ele precisa apontar para os mesmos dados e unidades usados no ajuste. A curva de comparação usará as entradas fixas salvas; para IS, escolha a referência abaixo.");
        if (inputEditor != null)
        {
            Ui.Section(form, "Entradas adicionais do modelo");
            form.Children.Add(inputEditor);
        }
        if (isSiteIndex)
        {
            Ui.Section(form, "Referência do IS usada pela curva");
            Ui.Field(form, "Valor de referência para X2 (IS)", referenceMode);
            Ui.AddHelp(form, $"A média geral reproduz a média X2 do ajuste. O intervalo calcula a média de IS nas observações mantidas do gráfico com {x1Column} entre os limites informados. Esse valor ficará fixo na curva para todas as unidades com este ID.");
            generalPanel.Children.Add(Ui.Text($"Média X2 do ajuste: {fit.N("x2_mean").ToString("G12", System.Globalization.CultureInfo.CurrentCulture)} · {fit.N("n"):N0} observações", 12));
            form.Children.Add(generalPanel);
            Ui.Field(intervalPanel, "Intervalo de " + x1Column + " (" + x1Unit + ") · mínimo", intervalMinimum);
            Ui.Field(intervalPanel, "Intervalo de " + x1Column + " (" + x1Unit + ") · máximo", intervalMaximum);
            var calculateMean = Ui.AsyncButton("Calcular média no intervalo", async () =>
            {
                if (!double.TryParse(intervalMinimum.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out double minimum)
                    || !double.TryParse(intervalMaximum.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out double maximum)
                    || !double.IsFinite(minimum) || !double.IsFinite(maximum) || minimum > maximum)
                    throw new InvalidOperationException("Informe limites numéricos válidos, com mínimo menor ou igual ao máximo.");
                var calculated = await Task.Run(() => CalculateIntervalMean(session, chart, fit, x1Column, x2Column, minimum, maximum));
                calculatedIntervalMean = calculated.Mean;
                calculatedIntervalBounds = (minimum, maximum);
                intervalCount = calculated.Count;
                intervalResult.Text = $"Média de IS: {calculated.Mean.ToString("G12", System.Globalization.CultureInfo.CurrentCulture)} · {calculated.Count:N0} observações";
            });
            Ui.Field(intervalPanel, "", calculateMean);
            intervalPanel.Children.Add(intervalResult);
            form.Children.Add(intervalPanel);
            Ui.Field(customPanel, "Valor personalizado de IS", customReference);
            form.Children.Add(customPanel);
            UpdateReferenceMode();
        }
        var save = Ui.Button("Cadastrar em Crescimento e produção", () => { }, Ui.ActionEmphasis.Primary);
        var cancel = Ui.Button("Cancelar", () => { });
        Ui.StyleAction(cancel, Ui.ActionEmphasis.Tertiary, size: Ui.ActionSize.Medium);
        var window = Ui.Dialog("Cadastrar regressão como modelo de crescimento", Ui.WithFooter(Ui.Scroll(form), cancel, save), 760, predictorCount > 1 ? 820 : 620);
        cancel.Click += (_, _) => window.Close();
        save.Click += async (_, _) =>
        {
            save.IsEnabled = false;
            try
            {
                string code = id.Text.Trim(), modelName = name.Text.Trim(), unit = ageUnit.SelectedItem?.ToString() ?? "";
                if (code.Length is < 1 or > 31 || Regex.IsMatch(code, "[^A-Za-z0-9_-]"))
                    throw new InvalidOperationException("Use um ID de 1 a 31 caracteres: letras, números, hífen ou sublinhado.");
                if (string.IsNullOrWhiteSpace(modelName) || modelName.Length > 120)
                    throw new InvalidOperationException("Informe um nome de até 120 caracteres.");
                if (!int.TryParse(year.Text, out int versionYear) || versionYear is < 1800 or > 9999)
                    throw new InvalidOperationException("Informe o ano da versão entre 1800 e 9999.");
                if (unit is not ("anos" or "meses"))
                    throw new InvalidOperationException("Selecione anos ou meses para X.");

                string formula = Regex.Replace(fit.S("formula"), @"\b(?:x1|x|t)\b", "t");
                string familyId = "reg_" + Guid.NewGuid().ToString("N")[..12];
                string ageColumn = unit == "meses" ? "idade_meses" : "idade_anos";
                var inputs = new JsonArray(new JsonObject
                {
                    ["simbolo"] = "t",
                    ["origem"] = "calculado",
                    ["coluna"] = ageColumn,
                    ["unidade"] = unit,
                    ["fator"] = 1,
                    ["agregacao"] = "media",
                });
                var fixedInputs = new JsonObject();
                for (int index = 1; index < predictorCount; index++)
                {
                    string symbol = "x" + (index + 1);
                    string meanKey = symbol + "_mean";
                    if (fit[meanKey] == null || !double.IsFinite(fit.N(meanKey)))
                        throw new InvalidOperationException($"O ajuste não contém a média necessária de {symbol}.");
                    fixedInputs[symbol] = fit.N(meanKey);
                }
                if (inputEditor != null)
                {
                    var extras = inputEditor.Read().AsArray();
                    if (extras.Count != predictorCount - 1)
                        throw new InvalidOperationException("Mantenha uma entrada para cada variável adicional do ajuste.");
                    var requiredSymbols = Enumerable.Range(2, predictorCount - 1).Select(i => "x" + i).ToHashSet(StringComparer.Ordinal);
                    if (extras.OfType<JsonObject>().Select(input => input.S("simbolo")).ToHashSet(StringComparer.Ordinal).SetEquals(requiredSymbols) == false)
                        throw new InvalidOperationException("Os símbolos das entradas adicionais devem corresponder a X2 e X3 do ajuste.");
                    foreach (var input in extras) inputs.Add(input?.DeepClone());
                }
                var fixedInputReferences = new JsonObject();
                if (isSiteIndex)
                {
                    var registeredX2 = inputs.OfType<JsonObject>().FirstOrDefault(input => input.S("simbolo") == "x2");
                    if (!string.Equals(registeredX2?.S("coluna"), x2Column, StringComparison.Ordinal))
                        throw new InvalidOperationException("Mantenha X2 associado à mesma coluna IS usada no ajuste para salvar esta referência.");
                    double referenceValue;
                    string method;
                    int referenceCount;
                    var reference = new JsonObject
                    {
                        ["metadata_version"] = 1,
                        ["column"] = x2Column,
                        ["x1_column"] = x1Column,
                        ["objective"] = fit.S("objective_id", "ols"),
                        ["group"] = fit.S("group", "Global"),
                        ["source_table"] = new JsonObject
                        {
                            ["path"] = chart.S("path"),
                            ["sheet"] = chart.S("sheet"),
                            ["header_row"] = (int)chart.N("header_row", 1),
                        },
                        ["source_columns"] = new JsonObject
                        {
                            ["x1"] = x1Column,
                            ["x2"] = x2Column,
                            ["y"] = chart.S("y"),
                        },
                        ["fit_signature"] = chart.S("fit_signature"),
                        ["selection"] = new JsonObject
                        {
                            ["stratum_column"] = chart.S("stratum"),
                            ["group_selected"] = chart.B("group_selected"),
                            ["excluded_row_count"] = chart.Arr("excluded").Count,
                            ["weight_exponent"] = fit.S("objective_id") == "wls" ? chart.N("weight_exponent", 1) : null,
                            ["projection_i2"] = fit.S("objective_id") == "projection" ? chart.S("projection_i2") : "",
                            ["projection_y1"] = fit.S("objective_id") == "projection" ? chart.S("projection_y1") : "",
                            ["projection_y2"] = fit.S("objective_id") == "projection" ? chart.S("projection_y2") : "",
                        },
                    };
                    switch (referenceMode.SelectedIndex)
                    {
                        case 1:
                            if (!double.TryParse(intervalMinimum.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out double minimum)
                                || !double.TryParse(intervalMaximum.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out double maximum)
                                || !double.IsFinite(minimum) || !double.IsFinite(maximum) || minimum > maximum)
                                throw new InvalidOperationException("Informe limites numéricos válidos, com mínimo menor ou igual ao máximo.");
                            if (calculatedIntervalMean is not double intervalMean || calculatedIntervalBounds is not { } bounds
                                || bounds.Minimum != minimum || bounds.Maximum != maximum)
                                throw new InvalidOperationException("Calcule a média depois de definir o intervalo de idade.");
                            referenceValue = intervalMean;
                            referenceCount = intervalCount;
                            method = "interval_mean";
                            reference["x1_min"] = minimum;
                            reference["x1_max"] = maximum;
                            reference["x1_unit"] = x1Unit;
                            break;
                        case 2:
                            if (!double.TryParse(customReference.Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out referenceValue)
                                || !double.IsFinite(referenceValue))
                                throw new InvalidOperationException("Informe um valor de IS numérico e finito.");
                            referenceCount = 0;
                            method = "custom";
                            break;
                        default:
                            referenceValue = fit.N("x2_mean");
                            referenceCount = (int)fit.N("n");
                            method = "fit_mean";
                            break;
                    }
                    fixedInputs["x2"] = referenceValue;
                    reference["method"] = method;
                    reference["value"] = referenceValue;
                    reference["count"] = referenceCount;
                    fixedInputReferences["x2"] = reference;
                }
                var request = new JsonObject
                {
                    ["op"] = "curve_set",
                    ["index"] = -1,
                    ["id"] = code,
                    ["name"] = modelName,
                    ["b0"] = fit.N("b0"),
                    ["b1"] = fit.N("b1"),
                    ["b2"] = fit.N("b2"),
                    ["formula"] = formula,
                    ["inputs"] = inputs.DeepClone(),
                    ["fixed_inputs"] = fixedInputs,
                    ["fixed_input_references"] = fixedInputReferences,
                    ["model"] = familyId,
                    ["year"] = versionYear,
                    ["current"] = true,
                    ["definition"] = new JsonObject
                    {
                        ["id"] = familyId,
                        ["name"] = modelName,
                        ["formula"] = formula,
                        ["unit"] = unit,
                        ["inputs"] = inputs.DeepClone(),
                    },
                };
                var fittedCoefficients = new JsonObject();
                for (int coefficient = 3; coefficient < (int)fit.N("parameters"); coefficient++)
                    fittedCoefficients["b" + coefficient] = fit.N("b" + coefficient);
                request["coefficients"] = fittedCoefficients;
                await session.Mutate(request);
                owner.Log($"Regressão {modelName} cadastrada em Crescimento e produção como {code} · {versionYear}.");
                window.Close();
            }
            catch (Exception ex)
            {
                Ui.Error(ex);
            }
            finally
            {
                save.IsEnabled = true;
            }
        };
        window.ShowDialog();
        return Task.CompletedTask;
    }

    private static (double Mean, int Count) CalculateIntervalMean(ProjectSession session, JsonObject chart,
        JsonObject fit, string x1Column, string x2Column, double minimum, double maximum)
    {
        string path = session.Resolve(chart.S("path"));
        var source = new TableSource(path, chart.S("sheet"), (int)chart.N("header_row", 1));
        var selectedColumns = new List<string> { x1Column, x2Column, chart.S("y") };
        if (chart.S("stratum").Length > 0) selectedColumns.Add(chart.S("stratum"));
        if (fit.S("objective_id") == "projection")
            selectedColumns.AddRange([chart.S("projection_i2"), chart.S("projection_y1"), chart.S("projection_y2")]);
        using var cursor = TableCursor.Projected(source, selectedColumns);
        int x1Index = Array.IndexOf(cursor.Columns, x1Column);
        int x2Index = Array.IndexOf(cursor.Columns, x2Column);
        int yIndex = Array.IndexOf(cursor.Columns, chart.S("y"));
        int groupIndex = chart.S("stratum").Length > 0 ? Array.IndexOf(cursor.Columns, chart.S("stratum")) : -1;
        if (x1Index < 0 || x2Index < 0 || yIndex < 0 || chart.S("stratum").Length > 0 && groupIndex < 0)
            throw new InvalidDataException("Não foi possível reler X1, IS, Y e o estrato da tabela do ajuste.");
        int i2Index = -1, y1Index = -1, y2Index = -1;
        if (fit.S("objective_id") == "projection")
        {
            i2Index = Array.IndexOf(cursor.Columns, chart.S("projection_i2"));
            y1Index = Array.IndexOf(cursor.Columns, chart.S("projection_y1"));
            y2Index = Array.IndexOf(cursor.Columns, chart.S("projection_y2"));
            if (i2Index < 0 || y1Index < 0 || y2Index < 0)
                throw new InvalidDataException("A tabela não contém as colunas necessárias ao objetivo de projeção.");
        }
        static double Number(object? value)
        {
            if (value is double number) return number;
            if (value is int integer) return integer;
            if (value is long longValue) return longValue;
            return double.TryParse(TableCursor.Text(value).Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double parsed) ? parsed : double.NaN;
        }
        var excluded = chart.Arr("excluded").Select(node => (int)Dendro.Core.JsonExtensions.Number(node)).ToHashSet();
        bool filterGroup = groupIndex >= 0 && (chart.B("group_selected") || chart.S("group").Length > 0);
        string fitGroup = fit.S("group", "Global");
        string objective = fit.S("objective_id", "ols");
        double exponent = chart.N("weight_exponent", 1);
        var candidates = new List<(double X1, double X2, double Y, double I2, double Y1, double Y2)>();
        int rowNumber = 1;
        foreach (var row in cursor.Rows())
        {
            if (excluded.Contains(rowNumber++)) continue;
            if (filterGroup && TableCursor.Text(row[groupIndex]) != fitGroup) continue;
            double x1 = Number(row[x1Index]), x2 = Number(row[x2Index]), y = Number(row[yIndex]);
            if (!double.IsFinite(x1) || !double.IsFinite(x2) || !double.IsFinite(y)
                || chart.B("log_x") && x1 <= 0 || chart.B("log_y") && y <= 0) continue;
            double i2 = i2Index >= 0 ? Number(row[i2Index]) : double.NaN;
            double y1 = y1Index >= 0 ? Number(row[y1Index]) : double.NaN;
            double y2 = y2Index >= 0 ? Number(row[y2Index]) : double.NaN;
            if (objective == "projection" && (!double.IsFinite(i2) || !double.IsFinite(y1) || !double.IsFinite(y2))) continue;
            candidates.Add((x1, x2, y, i2, y1, y2));
        }
        double scale = objective == "projection"
            ? candidates.SelectMany(point => new[] { Math.Abs(point.Y1), Math.Abs(point.Y2) }).Where(double.IsFinite).DefaultIfEmpty(1).Max()
            : candidates.Select(point => Math.Abs(point.Y)).Where(double.IsFinite).DefaultIfEmpty(1).Max();
        double tolerance = Math.Max(1, scale) * 1e-12;
        var selected = candidates.Where(point => point.X1 >= minimum && point.X1 <= maximum).Where(point => objective switch
        {
            "wls" => exponent == 0 || point.Y > tolerance,
            "relative" => Math.Abs(point.Y) > tolerance,
            "log" => point.Y > tolerance,
            "projection" => point.X1 > tolerance && point.I2 > tolerance && point.Y1 > tolerance && point.Y2 > tolerance,
            _ => true,
        }).ToArray();
        if (selected.Length == 0)
            throw new InvalidOperationException("Não há observações válidas de IS nesse intervalo de idade e grupo.");
        return (selected.Average(point => point.X2), selected.Length);
    }

    private static string InferUnit(string column)
    {
        string value = Regex.Replace(column, "[^A-Za-z]", "").ToLowerInvariant();
        if (value.Contains("dap") || value.Contains("diam")) return "cm";
        if (value.Contains("alt") || value == "h") return "m";
        if (value.Contains("mes")) return "meses";
        if (value.Contains("ano")) return "anos";
        return "unidade da coluna";
    }
}

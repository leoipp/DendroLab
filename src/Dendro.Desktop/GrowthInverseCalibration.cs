using System.Data;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Dendro.Core.Configuration;
using Dendro.Core.Mathematics;

namespace Dendro.Desktop;

internal static class GrowthInverseCalibration
{
    private sealed record Root(double Value, double Prediction, double Residual);

    internal static Task Open(ProjectSession session, JsonObject model)
    {
        var inputs = ModelDefinition.Inputs(model, true).OfType<JsonObject>().ToArray();
        var formula = new Formula(ModelDefinition.FormulaText(model, true),
            inputs.Select(input => input.S("simbolo")).Concat(ModelDefinition.Coefficients));
        string[] variables = formula.Dependencies
            .Where(symbol => inputs.Any(input => input.S("simbolo") == symbol))
            .ToArray();
        if (variables.Length == 0)
            throw new InvalidOperationException("A fórmula não contém variáveis independentes cadastradas.");

        var fixedInputs = model["fixed_inputs"] as JsonObject;
        var guides = SiteIndexGuideCatalog.Load(session);
        var values = new Dictionary<string, TextBox>(StringComparer.Ordinal);
        var form = Ui.Form();
        form.Children.Add(Ui.Text($"{model.S("codigo")} · {ModelDefinition.Name(model, true)}", 15));
        Ui.AddHelp(form, "Informe Y na unidade usada no ajuste original; o catálogo não armazena necessariamente a unidade da resposta. Preencha as demais entradas na unidade da equação e defina limites dentro do domínio que considerar válido. Esta análise matemática não valida extrapolação nem altera ou ativa modelos.");
        var variable = Ui.Combo(variables, variables.FirstOrDefault(symbol => symbol != "t") ?? variables[0]);
        Ui.Field(form, "Variável independente a resolver", variable);

        var guidePanel = new StackPanel { Visibility = Visibility.Collapsed };
        var noGuideNotice = Ui.Text("Para comparar com as nove curvas, aplique-as e salve o gráfico com a curva-guia vigente. Gráficos antigos precisam ser atualizados uma vez para registrar a equação exata usada.", 12);
        noGuideNotice.Visibility = Visibility.Collapsed;
        form.Children.Add(noGuideNotice);
        var guidePicker = Ui.Combo(guides.Select(guide => guide.Label).ToArray());
        var compareGuide = new CheckBox
        {
            Content = "Confirmo que esta entrada IS usa a mesma variável, idade-base e unidade da curva-guia",
            Margin = new Thickness(2, 4, 2, 6),
        };
        var guideTable = new DataGrid { IsReadOnly = true, CanUserAddRows = false, AutoGenerateColumns = true, Height = 150 };
        if (guides.Length > 0)
        {
            Ui.Section(guidePanel, "Valores de IS das nove curvas do gráfico");
            Ui.Field(guidePanel, "Curva-guia salva", guidePicker);
            guidePanel.Children.Add(compareGuide);
            guidePanel.Children.Add(guideTable);
            form.Children.Add(guidePanel);
        }

        Ui.Section(form, "Valores das demais entradas");
        foreach (var input in inputs.Where(input => variables.Contains(input.S("simbolo"), StringComparer.Ordinal)))
        {
            string symbol = input.S("simbolo");
            string unit = input.S("unidade");
            string column = input.S("coluna");
            var box = Ui.Input(fixedInputs?[symbol] is not null
                ? fixedInputs.N(symbol).ToString("G12", CultureInfo.CurrentCulture)
                : "");
            values[symbol] = box;
            Ui.Field(form, $"{symbol} · {column} ({unit})", box);
        }
        var target = Ui.Input("");
        var minimum = Ui.Input("");
        var maximum = Ui.Input("");
        Ui.Field(form, "Resposta desejada (Y; unidade do ajuste original)", target);
        Ui.Field(form, "Limite inferior da variável", minimum);
        Ui.Field(form, "Limite superior da variável", maximum);

        var summary = Ui.Text("Preencha os valores e calcule para procurar soluções no intervalo.", 12);
        var table = new DataGrid
        {
            IsReadOnly = true,
            AutoGenerateColumns = true,
            CanUserAddRows = false,
            Height = 130,
            Visibility = Visibility.Collapsed,
        };
        Ui.Section(form, "Soluções encontradas");
        form.Children.Add(summary);
        form.Children.Add(table);

        void UpdateInputs()
        {
            string selected = variable.SelectedItem?.ToString() ?? "";
            foreach (var pair in values)
                pair.Value.IsEnabled = pair.Key != selected;
            string selectedColumn = inputs.FirstOrDefault(input => input.S("simbolo") == selected)?.S("coluna") ?? "";
            bool isSiteIndex = selectedColumn.Equals("IS", StringComparison.OrdinalIgnoreCase);
            guidePanel.Visibility = isSiteIndex && guides.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            noGuideNotice.Visibility = isSiteIndex && guides.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            compareGuide.IsEnabled = isSiteIndex && guides.Length > 0;
        }
        variable.SelectionChanged += (_, _) => UpdateInputs();
        guidePicker.SelectionChanged += (_, _) => UpdateGuideTable();
        void UpdateGuideTable()
        {
            int selected = guidePicker.SelectedIndex;
            if (selected < 0 || selected >= guides.Length) return;
            guideTable.ItemsSource = SiteIndexGuideCatalog.ToTable(guides[selected]).DefaultView;
        }
        if (guides.Length > 0)
        {
            guidePicker.SelectedIndex = 0;
            UpdateGuideTable();
        }
        UpdateInputs();

        var calculate = Ui.AsyncButton("Calcular soluções", () =>
        {
            if (!TryNumber(target.Text, out double desired)
                || !TryNumber(minimum.Text, out double lower)
                || !TryNumber(maximum.Text, out double upper)
                || lower >= upper)
                throw new InvalidOperationException("Informe Y e limites finitos, com o limite inferior menor que o superior.");
            string selected = variable.SelectedItem?.ToString() ?? "";
            var known = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var pair in values)
            {
                if (pair.Key == selected) continue;
                if (!TryNumber(pair.Value.Text, out double value))
                    throw new InvalidOperationException($"Informe um valor numérico finito para {pair.Key}.");
                known[pair.Key] = value;
            }

            var result = Solve(model, formula, selected, known, desired, lower, upper);
            var rows = new DataTable();
            rows.Columns.Add("Solução", typeof(int));
            rows.Columns.Add(selected, typeof(double));
            rows.Columns.Add("Y calculado", typeof(double));
            rows.Columns.Add("Resíduo (Y − alvo)", typeof(double));
            bool compare = compareGuide.IsChecked == true && guidePanel.Visibility == Visibility.Visible
                && guidePicker.SelectedIndex >= 0 && guidePicker.SelectedIndex < guides.Length;
            if (compare)
            {
                rows.Columns.Add("Curva IS mais próxima", typeof(string));
                rows.Columns.Add("Diferença de IS", typeof(double));
            }
            for (int index = 0; index < result.Roots.Count; index++)
            {
                var root = result.Roots[index];
                if (compare)
                {
                    var guide = guides[guidePicker.SelectedIndex];
                    int nearest = Enumerable.Range(0, guide.IndexValues.Length)
                        .MinBy(i => Math.Abs(guide.IndexValues[i] - root.Value));
                    rows.Rows.Add(index + 1, root.Value, root.Prediction, root.Residual,
                        $"{guide.ClassNames[nearest]} · curva {guide.CurveNumbers[nearest]}",
                        root.Value - guide.IndexValues[nearest]);
                }
                else rows.Rows.Add(index + 1, root.Value, root.Prediction, root.Residual);
            }
            table.ItemsSource = rows.DefaultView;
            table.Visibility = result.Roots.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            string monotonicity = result.Monotonic switch
            {
                1 => "crescente na faixa amostrada",
                -1 => "decrescente na faixa amostrada",
                _ => "não monotônica ou com domínio inválido na faixa amostrada",
            };
            string sensitivity = result.ResponseRange <= 1e-10 * Math.Max(1, Math.Abs(desired))
                ? "A resposta quase não varia com essa variável no intervalo."
                : $"Amplitude da resposta amostrada: {result.ResponseRange:G8}.";
            string solutions = result.Roots.Count switch
            {
                0 => "Nenhuma solução foi encontrada dentro do intervalo.",
                1 => "Foi encontrada uma solução no intervalo.",
                _ => $"Foram encontradas {result.Roots.Count:N0} soluções no intervalo; avalie qual ramo é apropriado.",
            };
            string comparison = compare && result.Roots.Count > 0
                ? " A tabela compara cada IS resolvido à classe/curva-guia mais próxima; a comparação é apenas indicativa."
                : "";
            summary.Text = $"{solutions} Resposta {monotonicity}. {sensitivity}{comparison} Busca por amostragem da faixa seguida de bisseção em cada intervalo que contém mudança de sinal; resultados próximos de uma tangência podem não ser detectados.";
            return Task.CompletedTask;
        });
        var close = Ui.Button("Fechar", () => { });
        var window = Ui.Dialog("Calibração inversa · crescimento e produção",
            Ui.WithToolbar(Ui.Scroll(form), close, calculate), 800, 820);
        close.Click += (_, _) => window.Close();
        window.ShowDialog();
        return Task.CompletedTask;
    }

    private static (List<Root> Roots, int Monotonic, double ResponseRange) Solve(JsonObject model,
        Formula formula, string variable, IReadOnlyDictionary<string, double> fixedValues,
        double target, double lower, double upper)
    {
        const int segments = 512;
        double[] coefficients = ModelDefinition.Coefficients.Select(symbol => model.N(symbol, double.NaN)).ToArray();
        double Evaluate(double x)
        {
            return formula.Evaluate(symbol =>
            {
                if (symbol == variable) return x;
                if (fixedValues.TryGetValue(symbol, out double value)) return value;
                if (symbol.Length > 1 && symbol[0] == 'b'
                    && int.TryParse(symbol.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int index)
                    && index >= 0 && index < coefficients.Length && double.IsFinite(coefficients[index]))
                    return coefficients[index];
                throw new InvalidDataException($"A entrada ou coeficiente {symbol} não tem valor válido.");
            });
        }

        double[] xs = Enumerable.Range(0, segments + 1)
            .Select(index => lower + (upper - lower) * index / segments).ToArray();
        double[] fs = xs.Select(x =>
        {
            try { return Evaluate(x) - target; }
            catch (ArithmeticException) { return double.NaN; }
        }).ToArray();
        var finitePredictions = fs.Where(double.IsFinite).Select(value => value + target).ToArray();
        double responseRange = finitePredictions.Length > 0 ? finitePredictions.Max() - finitePredictions.Min() : double.NaN;
        int monotonic = finitePredictions.Length == fs.Length ? MonotonicDirection(finitePredictions) : 0;
        var roots = new List<Root>();
        for (int index = 0; index < segments; index++)
        {
            double leftF = fs[index], rightF = fs[index + 1];
            if (!double.IsFinite(leftF) || !double.IsFinite(rightF)) continue;
            double scale = Math.Max(1, Math.Abs(target));
            double residualTolerance = 1e-10 * scale;
            if (Math.Abs(leftF) <= residualTolerance)
                AddRoot(xs[index], leftF + target);
            if (leftF * rightF < 0)
            {
                double root = Bisect(xs[index], xs[index + 1], leftF, rightF);
                double prediction = Evaluate(root);
                AddRoot(root, prediction);
            }
            if (index == segments - 1 && Math.Abs(rightF) <= residualTolerance)
                AddRoot(xs[index + 1], rightF + target);
        }
        return (roots.OrderBy(root => root.Value).ToList(), monotonic, responseRange);

        void AddRoot(double x, double prediction)
        {
            if (!double.IsFinite(x) || !double.IsFinite(prediction)) return;
            double residual = prediction - target;
            if (Math.Abs(residual) > 1e-8 * Math.Max(1, Math.Max(Math.Abs(target), Math.Abs(prediction)))) return;
            double tolerance = 1e-8 * Math.Max(1, Math.Abs(upper - lower));
            if (roots.Any(root => Math.Abs(root.Value - x) <= tolerance)) return;
            roots.Add(new(x, prediction, residual));
        }

        double Bisect(double a, double b, double fa, double fb)
        {
            for (int iteration = 0; iteration < 120; iteration++)
            {
                double mid = a + (b - a) / 2;
                double fm = Evaluate(mid) - target;
                if (!double.IsFinite(fm)) break;
                if (Math.Abs(fm) <= 1e-11 * Math.Max(1, Math.Abs(target))
                    || Math.Abs(b - a) <= 1e-12 * Math.Max(1, Math.Abs(mid))) return mid;
                if ((fa < 0) == (fm < 0)) { a = mid; fa = fm; }
                else { b = mid; fb = fm; }
            }
            return a + (b - a) / 2;
        }
    }

    private static int MonotonicDirection(double[] values)
    {
        if (values.Length < 2) return 0;
        double range = values.Max() - values.Min();
        double tolerance = 1e-12 * Math.Max(1, range);
        bool increasing = true, decreasing = true;
        for (int index = 1; index < values.Length; index++)
        {
            if (values[index] < values[index - 1] - tolerance) increasing = false;
            if (values[index] > values[index - 1] + tolerance) decreasing = false;
        }
        return increasing && !decreasing ? 1 : decreasing && !increasing ? -1 : 0;
    }

    private static bool TryNumber(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value)
        && double.IsFinite(value);

}

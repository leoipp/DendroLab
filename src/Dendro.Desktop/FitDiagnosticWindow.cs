using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Dendro.Core.Mathematics;
using Dendro.Core.Regression;
using Dendro.Core.Tabular;

namespace Dendro.Desktop;

internal static class FitDiagnosticWindow
{
    internal static async Task Open(MainWindow owner, ProjectSession session, JsonObject chart, JsonObject fit)
    {
        (double X, double Observed, double Estimated)[] pairs = [];
        await owner.Execute(async () =>
        {
            if (!fit.B("converged")) throw new InvalidOperationException("O modelo precisa ter convergido para abrir o diagnóstico.");
            if (chart.N("frontier") != 0) throw new InvalidOperationException("Este diagnóstico está disponível para ajustes sem seleção de fronteira.");
            pairs = await Task.Run(() =>
            {
                using var cursor = new TableCursor(new(session.Resolve(chart.S("path")), chart.S("sheet"), (int)chart.N("header_row", 1)));
                var points = new RegressionEngine().Generate(cursor.Columns, cursor.Rows(), chart).Points;
                var formula = new Formula(fit.S("formula"), Enumerable.Range(0, (int)fit.N("parameters")).Select(i => "b" + i).Concat(["x", "x1", "x2", "x3", "t"]));
                string objective = fit.S("objective_id", "ols");
                double pExponent = fit.N("weight_exponent", 1);
                double scale = objective == "projection"
                    ? points.SelectMany(p => new[] { Math.Abs(p.ProjectionY1), Math.Abs(p.ProjectionY2) }).Where(double.IsFinite).DefaultIfEmpty(1).Max()
                    : points.Select(p => Math.Abs(p.Y)).Where(double.IsFinite).DefaultIfEmpty(1).Max();
                double tolerance = Math.Max(1, scale) * 1e-12;
                double Evaluate(ChartPoint point, double age) => formula.Evaluate(s => s switch
                {
                    "x" or "x1" or "t" => age, "x2" => point.Input(1), "x3" => point.Input(2), _ => fit.N(s),
                });
                return points.Where(point => !point.Excluded && point.Group == fit.S("group"))
                    .Where(point => objective switch
                    {
                        "wls" => pExponent == 0 || point.Y > tolerance,
                        "relative" => Math.Abs(point.Y) > tolerance,
                        "log" => point.Y > tolerance,
                        "projection" => point.X > tolerance && point.ProjectionI2 > tolerance
                            && point.ProjectionY1 > tolerance && point.ProjectionY2 > tolerance,
                        _ => true,
                    })
                    .Select(point =>
                    {
                        double initial = Evaluate(point, point.X);
                        double estimated = objective == "projection"
                            ? initial > tolerance ? point.ProjectionY1 * Evaluate(point, point.ProjectionI2) / initial : double.NaN
                            : initial;
                        return (X: point.X, Observed: objective == "projection" ? point.ProjectionY2 : point.Y, Estimated: estimated);
                    })
                    .Where(pair => double.IsFinite(pair.Estimated) && double.IsFinite(pair.Observed)).ToArray();
            });
            if (pairs.Length < 3) throw new InvalidOperationException("Não há observações válidas suficientes para o diagnóstico.");
            if (pairs.Length != (int)fit.N("n")) throw new InvalidOperationException("Os dados atuais diferem do ajuste salvo. Ajuste novamente antes de abrir o diagnóstico.");
        });
        if (pairs.Length < 3 || pairs.Length != (int)fit.N("n")) return;
        var residuals = pairs.Select(p => p.Estimated - p.Observed).ToArray();
        var form = Ui.Form();
        form.Children.Add(Ui.Text(fit.S("group") + " · " + fit.S("model"), 18));
        form.Children.Add(Ui.Text($"Objetivo: {fit.S("objective_name", "MQO")}    N = {pairs.Length:N0}    R² = {fit.N("r2"):0.####}    RMSE = {fit.N("rmse"):0.####}    MAE = {fit.N("mae"):0.####}    Bias = {fit.N("bias"):0.####}"));
        form.Children.Add(Ui.Text($"Diagnóstico: {fit.S("diagnostic_status", fit.S("status"))} · Algoritmo: {fit.S("algorithm", "legado")}"));
        form.Children.Add(Ui.Text($"Tentativas: {fit.N("starts_attempted"):N0} · Iterações: {fit.N("iterations"):N0} · Avaliações da fórmula: {fit.N("function_evaluations"):N0} · Tempo: {fit.N("elapsed_ms"):N0} ms"));
        form.Children.Add(Ui.Text($"Encerramento: {fit.S("termination_reason", "não registrado")}"));
        if (fit["diagnostics"] is JsonArray diagnostics)
            foreach (var diagnostic in diagnostics.Select(value => value?.GetValue<string>()).Where(value => !string.IsNullOrWhiteSpace(value)))
                form.Children.Add(Ui.Text("Alerta: " + diagnostic));
        AddParameterInference(form, fit);
        form.Children.Add(Ui.Text("Resíduo = estimado − observado. Valores positivos indicam superestimação."));
        var charts = new Grid { Height = 370 };
        for (int i = 0; i < 3; i++) charts.ColumnDefinitions.Add(new ColumnDefinition());
        void Add(string title, string x, string y, (double X, double Y)[] values, int mode, int column)
        {
            var plot = new DiagnosticPlot(title, x, y, values, mode) { Margin = new Thickness(4) };
            Grid.SetColumn(plot, column); charts.Children.Add(plot);
        }
        string xName = chart["x_variables"] is JsonArray xVariables && xVariables.Count > 0
            ? xVariables[0]?.GetValue<string>() ?? "X"
            : chart.S("x", "X");
        if (fit.S("objective_id") == "projection") xName += " (inicial)";
        Add("Resíduos × " + xName, xName, "Resíduo", pairs.Select(p => (p.X, p.Estimated - p.Observed)).ToArray(), 0, 0);
        Add("Observado × estimado", "Estimado", "Observado", pairs.Select(p => (p.Estimated, p.Observed)).ToArray(), 1, 1);
        const int bins = 20;
        const double lo = -100, width = 10;
        var counts = new int[bins];
        int omitted = 0;
        foreach (var pair in pairs)
        {
            double residualPercent = pair.Observed == 0 ? double.NaN : 100 * (pair.Estimated - pair.Observed) / pair.Observed;
            if (!double.IsFinite(residualPercent) || residualPercent < -100 || residualPercent > 100) { omitted++; continue; }
            counts[Math.Clamp((int)((residualPercent - lo) / width), 0, bins - 1)]++;
        }
        Add("Distribuição dos resíduos", "Resíduo (%)", "Frequência", counts.Select((n, i) => (lo + width * (i + .5), (double)n)).ToArray(), 2, 2);
        charts.Children[2].SetValue(FrameworkElement.ToolTipProperty,
            $"Resíduo (%) = 100 × (estimado − observado) / observado. {omitted:N0} observações fora de −100% a 100% ou com observado zero não entram no histograma.");
        form.Children.Add(charts);
        Ui.Dialog("Diagnóstico do ajuste", Ui.Scroll(form), 1120, 610).ShowDialog();
    }

    private static void AddParameterInference(StackPanel form, JsonObject fit)
    {
        int k = (int)fit.N("parameters");
        form.Children.Add(Ui.Text("Parâmetros", 15));
        if (fit["se_b0"] is null && fit.S("inference_status").Length == 0)
        {
            form.Children.Add(Ui.Text("Erro padrão e correlação não disponíveis neste ajuste salvo. Ajuste novamente para calculá-los."));
            return;
        }
        string Number(JsonNode? value, string format) =>
            value is null ? "—" : Dendro.Core.JsonExtensions.Number(value).ToString(format, CultureInfo.CurrentCulture);
        var parameterRows = new JsonArray();
        for (int j = 0; j < k; j++)
            parameterRows.Add(new JsonArray(
                "b" + j,
                Number(fit["b" + j], "G8"),
                Number(fit["se_b" + j], "G4"),
                Number(fit["cv_b" + j], "0.##"),
                Number(fit["t_b" + j], "0.##")));
        var parameters = Ui.Grid(new JsonObject
        {
            ["columns"] = new JsonArray("Parâmetro", "Estimativa", "Erro padrão", "CV (%)", "t"),
            ["rows"] = parameterRows,
        });
        parameters.IsReadOnly = true;
        parameters.CanUserAddRows = false;
        parameters.HeadersVisibility = DataGridHeadersVisibility.Column;
        parameters.HorizontalAlignment = HorizontalAlignment.Left;
        parameters.Margin = new Thickness(0, 4, 0, 6);
        form.Children.Add(parameters);
        if (fit["correlation"] is JsonArray matrix && matrix.Count == k)
        {
            form.Children.Add(Ui.Text("Correlação entre os parâmetros", 13));
            var correlationRows = new JsonArray();
            for (int j = 0; j < k; j++)
            {
                var line = new JsonArray("b" + j);
                for (int h = 0; h < k; h++)
                    line.Add(h > j ? "" : Number(matrix[j] is JsonArray values && h < values.Count ? values[h] : null, "0.000"));
                correlationRows.Add(line);
            }
            var correlation = Ui.Grid(new JsonObject
            {
                ["columns"] = new JsonArray(new JsonNode?[] { "" }.Concat(Enumerable.Range(0, k).Select(i => (JsonNode?)("b" + i))).ToArray()),
                ["rows"] = correlationRows,
            });
            correlation.IsReadOnly = true;
            correlation.CanUserAddRows = false;
            correlation.HeadersVisibility = DataGridHeadersVisibility.Column;
            correlation.HorizontalAlignment = HorizontalAlignment.Left;
            correlation.Margin = new Thickness(0, 4, 0, 6);
            form.Children.Add(correlation);
        }
        form.Children.Add(Ui.Text($"Inferência: {fit.S("inference_status", "não calculada")} · GL do resíduo: {Number(fit["inference_df"], "N0")} · CV máximo: {Number(fit["max_cv_pct"], "0.#")}% · |r| máximo: {Number(fit["max_abs_correlation"], "0.000")}"));
        if (fit["inference_warnings"] is JsonArray warnings)
            foreach (var warning in warnings.Select(value => value?.GetValue<string>()).Where(value => !string.IsNullOrWhiteSpace(value)))
                form.Children.Add(Ui.Text("Alerta: " + warning));
        form.Children.Add(Ui.Text("Erros padrão assintóticos (linearização no ponto ótimo). Remedições da mesma parcela entram como observações independentes, o que torna os erros otimistas."));
    }

    private sealed class DiagnosticPlot(string title, string xLabel, string yLabel, (double X, double Y)[] points, int mode) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 100 || h < 100) return;
            void Text(string value, double x, double y, double size = 11) => dc.DrawText(new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, Brushes.DarkSlateGray, VisualTreeHelper.GetDpi(this).PixelsPerDip), new Point(x, y));
            dc.DrawRoundedRectangle(Brushes.White, new Pen(Brushes.LightSteelBlue, 1), new Rect(0, 0, w, h), 5, 5);
            Text(title, 12, 10, 13); Text(yLabel, 12, 36); Text(xLabel, w / 2 - 20, h - 25);
            double xmin = points.Min(p => p.X), xmax = points.Max(p => p.X), ymin = Math.Min(0, points.Min(p => p.Y)), ymax = points.Max(p => p.Y);
            if (mode == 1) { xmin = ymin = Math.Min(xmin, ymin); xmax = ymax = Math.Max(xmax, ymax); }
            if (xmax <= xmin) { xmin -= .5; xmax += .5; }
            if (ymax <= ymin) { ymin -= .5; ymax += .5; }
            double xp = mode == 2 ? 0 : (xmax - xmin) * .05, yp = (ymax - ymin) * .08;
            if (mode == 2) { xmin = -100; xmax = 100; ymin = 0; }
            xmin -= xp; xmax += xp; if (mode != 2) ymin -= yp; ymax += yp;
            var area = new Rect(53, 62, w - 67, h - 112);
            Point Map(double x, double y) => new(area.Left + (x - xmin) / (xmax - xmin) * area.Width, area.Bottom - (y - ymin) / (ymax - ymin) * area.Height);
            for (int i = 0; i <= 4; i++)
            {
                double x = xmin + (xmax - xmin) * i / 4, y = ymin + (ymax - ymin) * i / 4;
                dc.DrawLine(new Pen(Brushes.WhiteSmoke, 1), Map(xmin, y), Map(xmax, y));
                Text(y.ToString("G3"), 3, Map(xmin, y).Y - 7, 10);
                Text(x.ToString("G3"), Map(x, ymin).X - 10, area.Bottom + 7, 10);
            }
            var accent = new SolidColorBrush(Color.FromArgb(145, 33, 102, 157));
            dc.PushClip(new RectangleGeometry(area));
            if (mode == 0) dc.DrawLine(new Pen(Brushes.Gray, 1), Map(xmin, 0), Map(xmax, 0));
            if (mode == 1) dc.DrawLine(new Pen(Brushes.Gray, 1), Map(xmin, xmin), Map(xmax, xmax));
            foreach (var p in points)
            {
                Point pixel = Map(p.X, p.Y);
                if (mode == 2)
                {
                    double barWidth = area.Width / (points.Length * 1.1);
                    dc.DrawRectangle(accent, null, new Rect(pixel.X - barWidth / 2, pixel.Y, barWidth, Math.Max(0, Map(p.X, 0).Y - pixel.Y)));
                }
                else dc.DrawEllipse(accent, null, pixel, 2.2, 2.2);
            }
            dc.Pop();
        }
    }
}

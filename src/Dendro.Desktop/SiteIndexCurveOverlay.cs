using System.IO;
using System.Text.Json.Nodes;
using Dendro.Core.Mathematics;
using Dendro.Core.Regression;

namespace Dendro.Desktop;

/// <summary>Builds configurable site-index curves around a registered guide equation.</summary>
internal static class SiteIndexCurveOverlay
{
    private static readonly string[] Colors = ["#277DA1", "#43AA8B", "#F9C74F"];
    private static readonly string[] Classes = ["Inferior", "Intermediária", "Superior"];
    internal const string Anamorphic = "anamorphic";
    internal const string AdaChapmanRichards = "ada_chapman_richards";
    internal const string GadaChapmanRichards = "gada_chapman_richards";
    internal const string DeviationPercent = "deviation_percent";
    internal const string CountAndSpacing = "count_spacing";
    private static readonly RegressionFamily AdaFamily = new("ADA · Chapman–Richards (Amaro)",
        "b0*(1-(1-(x3/b0)^(1/b1))^(x/x2))^b1", 2, "site-index-ada-cr", 3);
    private static readonly RegressionFamily GadaFamily = new("GADA · Chapman–Richards modificado",
        "x3*(((1-exp(-b0*x))/(1-exp(-b0*x2)))^(b1+b2/(0.5*((ln(x3)-b1*ln(1-exp(-b0*x2)))+sqrt((ln(x3)-b1*ln(1-exp(-b0*x2)))^2-4*b2*ln(1-exp(-b0*x2)))))))",
        3, "site-index-gada-cr", 3);

    internal static void Add(JsonObject chart, JsonObject data, JsonObject model, double referenceAge,
        double deviationPercent, string curveMethod = Anamorphic, string spacingMode = DeviationPercent,
        int siteCount = 9, double siteSpacing = 0, string anchor = "minimum", double anchorValue = 0)
    {
        if (!chart.S("y").Equals(model.S("source_y"), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"A equação selecionada usa Y={model.S("source_y")}, mas o gráfico usa Y={chart.S("y")}.");
        if (!double.IsFinite(referenceAge) || referenceAge <= 0)
            throw new InvalidOperationException("A idade-base deve ser positiva.");
        if (spacingMode == DeviationPercent && (!double.IsFinite(deviationPercent) || deviationPercent <= 0 || deviationPercent > 90))
            throw new InvalidOperationException("O desvio máximo deve ficar entre 0 e 90%.");
        if (spacingMode is not (DeviationPercent or CountAndSpacing))
            throw new InvalidOperationException("Selecione uma definição válida para os valores de IS.");
        if (spacingMode == CountAndSpacing)
        {
            if (siteCount is < 2 or > 50)
                throw new InvalidOperationException("A quantidade de sítios deve ficar entre 2 e 50.");
            if (!double.IsFinite(siteSpacing) || siteSpacing <= 0)
                throw new InvalidOperationException("A distância entre sítios deve ser positiva.");
            if (anchor is not ("minimum" or "maximum") || !double.IsFinite(anchorValue) || anchorValue <= 0)
                throw new InvalidOperationException("Informe um IS mínimo ou máximo positivo.");
        }

        var coefficients = (model["coefficients"] as JsonArray ?? []).Select(value => JsonExtensions.Number(value)).ToArray();
        var formula = new Formula(model.S("formula"), Enumerable.Range(0, coefficients.Length).Select(i => "b" + i).Concat(["x", "x1", "t"]));
        string unit = model.S("age_unit", "anos");
        if (unit is not ("anos" or "meses")) throw new InvalidDataException("A unidade de idade da equação deve ser anos ou meses.");
        double scale = unit == "meses" ? 12 : 1;
        double axisScale = AgeScale(chart.S("x"), unit);
        double dynamicAxisScale = AgeScale(chart.S("x"), "anos");
        double baseX = referenceAge * scale;
        double baseY = Evaluate(baseX);
        if (!double.IsFinite(baseY) || baseY <= 0) throw new InvalidOperationException("A equação não retorna um valor positivo na idade-base informada.");

        double[] siteIndices = spacingMode == DeviationPercent
            ? Enumerable.Range(0, 9).Select(index =>
            {
                double deviation = -deviationPercent + 2 * deviationPercent * index / 8;
                return baseY * (1 + deviation / 100);
            }).ToArray()
            : Enumerable.Range(0, siteCount).Select(index => anchor == "minimum"
                ? anchorValue + siteSpacing * index
                : anchorValue - siteSpacing * (siteCount - 1 - index)).ToArray();
        if (siteIndices.Any(value => !double.IsFinite(value) || value <= 0))
            throw new InvalidOperationException("O espaçamento produz um IS não positivo. Reduza a quantidade ou a distância entre sítios.");

        JsonObject? dynamicFit = null;
        RegressionFamily? dynamicFamily = null;
        int longitudinalPlotCount = 0;
        if (curveMethod != Anamorphic)
        {
            string guideFormula = model.S("formula").Replace(" ", "", StringComparison.Ordinal).Replace("x1", "x", StringComparison.Ordinal);
            bool chapmanRichards = model.S("guide_family").Contains("Chapman", StringComparison.OrdinalIgnoreCase)
                || (guideFormula.Contains("1-exp(-b1*x)", StringComparison.Ordinal)
                    && (guideFormula.Contains("^b2", StringComparison.Ordinal) || guideFormula.Contains("pow(1-exp(-b1*x)", StringComparison.Ordinal)));
            if (!chapmanRichards)
                throw new InvalidOperationException("As curvas ADA e GADA disponíveis usam equação-guia Chapman–Richards. Cadastre ou selecione uma curva Chapman–Richards.");
            if (!model.S("source_y").Equals("Hd", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("As curvas ADA e GADA Chapman–Richards implementadas para eucalipto usam altura dominante (Hd) como resposta.");
            dynamicFamily = curveMethod switch
            {
                AdaChapmanRichards => AdaFamily,
                GadaChapmanRichards => GadaFamily,
                _ => throw new InvalidOperationException("Método de curva de índice de sítio desconhecido."),
            };
            var pairs = BuildLongitudinalPairs(chart, data);
            longitudinalPlotCount = pairs.Select(pair => pair.Group).Distinct(StringComparer.Ordinal).Count();
            if (pairs.Length <= dynamicFamily.Parameters)
                throw new InvalidOperationException($"Há {pairs.Length} transição(ões) de idade válidas. O ajuste {dynamicFamily.Name} precisa de mais de {dynamicFamily.Parameters}, com medições repetidas por parcela.");
            var guideWarmStart = new double[4];
            if (curveMethod == AdaChapmanRichards)
            {
                guideWarmStart[0] = coefficients.ElementAtOrDefault(0);
                guideWarmStart[1] = coefficients.ElementAtOrDefault(2);
                if (guideWarmStart[0] > 0 && guideWarmStart[1] > 0)
                    dynamicFit = RegressionEngine.FitEquation(pairs, dynamicFamily,
                        [guideWarmStart, [guideWarmStart[0] * 1.2, guideWarmStart[1] * .8, 0, 0], [guideWarmStart[0] * 1.5, guideWarmStart[1] * 1.2, 0, 0]]);
            }
            else
            {
                double rate = coefficients.ElementAtOrDefault(1), exponent = coefficients.ElementAtOrDefault(2);
                var starts = new List<double[]>();
                foreach (double beta2 in new[] { -.5, -.2, -.05, .05, .2, .5 })
                    starts.Add([rate, exponent, beta2, 0]);
                dynamicFit = RegressionEngine.FitEquation(pairs, dynamicFamily, starts);
            }
            if (dynamicFit is null || !dynamicFit.B("converged"))
                throw new InvalidOperationException($"Não foi possível ajustar {dynamicFamily.Name} aos pares de idade e altura por parcela ({dynamicFit?.S("status", "sem convergência") ?? "inicializações inválidas"}). Confira se o estrato identifica a parcela e se há medições repetidas.");
        }

        var points = ChartPointView.Open(data, chart).Points().Where(p => !p.Excluded && double.IsFinite(p.X)).Select(p => p.X).ToArray();
        if (points.Length == 0) throw new InvalidOperationException("O gráfico não tem pontos válidos para definir o intervalo de idade.");
        double min = chart.N("xmin", points.Min()), max = chart.N("xmax", points.Max());
        if (!double.IsFinite(min) || !double.IsFinite(max) || max <= min) throw new InvalidOperationException("O intervalo de idade do gráfico é inválido.");

        var curves = new JsonArray();
        double[]? dynamicCoefficients = dynamicFit is null ? null
            : Enumerable.Range(0, dynamicFamily!.Parameters).Select(i => dynamicFit.N("b" + i)).ToArray();
        Formula? dynamicFormula = dynamicFamily is null ? null : new Formula(dynamicFamily.Formula,
            Enumerable.Range(0, dynamicFamily.Parameters).Select(i => "b" + i).Concat(["x", "x1", "x2", "x3", "t"]));
        for (int i = 0; i < siteIndices.Length; i++)
        {
            int classIndex = siteIndices.Length == 2
                ? (i == 0 ? 0 : 2)
                : Math.Min(2, i * 3 / siteIndices.Length);
            double targetAtBase = siteIndices[i];
            var curvePoints = new JsonArray();
            for (int step = 0; step <= 200; step++)
            {
                double axisX = min + (max - min) * step / 200;
                double age = axisX * (dynamicFit is null ? axisScale : dynamicAxisScale);
                double y = curveMethod == Anamorphic
                    ? Evaluate(age) * targetAtBase / baseY
                    : DynamicPredict(dynamicFamily!, dynamicFormula!, dynamicCoefficients!, age, referenceAge, targetAtBase);
                if (double.IsFinite(y)) curvePoints.Add(new JsonArray(axisX, y));
            }
            curves.Add(new JsonObject
            {
                ["label"] = $"{Classes[classIndex]} · IS {targetAtBase:G6}",
                ["color"] = Colors[classIndex],
                ["points"] = curvePoints,
            });
        }
        data["reference_curves"] = curves;
        chart["site_index_overlay"] = true;
        chart["site_index_model"] = model.S("codigo");
        chart["site_index_curve_method"] = curveMethod;
        chart["site_index_reference_age"] = referenceAge;
        chart["site_index_curve_mode"] = spacingMode;
        chart["site_index_site_count"] = siteIndices.Length;
        if (spacingMode == DeviationPercent)
        {
            chart["site_index_deviation_percent"] = deviationPercent;
            chart.Remove("site_index_spacing");
            chart.Remove("site_index_anchor");
            chart.Remove("site_index_anchor_value");
        }
        else
        {
            chart.Remove("site_index_deviation_percent");
            chart["site_index_spacing"] = siteSpacing;
            chart["site_index_anchor"] = anchor;
            chart["site_index_anchor_value"] = anchorValue;
        }
        chart["site_index_guide"] = new JsonObject
        {
            ["code"] = model.S("codigo"),
            ["name"] = model.S("name"),
            ["source_y"] = model.S("source_y"),
            ["formula"] = model.S("formula"),
            ["coefficients"] = model["coefficients"]?.DeepClone(),
            ["reference_age"] = model.N("reference_age"),
            ["age_unit"] = unit,
            ["year"] = model.N("ano"),
            ["curve_method"] = curveMethod,
            ["curve_mode"] = spacingMode,
            ["site_count"] = siteIndices.Length,
            ["site_spacing"] = spacingMode == CountAndSpacing ? JsonValue.Create(siteSpacing) : null,
            ["site_anchor"] = spacingMode == CountAndSpacing ? JsonValue.Create(anchor) : null,
            ["site_anchor_value"] = spacingMode == CountAndSpacing ? JsonValue.Create(anchorValue) : null,
            ["deviation_percent"] = spacingMode == DeviationPercent ? JsonValue.Create(deviationPercent) : null,
            ["index_values"] = new JsonArray(siteIndices.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray()),
            ["dynamic_model"] = dynamicFamily?.Name,
            ["dynamic_formula"] = dynamicFamily?.Formula,
            ["dynamic_coefficients"] = dynamicCoefficients is null ? null : new JsonArray(
                dynamicCoefficients.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray()),
            ["longitudinal_pair_count"] = dynamicFit?.N("n"),
            ["longitudinal_plot_count"] = dynamicFit is null ? null : longitudinalPlotCount,
        };

        double Evaluate(double age) => formula.Evaluate(symbol => symbol switch
        {
            "x" or "x1" or "t" => age,
            _ when symbol.Length > 1 && symbol[0] == 'b' && int.TryParse(symbol.AsSpan(1), out int index)
                && index >= 0 && index < coefficients.Length => coefficients[index],
            _ => throw new InvalidDataException($"Símbolo não reconhecido na equação: {symbol}."),
        });
    }

    private static ChartPoint[] BuildLongitudinalPairs(JsonObject chart, JsonObject data)
    {
        string stratum = chart.S("stratum");
        if (string.IsNullOrWhiteSpace(stratum))
            throw new InvalidOperationException("Para ajustar ADA/GADA, selecione em ‘Coluna de estrato’ o identificador da parcela. Cada parcela precisa ter alturas observadas em pelo menos duas idades.");
        double yearsScale = AgeScale(chart.S("x"), "anos");
        var measurements = ChartPointView.Open(data, chart).Points()
            .Where(p => !p.Excluded && double.IsFinite(p.X) && p.X > 0 && double.IsFinite(p.Y) && p.Y > 0
                && !string.IsNullOrWhiteSpace(p.Group) && !p.Group.Equals("Global", StringComparison.OrdinalIgnoreCase))
            .GroupBy(p => (Plot: p.Group, Age: Math.Round(p.X * yearsScale, 10)))
            .Select(group => (group.Key.Plot, group.Key.Age, Height: group.Average(p => p.Y)))
            .GroupBy(item => item.Plot, StringComparer.Ordinal)
            .ToArray();
        var pairs = new List<ChartPoint>();
        foreach (var plot in measurements)
        {
            var ordered = plot.OrderBy(item => item.Age).ToArray();
            for (int index = 1; index < ordered.Length; index++)
            {
                var initial = ordered[index - 1];
                var later = ordered[index];
                if (later.Age <= initial.Age) continue;
                pairs.Add(new(later.Age, later.Height, pairs.Count, plot.Key, X2: initial.Age,
                    X3: initial.Height, InputCount: 3));
            }
        }
        if (pairs.Count == 0)
            throw new InvalidOperationException($"Não encontrei medições repetidas por parcela usando o estrato ‘{stratum}’. Confira a coluna de estrato, a idade em X e se Y contém alturas observadas positivas.");
        return pairs.ToArray();
    }

    private static double DynamicPredict(RegressionFamily family, Formula formula, double[] coefficients,
        double ageYears, double referenceAgeYears, double referenceHeight)
    {
        return formula.Evaluate(symbol => symbol switch
        {
            "x" or "x1" or "t" => ageYears,
            "x2" => referenceAgeYears,
            "x3" => referenceHeight,
            _ when symbol.Length > 1 && symbol[0] == 'b' && int.TryParse(symbol.AsSpan(1), out int index)
                && index >= 0 && index < coefficients.Length => coefficients[index],
            _ => throw new InvalidDataException($"Símbolo não reconhecido na curva dinâmica: {symbol}."),
        });
    }

    private static double AgeScale(string xColumn, string modelUnit)
    {
        bool xMonths = xColumn.Contains("mes", StringComparison.OrdinalIgnoreCase);
        bool xYears = xColumn.Contains("ano", StringComparison.OrdinalIgnoreCase);
        if (xMonths && modelUnit == "anos") return 1.0 / 12;
        if (xYears && modelUnit == "meses") return 12;
        return 1;
    }
}

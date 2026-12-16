using System.Text;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Dendro.Core.Mathematics;
using Dendro.Core.Spreadsheets;
using Dendro.Core.Tabular;

namespace Dendro.Core.Regression;

public sealed record RegressionFamily(string Name, string Formula, int Parameters, string Id = "", int Predictors = 1);

public readonly record struct ChartPoint(
    double X,
    double Y,
    int Row,
    string Group,
    bool Excluded = false,
    int Side = 0,
    [property: JsonNumberHandling(JsonNumberHandling.AllowNamedFloatingPointLiterals)] double X2 = double.NaN,
    [property: JsonNumberHandling(JsonNumberHandling.AllowNamedFloatingPointLiterals)] double X3 = double.NaN,
    int InputCount = 1,
    [property: JsonNumberHandling(JsonNumberHandling.AllowNamedFloatingPointLiterals)] double ProjectionI2 = double.NaN,
    [property: JsonNumberHandling(JsonNumberHandling.AllowNamedFloatingPointLiterals)] double ProjectionY1 = double.NaN,
    [property: JsonNumberHandling(JsonNumberHandling.AllowNamedFloatingPointLiterals)] double ProjectionY2 = double.NaN
)
{
    public double Input(int index) => index switch
    {
        0 => X,
        1 when InputCount > 1 => X2,
        2 when InputCount > 2 => X3,
        _ => 0,
    };
}

public sealed record ChartResult(
    JsonObject Chart,
    ChartPoint[] Points,
    double[][][] Curves,
    int Invalid,
    int Filtered = 0
);

public sealed class RegressionEngine
{
    public const int MaximumParameters = 8;
    private const string GadaInternalId = "__gada_chapman_richards_internal";
    public static readonly (string Id, string Name)[] Objectives =
    [
        ("ols", "MQO"),
        ("wls", "Mínimos quadrados ponderados"),
        ("relative", "Mínimos quadrados relativos"),
        ("log", "Mínimos quadrados logarítmicos"),
        ("projection", "Ajuste direto da projeção"),
    ];
    private const double DomainTolerance = 1e-12;
    private static readonly ConcurrentDictionary<string, bool> NestedFormulaCache = new(StringComparer.Ordinal);
    private readonly IReadOnlyList<RegressionFamily> families;
    private readonly IReadOnlyList<RegressionFamily> warmFamilies;

    public RegressionEngine(IReadOnlyList<RegressionFamily>? families = null)
        : this(families, families) { }

    public RegressionEngine(
        IReadOnlyList<RegressionFamily>? families,
        IReadOnlyList<RegressionFamily>? warmFamilies
    )
    {
        this.families = families ?? Models;
        this.warmFamilies = warmFamilies ?? this.families;
    }

    public static readonly RegressionFamily[] Models =
    [
        new("Linear", "b0+b1*x", 2),
        new("Quadrático", "b0+b1*x+b2*x^2", 3),
        new("Cúbico", "b0+b1*x+b2*x^2+b3*x^3", 4),
        new("Exponencial", "b0*exp(b1*x)", 2),
        new("Potencial", "b0*x^b1", 2),
        new("Logarítmico", "b0+b1*log(x)", 2),
        new("Schumacher", "exp(b0+b1/x)", 2),
        new("Exponencial modificado", "b0*exp(b1/x)", 2),
        new("Gompertz", "b0*exp(-exp(b1-b2*x))", 3),
        new("Logística", "b0/(1+exp(b1-b2*x))", 3),
        new("Chapman–Richards", "b0*(1-exp(-b1*x))^b2", 3),
        new("Weibull", "b0*(1-exp(-b1*x^b2))", 3),
    ];

    public ChartResult Generate(DataTable table, JsonObject source, int? model = null)
        => Generate(table.Rows[0].Select(value => value?.ToString() ?? "").ToArray(), table.Rows.Skip(1), source, model);

    /// <summary>Fits one equation directly to prepared observations, including equations with multiple predictors.</summary>
    public static JsonObject FitEquation(ChartPoint[] points, RegressionFamily definition,
        IReadOnlyList<double[]>? warmStarts = null)
    {
        if (points.Length == 0) throw new InvalidDataException("Não há observações para ajustar a equação.");
        return Fit(points, definition, 0, "ols", 1, warmStarts);
    }

    public ChartResult Generate(string[] columns, IEnumerable<object?[]> rows, JsonObject source, int? model = null)
    {
        var chart = source.DeepClone().AsObject();
        string[] predictors = chart["x_variables"] is JsonArray configuredPredictors
            ? configuredPredictors.Select(n => n?.GetValue<string>() ?? "").Take(3).ToArray()
            : [chart.S("x")];
        if (predictors.Length is < 1 or > 3 || predictors.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("Selecione de 1 a 3 variáveis explicativas.");
        int[] xcs = predictors.Select(RequireColumn).ToArray();
        int yc = RequireColumn(chart.S("y")),
            gc = chart.S("stratum").Length > 0 ? RequireColumn(chart.S("stratum")) : -1,
            invalid = 0, filtered = 0;
        double xFilterMin = chart["filter_x_min"] == null ? double.NegativeInfinity : chart.N("filter_x_min", double.NaN),
            xFilterMax = chart["filter_x_max"] == null ? double.PositiveInfinity : chart.N("filter_x_max", double.NaN),
            yFilterMin = chart["filter_y_min"] == null ? double.NegativeInfinity : chart.N("filter_y_min", double.NaN),
            yFilterMax = chart["filter_y_max"] == null ? double.PositiveInfinity : chart.N("filter_y_max", double.NaN);
        if (!double.IsFinite(xFilterMin) && !double.IsNegativeInfinity(xFilterMin)
            || !double.IsFinite(xFilterMax) && !double.IsPositiveInfinity(xFilterMax)
            || !double.IsFinite(yFilterMin) && !double.IsNegativeInfinity(yFilterMin)
            || !double.IsFinite(yFilterMax) && !double.IsPositiveInfinity(yFilterMax)
            || xFilterMin >= xFilterMax || yFilterMin >= yFilterMax)
            throw new InvalidDataException("Os intervalos dos filtros X/Y são inválidos.");
        string[] objectiveIds = ReadObjectives(chart);
        double weightExponent = chart.N("weight_exponent", 1);
        if (!double.IsFinite(weightExponent) || weightExponent is < 0 or > 2)
            throw new InvalidDataException("O expoente de ponderação deve estar entre 0 e 2.");
        int projectionI2Column = -1, projectionY1Column = -1, projectionY2Column = -1;
        if (objectiveIds.Contains("projection", StringComparer.Ordinal))
        {
            projectionI2Column = RequireColumn(chart.S("projection_i2"));
            projectionY1Column = RequireColumn(chart.S("projection_y1"));
            projectionY2Column = RequireColumn(chart.S("projection_y2"));
        }
        var excluded = (chart["excluded"] as JsonArray ?? [])
            .Select(n => (int)JsonExtensions.Number(n))
            .ToHashSet();
        var points = new List<ChartPoint>();
        bool? categoricalX = null, categoricalY = null;
        var xCategories = new Dictionary<string, int>(StringComparer.Ordinal);
        var yCategories = new Dictionary<string, int>(StringComparer.Ordinal);
        int row = 1;
        foreach (var values in rows)
        {
            string group = gc >= 0 ? TableCursor.Text(Cell(values, gc)) : "Global";
            if (
                (chart.B("group_selected") || chart.S("group").Length > 0)
                && chart.S("group") != group
            )
            {
                row++;
                continue;
            }
            object? rawX = Cell(values, xcs[0]), rawY = Cell(values, yc);
            if (categoricalX is null && HasValue(rawX))
            {
                categoricalX = rawX is string;
                if (categoricalX == true) DisableNumericAxis(true);
            }
            if (categoricalY is null && HasValue(rawY))
            {
                categoricalY = rawY is string;
                if (categoricalY == true) DisableNumericAxis(false);
            }
            double x = categoricalX == true ? Category(rawX, xCategories) : NumberCell(rawX),
                x2 = xcs.Length > 1 ? Number(values, xcs[1]) : double.NaN,
                x3 = xcs.Length > 2 ? Number(values, xcs[2]) : double.NaN,
                y = categoricalY == true ? Category(rawY, yCategories) : NumberCell(rawY);
            if (
                !double.IsFinite(x)
                || (xcs.Length > 1 && !double.IsFinite(x2))
                || (xcs.Length > 2 && !double.IsFinite(x3))
                || !double.IsFinite(y)
                || (chart.B("log_x") && x <= 0)
                || (chart.B("log_y") && y <= 0)
            )
            {
                invalid++;
                row++;
                continue;
            }
            if (x < xFilterMin || x > xFilterMax || y < yFilterMin || y > yFilterMax)
            {
                filtered++;
                row++;
                continue;
            }
            points.Add(new(x, y, row, group, excluded.Contains(row), X2: x2, X3: x3, InputCount: xcs.Length,
                ProjectionI2: projectionI2Column >= 0 ? Number(values, projectionI2Column) : double.NaN,
                ProjectionY1: projectionY1Column >= 0 ? Number(values, projectionY1Column) : double.NaN,
                ProjectionY2: projectionY2Column >= 0 ? Number(values, projectionY2Column) : double.NaN));
            row++;
        }
        bool isCategoricalX = categoricalX == true, isCategoricalY = categoricalY == true;
        string[] xCategoryLabels = CompactCategories(xCategories, points, isCategoricalX, true);
        string[] yCategoryLabels = CompactCategories(yCategories, points, isCategoricalY, false);
        chart["x_categorical"] = isCategoricalX;
        chart["y_categorical"] = isCategoricalY;
        chart["x_categories"] = new JsonArray(xCategoryLabels.Select(label => (JsonNode?)JsonValue.Create(label)).ToArray());
        chart["y_categories"] = new JsonArray(yCategoryLabels.Select(label => (JsonNode?)JsonValue.Create(label)).ToArray());
        if (model is not null && (isCategoricalX || isCategoricalY))
            throw new InvalidDataException("Ajuste de regressão requer eixos X e Y numéricos; use os campos textuais apenas para agrupar o gráfico.");
        if (points.Count == 0)
            throw new InvalidDataException(
                filtered > 0
                    ? "Os filtros de X/Y removeram todas as observações válidas. Amplie os intervalos e tente novamente."
                    : "Não há pares numéricos válidos para X e Y neste estrato/escala."
            );
        var bounds=ChartBounds.Calculate(points.Where(p=>chart.B("show_removed")||!p.Excluded).Select(p=>(p.X,p.Y)),chart);
        _=ChartTicks.Create(bounds.XMin,bounds.XMax,chart.N("x_tick_step"),chart.B("log_x"));
        _=ChartTicks.Create(bounds.YMin,bounds.YMax,chart.N("y_tick_step"),chart.B("log_y"));
        if(chart.S("stratum").Length>0)
        {
            var colors=chart["group_colors"]?.DeepClone().AsObject()??new JsonObject();
            var groups=points.Select(p=>p.Group).Distinct().Order(StringComparer.Ordinal).ToArray();
            var used=groups.Where(g=>colors[g]!=null).Select(g=>colors.S(g)).ToHashSet(StringComparer.OrdinalIgnoreCase);int next=0;
            foreach(string group in groups)if(colors[group]==null){string candidate;do{candidate=ChartPalette.At(next++);}while(!used.Add(candidate));colors[group]=candidate;}
            chart["group_colors"]=colors;
        }
        string signature = Signature(points, xCategoryLabels, yCategoryLabels);
        if (chart.S("fit_signature") != signature)
            foreach (
                string key in new[]
                {
                    "fits",
                    "frontier_points",
                    "fit_signature",
                    "selected_fit",
                    "selected_fits",
                }
            )
                chart.Remove(key);
        if (model is not null)
        {
            chart.Remove("selected_fit");
            chart.Remove("selected_fits");
            if (model < -2 || model >= families.Count)
                throw new InvalidDataException("Selecione um modelo válido.");
            int k = (int)chart.N("parameters", 3);
            if (k is < 1 or > MaximumParameters)
                throw new InvalidDataException($"Declare de 1 a {MaximumParameters} coeficientes.");
            bool custom = model == -1;
            if (custom)
                _ = new Formula(
                    chart.S("formula"),
                    Enumerable.Range(0, k).Select(i => "b" + i).Concat(["x", "x1", "x2", "x3", "t"])
                );
            var fits = new List<JsonObject>();
            var envelope = new JsonArray();
            int[]? predictorFilter = chart["fit_predictors"] is JsonArray configuredCounts
                ? configuredCounts.Select(n => (int)JsonExtensions.Number(n)).Where(n => n is >= 1 and <= 3).Distinct().ToArray()
                : null;
            var comparisonFamilies = model == -2 && predictorFilter is { Length: > 0 }
                ? families.Where(f => predictorFilter.Contains(f.Predictors)).ToArray()
                : families.ToArray();
            if (model == -2 && chart["fit_model_ids"] is JsonArray selectedModelIds)
            {
                var ids = selectedModelIds.Select(n => n?.GetValue<string>() ?? "")
                    .Where(id => id.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
                if (ids.Length == 0)
                    throw new InvalidDataException("Selecione ao menos um modelo para o ajuste em lote.");
                var available = comparisonFamilies.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
                if (ids.Any(id => !available.Contains(id)))
                    throw new InvalidDataException("Um dos modelos selecionados não está disponível neste projeto.");
                var selected = ids.ToHashSet(StringComparer.Ordinal);
                comparisonFamilies = comparisonFamilies.Where(f => selected.Contains(f.Id)).ToArray();
            }
            if (model == -2 && comparisonFamilies.Length == 0)
                throw new InvalidDataException("Não há modelos cadastrados nos grupos selecionados.");
            var kept = points
                .Where(p => !p.Excluded)
                .OrderBy(p => p.Group, StringComparer.Ordinal)
                .ThenBy(p => p.Row)
                .GroupBy(p => p.Group)
                .ToArray();
            if (kept.Length == 0)
                throw new InvalidDataException("Não há pontos mantidos para ajustar.");
            if (kept.Length > 1000)
                throw new InvalidDataException("Há mais de 1.000 estratos. Selecione um grupo.");
            foreach (var group in kept)
            {
                int frontier = (int)chart.N("frontier");
                int[] sides = frontier switch
                {
                    1 => [1],
                    2 => [2],
                    3 => [1, 2],
                    _ => [0],
                };
                foreach (int side in sides)
                {
                    var data = group.ToArray();
                    if (side != 0)
                    {
                        if (data.Length < 4)
                            continue;
                        int bins = Math.Clamp(
                            Math.Min((int)chart.N("bins", 20), data.Length / 3),
                            4,
                            1000
                        );
                        double lo = data.Min(p => p.X),
                            hi = data.Max(p => p.X);
                        if (!(hi > lo))
                            continue;
                        data = data.GroupBy(p =>
                                Math.Min(bins - 1, (int)((p.X - lo) / (hi - lo) * bins))
                            )
                            .OrderBy(g => g.Key)
                            .Select(g =>
                            {
                                var p = side == 1 ? g.MaxBy(p => p.Y)! : g.MinBy(p => p.Y)!;
                                return p with
                                {
                                    X = lo + (g.Key + .5) * (hi - lo) / bins,
                                    Side = side,
                                };
                            })
                            .ToArray();
                        foreach (var p in data)
                            envelope.Add(
                                new JsonObject
                                {
                                    ["x"] = p.X,
                                    ["y"] = p.Y,
                                    ["group"] = p.Group,
                                    ["side"] = side,
                                }
                            );
                    }
                    if (model == -2)
                    {
                        foreach (string objectiveId in objectiveIds)
                        {
                            var completed = new List<(RegressionFamily Family, JsonObject Fit)>();
                            foreach (var definition in comparisonFamilies
                                .OrderBy(f => f.Predictors)
                                .ThenBy(f => f.Parameters)
                                .ThenBy(f => f.Id, StringComparer.Ordinal))
                            {
                                var warmStarts = new List<double[]>();
                                foreach (var previous in completed)
                                    if (TryNestedStart(previous.Family, previous.Fit, definition, out var start))
                                    {
                                        warmStarts.Add(start);
                                        foreach (double multiplier in new[] { .5, 2d })
                                        {
                                            var ratePerturbation = (double[])start.Clone();
                                            ratePerturbation[1] *= multiplier;
                                            warmStarts.Add(ratePerturbation);
                                        }
                                        AddWarmStartPerturbations(start, previous.Family.Parameters, definition, data, warmStarts);
                                    }
                                foreach (var parent in warmFamilies
                                    .Where(f => f.Predictors < definition.Predictors)
                                    .Where(f => completed.All(previous => previous.Family.Id != f.Id))
                                    .Where(f => FormulasNestAtZero(f, definition)))
                                {
                                    var parentFit = Fit(data, parent, side, objectiveId, weightExponent);
                                    if (TryNestedStart(parent, parentFit, definition, out var start))
                                    {
                                        warmStarts.Add(start);
                                        AddWarmStartPerturbations(start, parent.Parameters, definition, data, warmStarts);
                                    }
                                }
                                var fit = Fit(data, definition, side, objectiveId, weightExponent, warmStarts);
                                completed.Add((definition, fit));
                                fits.Add(fit);
                            }
                            if (custom)
                                fits.Add(Fit(data, new("Personalizado", chart.S("formula"), k), side, objectiveId, weightExponent));
                        }
                    }
                    else
                    {
                        int index = model.Value;
                        var definition = index < 0
                            ? new RegressionFamily("Personalizado", chart.S("formula"), k,
                                Predictors: (int)chart.N("predictor_count", 1))
                            : families[index];
                        foreach (string objectiveId in objectiveIds)
                        {
                            var warmStarts = new List<double[]>();
                            foreach (var parent in warmFamilies
                                .Where(f => f.Predictors < definition.Predictors)
                                .Where(f => FormulasNestAtZero(f, definition)))
                            {
                                var parentFit = Fit(data, parent, side, objectiveId, weightExponent);
                                if (TryNestedStart(parent, parentFit, definition, out var start))
                                {
                                    warmStarts.Add(start);
                                    AddWarmStartPerturbations(start, parent.Parameters, definition, data, warmStarts);
                                }
                            }
                            fits.Add(Fit(data, definition, side, objectiveId, weightExponent, warmStarts));
                        }
                    }
                }
            }
            if (fits.Count == 0)
                throw new InvalidDataException(
                    "Não há pontos suficientes para formar a fronteira."
                );
            chart["fits"] = new JsonArray(
                fits.OrderBy(f => f.S("group"), StringComparer.Ordinal)
                    .ThenBy(f => f.N("frontier"))
                    .ThenByDescending(f => f.B("converged"))
                    .ThenBy(f => f.N("rmse", double.PositiveInfinity))
                    .ThenBy(f => f.S("model"), StringComparer.Ordinal)
                    .Cast<JsonNode?>()
                    .ToArray()
            );
            chart["frontier_points"] = envelope;
            chart["fit_signature"] = signature;
        }
        var curves = (chart["fits"] as JsonArray ?? [])
            .Select(f =>
            {
                if (!f.B("converged"))
                    return Array.Empty<double[]>();
                var formula = new Formula(f.S("formula"), FormulaSymbols((int)f.N("parameters")));
                var b = Enumerable.Range(0, MaximumParameters).Select(i => f.N("b" + i)).ToArray();
                return Enumerable
                    .Range(0, 201)
                    .Select(i =>
                    {
                        double x = f.N("xmin") + (f.N("xmax") - f.N("xmin")) * i / 200;
                        double y = formula.Evaluate(s => s switch
                        {
                            "x" or "x1" or "t" => x,
                            "x2" => f.N("x2_mean"),
                            "x3" => f.N("x3_mean"),
                            _ => b[int.Parse(s.AsSpan(1), System.Globalization.CultureInfo.InvariantCulture)],
                        });
                        return new[] { x, y };
                    })
                    .Where(p => double.IsFinite(p[1]))
                    .ToArray();
            })
            .ToArray();
        return new(chart, points.ToArray(), curves, invalid, filtered);

        int RequireColumn(string name)
        {
            int index = Array.FindIndex(columns, column => string.Equals(column, name, StringComparison.Ordinal));
            return index >= 0 ? index : throw new InvalidDataException($"Coluna obrigatória ausente: {name}.");
        }

        static object? Cell(object?[] values, int column) => column >= 0 && column < values.Length ? values[column] : null;

        static double Number(object?[] values, int column)
        {
            return NumberCell(Cell(values, column));
        }

        static double NumberCell(object? cell)
        {
            if (cell is double d) return d;
            if (cell is int i) return i;
            if (cell is long l) return l;
            return double.TryParse(TableCursor.Text(cell).Trim().Replace(',', '.'),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double number) ? number : double.NaN;
        }

        static bool HasValue(object? value) => TableCursor.Text(value).Trim().Length > 0;

        static double Category(object? value, Dictionary<string, int> categories)
        {
            string label = TableCursor.Text(value).Trim();
            if (label.Length == 0) return double.NaN;
            if (!categories.TryGetValue(label, out int position))
                categories.Add(label, position = categories.Count);
            return position;
        }

        static string[] CompactCategories(Dictionary<string, int> categories, List<ChartPoint> points, bool categorical, bool x)
        {
            if (!categorical) return [];
            var used = points.Select(point => (int)(x ? point.X : point.Y)).ToHashSet();
            var entries = categories.OrderBy(pair => pair.Value).Where(pair => used.Contains(pair.Value)).ToArray();
            var remap = entries.Select((entry, index) => (entry.Value, index)).ToDictionary(item => item.Value, item => item.index);
            for (int i = 0; i < points.Count; i++)
            {
                ChartPoint point = points[i];
                points[i] = x
                    ? point with { X = remap[(int)point.X] }
                    : point with { Y = remap[(int)point.Y] };
            }
            return entries.Select(entry => entry.Key).ToArray();
        }

        void DisableNumericAxis(bool x)
        {
            string axis = x ? "x" : "y";
            chart["log_" + axis] = false;
            foreach (string suffix in new[] { "min", "max", "_tick_step" }) chart.Remove(axis + suffix);
            chart.Remove("filter_" + axis + "_min");
            chart.Remove("filter_" + axis + "_max");
            if (x) { xFilterMin = double.NegativeInfinity; xFilterMax = double.PositiveInfinity; }
            else { yFilterMin = double.NegativeInfinity; yFilterMax = double.PositiveInfinity; }
            chart.Remove("reference_lines");
            chart.Remove("reference_curves");
        }
    }

    private static string Signature(IEnumerable<ChartPoint> points, IEnumerable<string> xCategories, IEnumerable<string> yCategories)
    {
        ulong hash = 14695981039346656037;
        var groupBytes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        void Bytes(byte[] data)
        {
            foreach (byte b in data)
            {
                hash ^= b;
                hash *= 1099511628211;
            }
        }
        Bytes(Encoding.UTF8.GetBytes("\0x\0"));
        foreach (string label in xCategories) Bytes(Encoding.UTF8.GetBytes(label + "\0"));
        Bytes(Encoding.UTF8.GetBytes("\0y\0"));
        foreach (string label in yCategories)
            Bytes(Encoding.UTF8.GetBytes(label + "\0"));
        foreach (var p in points)
        {
            AddLong((ulong)BitConverter.DoubleToInt64Bits(p.X));
            // Preserve the existing signature layout: X is also predictor 1.
            AddLong((ulong)BitConverter.DoubleToInt64Bits(p.X));
            if (p.InputCount > 1) AddLong((ulong)BitConverter.DoubleToInt64Bits(p.X2));
            if (p.InputCount > 2) AddLong((ulong)BitConverter.DoubleToInt64Bits(p.X3));
            AddLong((ulong)BitConverter.DoubleToInt64Bits(p.Y));
            AddLong((uint)p.Row);
            if (!groupBytes.TryGetValue(p.Group, out var encodedGroup))
                groupBytes.Add(p.Group, encodedGroup = Encoding.UTF8.GetBytes(p.Group + "\0"));
            Bytes(encodedGroup);
            hash ^= p.Excluded ? (byte)1 : (byte)0;
            hash *= 1099511628211;
        }
        return hash.ToString("x16");

        void AddLong(ulong value)
        {
            for (int i = 0; i < 8; i++)
            {
                hash ^= (byte)value;
                hash *= 1099511628211;
                value >>= 8;
            }
        }
    }

    private static bool TryNestedStart(
        RegressionFamily parent,
        JsonObject parentFit,
        RegressionFamily child,
        out double[] start
    )
    {
        start = new double[MaximumParameters];
        if (!parentFit.B("converged") || parent.Predictors >= child.Predictors
            || parent.Parameters > child.Parameters || parent.Parameters is < 1 or > MaximumParameters
            || child.Parameters is < 1 or > MaximumParameters)
            return false;

        string cacheKey = string.Join("\0", parent.Predictors, parent.Parameters, parent.Formula,
            child.Predictors, child.Parameters, child.Formula);
        if (!NestedFormulaCache.GetOrAdd(cacheKey, _ => FormulasNestAtZero(parent, child)))
            return false;

        for (int i = 0; i < parent.Parameters; i++)
            start[i] = parentFit.N("b" + i);
        return true;
    }

    private static bool FormulasNestAtZero(RegressionFamily parent, RegressionFamily child)
    {
        var parentFormula = new Formula(parent.Formula, FormulaSymbols(parent.Parameters));
        var childFormula = new Formula(child.Formula, FormulaSymbols(child.Parameters));
        double[] x1 = [.4, 1.7, 8.9, 37.2],
            x2 = [-2.3, .25, 7.8, 41.6],
            x3 = [.15, 1.4, 9.1, 30.7];
        for (int probe = 0; probe < x1.Length; probe++)
        {
            var coefficients = new double[MaximumParameters];
            coefficients[0] = 1.3 + .7 * probe;
            coefficients[1] = .07 + .11 * probe;
            coefficients[2] = .55 + .35 * probe;
            coefficients[3] = 0;
            double oldValue,
                newValue;
            try
            {
                oldValue = Evaluate(parentFormula, coefficients, x1[probe], x2[probe], x3[probe]);
                newValue = Evaluate(childFormula, coefficients, x1[probe], x2[probe], x3[probe]);
            }
            catch (Exception ex) when (ex is ArithmeticException or InvalidDataException)
            {
                return false;
            }
            if (!double.IsFinite(oldValue) || !double.IsFinite(newValue)
                || Math.Abs(oldValue - newValue) > 1e-10 * Math.Max(1, Math.Abs(oldValue)))
                return false;
        }
        return true;
    }

    private static string[] FormulaSymbols(int parameters) =>
        [.. Enumerable.Range(0, parameters).Select(i => "b" + i), "x", "x1", "x2", "x3", "t"];

    private static double Evaluate(Formula formula, double[] b, double x1, double x2, double x3) =>
        formula.Evaluate(symbol => symbol switch
        {
            "x" or "x1" or "t" => x1,
            "x2" => x2,
            "x3" => x3,
            _ => b[symbol[1] - '0'],
        });

    private static void AddWarmStartPerturbations(
        double[] start,
        int parentParameters,
        RegressionFamily child,
        ChartPoint[] points,
        List<double[]> starts
    )
    {
        double scale = 0;
        for (int predictor = 1; predictor < child.Predictors; predictor++)
            foreach (var point in points)
                scale = Math.Max(scale, Math.Abs(point.Input(predictor)));
        scale = scale > 0 && double.IsFinite(scale) ? 1 / scale : 1;
        for (int parameter = parentParameters; parameter < child.Parameters; parameter++)
        {
            foreach (double sign in new[] { -1d, 1d })
            {
                var perturbed = (double[])start.Clone();
                perturbed[parameter] = sign * scale;
                starts.Add(perturbed);
            }
        }
    }

    private static double[][] StartingPoints(
        int model,
        int parameters,
        double xmin,
        double xmax,
        double ymin,
        double ymax,
        double mean,
        IReadOnlyList<double[]>? warmStarts
    )
    {
        var starts = new List<double[]>();
        void Add(double[] values)
        {
            if (values.Length == MaximumParameters && values.All(double.IsFinite)
                && !starts.Any(existing => existing.SequenceEqual(values)))
                starts.Add((double[])values.Clone());
        }

        double scale = Math.Max(Math.Abs(xmax), 1);
        for (int seed = 0; seed < 5; seed++)
        {
            double[] b = new double[MaximumParameters];
            b[0] = mean;
            b[1] = (ymax - ymin) / (xmax - xmin);
            b[2] = .01;
            switch (model)
            {
                case 3:
                    b[0] = Math.Max(mean, .001);
                    b[1] = .1 / scale;
                    break;
                case 4:
                    b[0] = Math.Max(mean, .001) / Math.Pow(Math.Max(xmax, 1), .5);
                    b[1] = .5;
                    break;
                case 6:
                    b[0] = Math.Log(Math.Max(mean, .001));
                    b[1] = -scale * .3;
                    break;
                case 7:
                    b[0] = Math.Max(ymax, .001);
                    b[1] = -scale * .3;
                    break;
                case 8:
                case 9:
                    b[0] = Math.Max(ymax, 1) * 1.2;
                    b[1] = 1;
                    b[2] = 2 / scale;
                    break;
                case 10:
                case 11:
                    b[0] = Math.Max(ymax, 1) * 1.2;
                    b[1] = 1 / scale;
                    b[2] = 1.5;
                    break;
            }
            double multiplier = seed switch { 0 => 1, 1 => .1, 2 => 10, 3 => -1, _ => 2 };
            for (int j = 0; j < parameters; j++) b[j] *= multiplier;
            Add(b);
        }

        foreach (var warm in warmStarts ?? [])
        {
            if (warm.Length != MaximumParameters || warm.Any(value => !double.IsFinite(value))) continue;
            Add(warm);
        }
        return starts.ToArray();
    }

    private static JsonObject Fit(ChartPoint[] sourcePoints, RegressionFamily definition, int side,
        string objectiveId = "ols", double weightExponent = 1, IReadOnlyList<double[]>? warmStarts = null)
    {
        var result = definition.Id != GadaInternalId && IsGadaChapmanRichards(definition)
            ? FitGadaChapmanRichards(sourcePoints, definition, side, objectiveId, weightExponent, warmStarts)
            : FitCore(sourcePoints, definition, side, objectiveId, weightExponent, warmStarts);
        if (definition.Id != GadaInternalId)
            AddParameterInference(result, sourcePoints, definition, side, objectiveId, weightExponent);
        return result;
    }

    /// <summary>
    /// Asymptotic (linearized) inference for the fitted coefficients: standard errors, coefficient of
    /// variation, t values and the correlation matrix, from Cov(b) = s² (JᵀJ)⁻¹ evaluated at the solution,
    /// with J the Jacobian of the objective residuals and s² = SQR / (n − p).
    /// Remeasured plots are treated as independent observations, so the errors are optimistic in that case.
    /// </summary>
    private static void AddParameterInference(JsonObject result, ChartPoint[] sourcePoints, RegressionFamily definition,
        int side, string objectiveId, double weightExponent)
    {
        const double CvWarningPercent = 20, CorrelationWarning = .99;
        int k = definition.Parameters;
        for (int j = 0; j < k; j++)
        {
            result["se_b" + j] = null;
            result["cv_b" + j] = null;
            result["t_b" + j] = null;
        }
        result["correlation"] = null;
        result["max_abs_correlation"] = null;
        result["max_cv_pct"] = null;
        result["inference_df"] = null;
        result["inference_warnings"] = new JsonArray();
        result["inference_status"] = "NÃO CALCULADA";
        void Fail(string reason) => result["inference_status"] = reason;
        if (side != 0) { Fail("NÃO SE APLICA À FRONTEIRA"); return; }
        if (!result.B("converged") || result.S("diagnostic_status") == "SOLUÇÃO DEGENERADA") { Fail("AJUSTE NÃO CONVERGENTE"); return; }
        var b = new double[MaximumParameters];
        for (int j = 0; j < k; j++) b[j] = result.N("b" + j, double.NaN);
        if (b.Take(k).Any(value => !double.IsFinite(value))) { Fail("COEFICIENTES INVÁLIDOS"); return; }
        double scale = objectiveId == "projection"
            ? sourcePoints.SelectMany(p => new[] { Math.Abs(p.ProjectionY1), Math.Abs(p.ProjectionY2) }).Where(double.IsFinite).DefaultIfEmpty(1).Max()
            : sourcePoints.Select(p => Math.Abs(p.Y)).Where(double.IsFinite).DefaultIfEmpty(1).Max();
        double tolerance = Math.Max(1, scale) * DomainTolerance;
        var points = sourcePoints.Where(point => ObjectiveDomainValid(point, objectiveId, weightExponent, tolerance)).ToArray();
        int n = points.Length, df = n - k;
        if (df <= 0) { Fail("GRAUS DE LIBERDADE INSUFICIENTES"); return; }
        Formula formula;
        try { formula = new Formula(definition.Formula, FormulaSymbols(k)); }
        catch (Exception) { Fail("FÓRMULA INVÁLIDA"); return; }
        double Predict(double[] c, ChartPoint point, double x) => formula.Evaluate(symbol => symbol switch
        {
            "x" or "x1" or "t" => x,
            "x2" => point.Input(1),
            "x3" => point.Input(2),
            _ => c[int.Parse(symbol.AsSpan(1), System.Globalization.CultureInfo.InvariantCulture)],
        });
        double Residual(double[] c, ChartPoint point)
        {
            double predicted, observed;
            if (objectiveId == "projection")
            {
                double initial = Predict(c, point, point.X), future = Predict(c, point, point.ProjectionI2);
                if (!double.IsFinite(initial) || initial <= tolerance || !double.IsFinite(future) || future < 0) return double.NaN;
                predicted = point.ProjectionY1 * future / initial;
                observed = point.ProjectionY2;
            }
            else
            {
                predicted = Predict(c, point, point.X);
                observed = point.Y;
            }
            if (!double.IsFinite(predicted)) return double.NaN;
            double residual = observed - predicted;
            return objectiveId switch
            {
                "ols" or "projection" => residual,
                "wls" => residual / Math.Sqrt(Math.Pow(point.Y, weightExponent)),
                "relative" => residual / point.Y,
                "log" when predicted > tolerance => Math.Log(point.Y) - Math.Log(predicted),
                _ => double.NaN,
            };
        }
        var information = new double[k, k];
        var row = new double[k];
        var shifted = (double[])b.Clone();
        double sse = 0;
        foreach (var point in points)
        {
            double residual = Residual(b, point);
            if (!double.IsFinite(residual)) { Fail("RESÍDUO NÃO FINITO"); return; }
            sse += residual * residual;
            for (int j = 0; j < k; j++)
            {
                double original = b[j], delta = 1e-5 * Math.Max(Math.Abs(original), 1e-6);
                shifted[j] = original + delta;
                double up = Residual(shifted, point);
                shifted[j] = original - delta;
                double down = Residual(shifted, point);
                shifted[j] = original;
                row[j] = (up - down) / (2 * delta);
                if (!double.IsFinite(row[j])) { Fail("JACOBIANA NÃO FINITA"); return; }
            }
            for (int j = 0; j < k; j++)
                for (int h = 0; h < k; h++)
                    information[j, h] += row[j] * row[h];
        }
        // Scale JᵀJ to unit diagonal before inverting, so parameters of very different magnitudes
        // (e.g. assíntota ~300 and taxa ~0,01) do not make the solve fail for numerical reasons.
        var norm = new double[k];
        for (int j = 0; j < k; j++)
        {
            norm[j] = Math.Sqrt(information[j, j]);
            if (!double.IsFinite(norm[j]) || norm[j] <= 0) { Fail($"b{j} SEM EFEITO NAS PREDIÇÕES"); return; }
        }
        var scaled = new double[k, k];
        for (int j = 0; j < k; j++)
            for (int h = 0; h < k; h++)
                scaled[j, h] = information[j, h] / (norm[j] * norm[h]);
        var inverse = new double[k, k];
        for (int col = 0; col < k; col++)
        {
            var unit = new double[k];
            unit[col] = 1;
            if (!InventoryMath.Solve(scaled, unit, out var solution)) { Fail("MATRIZ SINGULAR (PARÂMETROS NÃO IDENTIFICÁVEIS)"); return; }
            for (int j = 0; j < k; j++) inverse[j, col] = solution[j];
        }
        double variance = sse / df;
        var warnings = new JsonArray();
        double maxCv = 0, maxCorrelation = 0;
        for (int j = 0; j < k; j++)
        {
            double se = Math.Sqrt(Math.Max(variance * inverse[j, j], 0)) / norm[j];
            double cv = b[j] != 0 ? 100 * se / Math.Abs(b[j]) : double.PositiveInfinity;
            result["se_b" + j] = JsonExtensions.Finite(se);
            result["cv_b" + j] = JsonExtensions.Finite(Math.Round(cv, 2));
            result["t_b" + j] = se > 0 ? JsonExtensions.Finite(b[j] / se) : null;
            if (double.IsFinite(cv)) maxCv = Math.Max(maxCv, cv); else maxCv = double.PositiveInfinity;
            if (cv > CvWarningPercent)
                warnings.Add($"b{j} com CV de {(double.IsFinite(cv) ? cv.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture) + "%" : "indefinido")}: coeficiente pouco determinado pelos dados.");
        }
        var correlation = new JsonArray();
        for (int j = 0; j < k; j++)
        {
            var line = new JsonArray();
            for (int h = 0; h < k; h++)
            {
                double denominator = Math.Sqrt(inverse[j, j] * inverse[h, h]);
                double r = denominator > 0 ? Math.Clamp(inverse[j, h] / denominator, -1, 1) : double.NaN;
                line.Add(JsonExtensions.Finite(Math.Round(r, 4)));
                if (h > j && double.IsFinite(r))
                {
                    maxCorrelation = Math.Max(maxCorrelation, Math.Abs(r));
                    if (Math.Abs(r) > CorrelationWarning)
                        warnings.Add($"Correlação entre b{j} e b{h} de {r.ToString("0.###", System.Globalization.CultureInfo.CurrentCulture)}: parâmetros quase redundantes.");
                }
            }
            correlation.Add(line);
        }
        result["correlation"] = correlation;
        result["max_abs_correlation"] = JsonExtensions.Finite(Math.Round(maxCorrelation, 4));
        result["max_cv_pct"] = JsonExtensions.Finite(Math.Round(maxCv, 2));
        result["inference_df"] = df;
        result["inference_warnings"] = warnings;
        result["inference_status"] = warnings.Count == 0 ? "OK" : "ALERTA";
    }

    private static bool IsGadaChapmanRichards(RegressionFamily definition)
    {
        if (definition.Parameters != 6 || definition.Predictors != 2) return false;
        string formula = new(definition.Formula.Where(character => !char.IsWhiteSpace(character))
            .Select(char.ToLowerInvariant).ToArray());
        formula = formula.Replace("**", "^", StringComparison.Ordinal);
        return formula == "b0*exp(b3*x2)*(1-exp(-b1*exp(b4*x2)*x1))^(b2*exp(b5*x2))";
    }

    private static JsonObject FitGadaChapmanRichards(ChartPoint[] sourcePoints, RegressionFamily definition,
        int side, string objectiveId, double weightExponent, IReadOnlyList<double[]>? warmStarts)
    {
        var positiveAge = sourcePoints.Where(point => point.X > 0 && double.IsFinite(point.X)
            && double.IsFinite(point.Input(1))).ToArray();
        if (positiveAge.Length == 0)
            return FitCore(sourcePoints, definition, side, objectiveId, weightExponent, warmStarts);

        double x1Scale = Median(positiveAge.Select(point => point.X));
        double x2Center = positiveAge.Average(point => point.Input(1));
        double x2Scale = Math.Sqrt(positiveAge.Average(point => Math.Pow(point.Input(1) - x2Center, 2)));
        bool x2HasVariation = x2Scale > 1e-12 * Math.Max(1, Math.Abs(x2Center));
        if (!double.IsFinite(x1Scale) || x1Scale <= 0) x1Scale = 1;
        if (!double.IsFinite(x2Scale) || x2Scale <= 0) x2Scale = 1;

        var normalizedPoints = positiveAge.Select(point => point with
        {
            X = point.X / x1Scale,
            X2 = (point.Input(1) - x2Center) / x2Scale,
        }).ToArray();
        var internalDefinition = new RegressionFamily(definition.Name,
            "exp(b0+b3*x2)*(1-exp(-exp(b1+b4*x2)*x1))^exp(b2+b5*x2)",
            6, GadaInternalId, 2);
        var normalizedWarmStarts = (warmStarts ?? []).Select(start => ToGadaInternal(start, x1Scale, x2Center, x2Scale))
            .Where(start => start is not null).Select(start => start!).ToArray();
        var fitted = FitCore(normalizedPoints, internalDefinition, side, objectiveId, weightExponent, normalizedWarmStarts);

        double[] ToOriginal(double[] internalParameters)
        {
            var result = new double[internalParameters.Length];
            if (internalParameters.Length < 6) return result;
            result[3] = internalParameters[3] / x2Scale;
            result[0] = Math.Exp(internalParameters[0] - result[3] * x2Center);
            result[4] = internalParameters[4] / x2Scale;
            result[1] = Math.Exp(internalParameters[1] - result[4] * x2Center) / x1Scale;
            result[5] = internalParameters[5] / x2Scale;
            result[2] = Math.Exp(internalParameters[2] - result[5] * x2Center);
            for (int i = 6; i < internalParameters.Length; i++) result[i] = internalParameters[i];
            return result;
        }

        fitted["formula"] = definition.Formula;
        fitted["model"] = definition.Name;
        fitted["model_id"] = definition.Id;
        fitted["source_n"] = sourcePoints.Length;
        fitted["invalid_objective_rows"] = sourcePoints.Length - fitted.N("n");
        fitted["xmin"] = fitted.N("xmin") * x1Scale;
        fitted["xmax"] = fitted.N("xmax") * x1Scale;
        fitted["x2_mean"] = x2Center + fitted.N("x2_mean") * x2Scale;
        fitted["algorithm"] = "GADA Chapman–Richards · LM escalado com jacobiana analítica";
        var internalCoefficients = Enumerable.Range(0, MaximumParameters)
            .Select(index => fitted.N("b" + index)).ToArray();
        var originalCoefficients = ToOriginal(internalCoefficients);
        for (int i = 0; i < 6; i++) fitted["b" + i] = originalCoefficients[i];
        if (fitted["initial_parameters"] is JsonArray initial)
        {
            double[] values = initial.Select(value => JsonExtensions.Number(value)).ToArray();
            var original = ToOriginal(values);
            fitted["initial_parameters"] = new JsonArray(original.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());
        }
        if (!x2HasVariation)
        {
            fitted["converged"] = false;
            fitted["optimizer_converged"] = false;
            fitted["status"] = "X2 sem variação: parâmetros GADA não identificáveis";
            fitted["diagnostic_status"] = "PARÂMETROS NÃO IDENTIFICÁVEIS";
            fitted["termination_reason"] = "X2 sem variação entre observações";
            fitted.Arr("diagnostics").Add("Sem variação em X2, os parâmetros b3, b4 e b5 não podem ser separados de b0, b1 e b2.");
        }
        else if (fitted.B("converged"))
            fitted.Arr("diagnostics").Add("Preditores centrados e escalados; b0, b1 e b2 foram estimados em escala logarítmica para manter assíntota, taxa e forma positivas.");
        return fitted;

        static double Median(IEnumerable<double> values)
        {
            var sorted = values.Order().ToArray();
            if (sorted.Length == 0) return double.NaN;
            int middle = sorted.Length / 2;
            return sorted.Length % 2 == 0 ? (sorted[middle - 1] + sorted[middle]) / 2 : sorted[middle];
        }
    }

    private static double[]? ToGadaInternal(double[] original, double x1Scale, double x2Center, double x2Scale)
    {
        if (original.Length < 6 || original.Take(3).Any(value => !double.IsFinite(value) || value <= 0)
            || original.Skip(3).Take(3).Any(value => !double.IsFinite(value))) return null;
        var result = new double[MaximumParameters];
        result[0] = Math.Log(original[0]) + original[3] * x2Center;
        result[3] = original[3] * x2Scale;
        result[1] = Math.Log(original[1] * x1Scale) + original[4] * x2Center;
        result[4] = original[4] * x2Scale;
        result[2] = Math.Log(original[2]) + original[5] * x2Center;
        result[5] = original[5] * x2Scale;
        return result.All(double.IsFinite) ? result : null;
    }

    private static double[][] GadaStartingPoints(double xmin, double xmax, double ymin, double ymax)
    {
        var starts = new List<double[]>();
        double asymptote = Math.Max(ymax * 1.15, .1);
        foreach (double rate in new[] { .25, .6, 1.2 })
        foreach (double shape in new[] { .6, 1.2, 2.4 })
        {
            var start = new double[MaximumParameters];
            start[0] = Math.Log(asymptote);
            start[1] = Math.Log(rate);
            start[2] = Math.Log(shape);
            starts.Add(start);
        }
        foreach (int parameter in new[] { 3, 4, 5 })
        foreach (double sign in new[] { -1d, 1d })
        {
            var start = new double[MaximumParameters];
            start[0] = Math.Log(asymptote);
            start[1] = Math.Log(.6);
            start[2] = Math.Log(1.2);
            start[parameter] = sign * .5;
            starts.Add(start);
        }
        // A response can increase or decrease across X2. Include simultaneous slopes
        // because GADA's three parameter pairs are coupled in the likelihood surface.
        foreach (double sign in new[] { -1d, 1d })
        {
            var start = new double[MaximumParameters];
            start[0] = Math.Log(asymptote);
            start[1] = Math.Log(.6);
            start[2] = Math.Log(1.2);
            start[3] = sign * .25;
            start[4] = sign * .25;
            start[5] = sign * .25;
            starts.Add(start);
        }
        return starts.ToArray();
    }

    private static JsonObject FitCore(ChartPoint[] sourcePoints, RegressionFamily definition, int side,
        string objectiveId = "ols", double weightExponent = 1, IReadOnlyList<double[]>? warmStarts = null)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        string text = definition.Formula;
        int k = definition.Parameters;
        if (!Objectives.Any(item => item.Id == objectiveId))
            throw new InvalidDataException($"Função objetivo desconhecida: {objectiveId}.");
        double scale = objectiveId == "projection"
            ? sourcePoints.SelectMany(p => new[] { Math.Abs(p.ProjectionY1), Math.Abs(p.ProjectionY2) }).Where(double.IsFinite).DefaultIfEmpty(1).Max()
            : sourcePoints.Select(p => Math.Abs(p.Y)).Where(double.IsFinite).DefaultIfEmpty(1).Max();
        double tolerance = Math.Max(1, scale) * DomainTolerance;
        var points = sourcePoints.Where(point => ObjectiveDomainValid(point, objectiveId, weightExponent, tolerance)).ToArray();
        int model = Array.FindIndex(
            Models,
            m => m.Formula == text.Replace("x1", "x", StringComparison.Ordinal) && m.Parameters == k
        );
        int n = points.Length;
        string objectiveName = Objectives.First(item => item.Id == objectiveId).Name;
        var result = new JsonObject
        {
            ["group"] = sourcePoints[0].Group,
            ["model"] = definition.Name,
            ["model_id"] = definition.Id,
            ["objective_id"] = objectiveId,
            ["objective_name"] = objectiveName,
            ["weight_exponent"] = objectiveId == "wls" ? weightExponent : null,
            ["formula"] = text,
            ["parameters"] = k,
            ["n"] = n,
            ["source_n"] = sourcePoints.Length,
            ["invalid_objective_rows"] = sourcePoints.Length - n,
            ["frontier"] = side,
            ["converged"] = false,
            ["status"] = "Sem convergência",
            ["diagnostic_status"] = "NÃO CONVERGENTE",
            ["algorithm"] = model is >= 0 and <= 2 && objectiveId == "ols" ? "QR polinomial" : "Levenberg–Marquardt escalado",
            ["termination_reason"] = "sem solução válida",
            ["optimizer_converged"] = false,
            ["starts_attempted"] = 0,
            ["iterations"] = 0,
            ["function_evaluations"] = 0,
            ["objective_evaluations"] = 0,
            ["initial_parameters"] = null,
            ["initial_objective"] = null,
            ["objective"] = null,
            ["elapsed_ms"] = 0,
            ["diagnostics"] = new JsonArray(),
        };
        foreach (string key in new[] { "r2", "rmse", "mae", "bias", "aic", "bic", "adj" })
            result[key] = null;
        for (int i = 0; i < k; i++)
            result["b" + i] = 0;
        if (n == 0)
        {
            result["status"] = "Nenhuma observação no domínio da função objetivo";
            result["diagnostic_status"] = "SEM DADOS VÁLIDOS";
            result["termination_reason"] = "domínio da função objetivo";
            timer.Stop();
            result["elapsed_ms"] = timer.ElapsedMilliseconds;
            return result;
        }
        if (n <= k)
        {
            result["status"] = "Observações insuficientes";
            result["diagnostic_status"] = "OBSERVAÇÕES INSUFICIENTES";
            result["termination_reason"] = "n <= parâmetros";
            timer.Stop();
            result["elapsed_ms"] = timer.ElapsedMilliseconds;
            return result;
        }
        double xmin = points.Min(p => p.X),
            xmax = points.Max(p => p.X),
            ymin = points.Min(MetricObserved),
            ymax = points.Max(MetricObserved),
            mean = 0,
            sst = 0;
        for (int i = 0; i < n; i++)
        {
            double d = MetricObserved(points[i]) - mean;
            mean += d / (i + 1);
            sst += d * (MetricObserved(points[i]) - mean);
        }
        result["xmin"] = xmin;
        result["xmax"] = xmax;
        int predictorCount = definition.Predictors;
        result["predictor_count"] = predictorCount;
        for (int i = 1; i < predictorCount; i++)
            result[$"x{i + 1}_mean"] = points.Average(p => p.Input(i));
        if (!(xmax > xmin))
        {
            result["status"] = "X sem variação";
            result["diagnostic_status"] = "PREDITOR SEM VARIAÇÃO";
            result["termination_reason"] = "x1 sem variação";
            timer.Stop();
            result["elapsed_ms"] = timer.ElapsedMilliseconds;
            return result;
        }
        var formula = new Formula(text, FormulaSymbols(k));
        long functionEvaluations = 0,
            objectiveEvaluations = 0,
            iterations = 0;
        double initialObjective = double.PositiveInfinity;
        double[]? initialParameters = null;
        double Predict(double[] b, ChartPoint point)
        {
            functionEvaluations++;
            return formula.Evaluate(s => s switch
            {
                "x" or "x1" or "t" => point.X,
                "x2" => point.Input(1),
                "x3" => point.Input(2),
                _ => b[int.Parse(s.AsSpan(1), System.Globalization.CultureInfo.InvariantCulture)],
            });
        }
        double ProjectionPredict(double[] b, ChartPoint point)
        {
            double initial = Predict(b, point);
            var futurePoint = point with { X = point.ProjectionI2 };
            double future = Predict(b, futurePoint);
            if (!double.IsFinite(initial) || initial <= tolerance || !double.IsFinite(future) || future < 0)
                return double.NaN;
            double predicted = point.ProjectionY1 * future / initial;
            return double.IsFinite(predicted) ? predicted : double.NaN;
        }
        double MetricObserved(ChartPoint point) => objectiveId == "projection" ? point.ProjectionY2 : point.Y;
        double MetricPredict(double[] b, ChartPoint point) => objectiveId == "projection" ? ProjectionPredict(b, point) : Predict(b, point);
        void GadaPredictionGradient(double[] b, ChartPoint point, double[] gradient)
        {
            functionEvaluations++;
            double z = point.Input(1), age = point.X;
            double etaA = b[0] + b[3] * z;
            double etaK = b[1] + b[4] * z;
            double etaM = b[2] + b[5] * z;
            double amplitude = Math.Exp(etaA), rate = Math.Exp(etaK), shape = Math.Exp(etaM);
            double q = rate * age;
            double expNegativeQ = Math.Exp(-q);
            double oneMinus = 1 - expNegativeQ;
            if (!(age > 0) || !(oneMinus > 0) || !double.IsFinite(amplitude)
                || !double.IsFinite(rate) || !double.IsFinite(shape))
            {
                Array.Fill(gradient, double.NaN);
                return;
            }
            double prediction = amplitude * Math.Pow(oneMinus, shape);
            double rateLogDerivative = shape * (double.IsFinite(q) ? q * expNegativeQ : 0) / oneMinus;
            double shapeLogDerivative = shape * Math.Log(oneMinus);
            gradient[0] = prediction;
            gradient[1] = prediction * rateLogDerivative;
            gradient[2] = prediction * shapeLogDerivative;
            gradient[3] = prediction * z;
            gradient[4] = prediction * z * rateLogDerivative;
            gradient[5] = prediction * z * shapeLogDerivative;
        }
        void ObjectiveJacobian(double[] b, ChartPoint point, double[] jacobian, double[] scratch)
        {
            if (definition.Id != GadaInternalId)
            {
                for (int j = 0; j < k; j++)
                {
                    double original = b[j], delta = 1e-5 * Math.Max(1, Math.Abs(original));
                    b[j] = original + delta;
                    double up = ObjectiveResidual(b, point);
                    b[j] = original - delta;
                    double down = ObjectiveResidual(b, point);
                    b[j] = original;
                    jacobian[j] = -(up - down) / (2 * delta);
                }
                return;
            }
            GadaPredictionGradient(b, point, jacobian);
            double predicted = MetricPredict(b, point);
            if (objectiveId == "projection")
            {
                var futurePoint = point with { X = point.ProjectionI2 };
                GadaPredictionGradient(b, futurePoint, scratch);
                double current = Predict(b, point), future = Predict(b, futurePoint);
                double projected = point.ProjectionY1 * future / current;
                for (int j = 0; j < k; j++)
                    jacobian[j] = projected * (scratch[j] / future - jacobian[j] / current);
                return;
            }
            double divisor = objectiveId switch
            {
                "wls" => Math.Sqrt(Math.Pow(point.Y, weightExponent)),
                "relative" => point.Y,
                "log" => predicted,
                _ => 1,
            };
            for (int j = 0; j < k; j++) jacobian[j] /= divisor;
        }
        double ObjectiveResidual(double[] b, ChartPoint point)
        {
            double observed = MetricObserved(point), predicted = MetricPredict(b, point);
            if (!double.IsFinite(predicted)) return double.NaN;
            double residual = observed - predicted;
            return objectiveId switch
            {
                "ols" or "projection" => residual,
                "wls" => residual / Math.Sqrt(Math.Pow(point.Y, weightExponent)),
                "relative" => residual / point.Y,
                "log" when predicted > tolerance => Math.Log(point.Y) - Math.Log(predicted),
                _ => double.NaN,
            };
        }
        double Score(double[] b)
        {
            objectiveEvaluations++;
            double sum = 0;
            foreach (var p in points)
            {
                double residual = ObjectiveResidual(b, p);
                if (!double.IsFinite(residual) || Math.Abs(residual) > 1e150)
                    return double.PositiveInfinity;
                sum += residual * residual;
            }
            return double.IsFinite(sum) ? sum : double.PositiveInfinity;
        }
        double best = double.PositiveInfinity;
        double[] bestB = new double[MaximumParameters];
        bool success = false,
            optimizerConverged = false,
            preservedNestedStart = false;
        bool useGadaQr = definition.Id == GadaInternalId;
        if (model is >= 0 and <= 2 && objectiveId == "ols")
        {
            double center = xmin + (xmax - xmin) / 2,
                span = (xmax - xmin) / 2;
            var q = new double[n, k];
            for (int i = 0; i < n; i++)
            {
                double z = (points[i].X - center) / span,
                    v = 1;
                for (int j = 0; j < k; j++)
                {
                    q[i, j] = v;
                    v *= z;
                }
            }
            var a = new double[k, k];
            var rhs = new double[k];
            var coef = new double[k];
            bool rank = true;
            for (int col = 0; col < k; col++)
            {
                for (int prev = 0; prev < col; prev++)
                {
                    double dot = 0;
                    for (int i = 0; i < n; i++)
                        dot += q[i, prev] * q[i, col];
                    a[prev, col] = dot;
                    for (int i = 0; i < n; i++)
                        q[i, col] -= dot * q[i, prev];
                }
                double norm = 0;
                for (int i = 0; i < n; i++)
                    norm = double.Hypot(norm, q[i, col]);
                if (norm < 1e-12)
                {
                    rank = false;
                    break;
                }
                a[col, col] = norm;
                for (int i = 0; i < n; i++)
                {
                    q[i, col] /= norm;
                    rhs[col] += q[i, col] * points[i].Y;
                }
            }
            if (rank)
            {
                for (int col = k - 1; col >= 0; col--)
                {
                    double v = rhs[col];
                    for (int j = col + 1; j < k; j++)
                        v -= a[col, j] * coef[j];
                    coef[col] = v / a[col, col];
                }
                int[,] binom =
                {
                    { 1, 0, 0, 0 },
                    { 1, 1, 0, 0 },
                    { 1, 2, 1, 0 },
                    { 1, 3, 3, 1 },
                };
                for (int j = 0; j < k; j++)
                for (int h = 0; h <= j; h++)
                    bestB[h] +=
                        coef[j] * binom[j, h] * Math.Pow(-center, j - h) / Math.Pow(span, j);
                best = Score(bestB);
                success = double.IsFinite(best);
                optimizerConverged = success;
                result["termination_reason"] = success ? "solução polinomial por QR" : "decomposição QR inválida";
            }
        }
        else
        {
            foreach (var warm in warmStarts ?? [])
            {
                double candidate = Score(warm);
                if (candidate < initialObjective)
                {
                    initialObjective = candidate;
                    initialParameters = (double[])warm.Clone();
                }
                if (double.IsFinite(candidate) && candidate < best)
                {
                    best = candidate;
                    bestB = (double[])warm.Clone();
                    success = true;
                    preservedNestedStart = true;
                }
            }
            string bestTerminationReason = preservedNestedStart ? "candidato aninhado disponível" : "sem convergência";
            double[][] starts = definition.Id == GadaInternalId
                ? GadaStartingPoints(xmin, xmax, ymin, ymax).Concat(warmStarts ?? []).ToArray()
                : StartingPoints(model, k, xmin, xmax, ymin, ymax, mean, warmStarts);
            result["starts_attempted"] = starts.Length;
            var rankedStarts = definition.Id == GadaInternalId
                ? starts.Select(start => (Start: start, Score: Score(start))).OrderBy(item => item.Score).Take(4).ToArray()
                : starts.Select(start => (Start: start, Score: double.NaN)).ToArray();
            foreach (var candidateStart in rankedStarts)
            {
                var startingPoint = candidateStart.Start;
                double[] b = (double[])startingPoint.Clone();
                double score = double.IsNaN(candidateStart.Score) ? Score(b) : candidateStart.Score,
                    lambda = .001;
                if (score < initialObjective)
                {
                    initialObjective = score;
                    initialParameters = (double[])b.Clone();
                }
                bool converged = false;
                string terminationReason = "limite de iterações";
                for (int iteration = 0; iteration < 100 && double.IsFinite(score); iteration++)
                {
                    iterations++;
                    var columnSquares = new double[k];
                    var gradientNumerator = new double[k];
                    var normal = new double[k, k];
                    var jacobian = new double[k];
                    var scratch = new double[k];
                    bool valid = true;
                    foreach (var p in points)
                    {
                        double res = ObjectiveResidual(b, p);
                        if (!double.IsFinite(res))
                        {
                            valid = false;
                            break;
                        }
                        ObjectiveJacobian(b, p, jacobian, scratch);
                        if (jacobian.Any(value => !double.IsFinite(value))) { valid = false; break; }
                        for (int j = 0; j < k; j++)
                        {
                            columnSquares[j] += jacobian[j] * jacobian[j];
                            gradientNumerator[j] += jacobian[j] * res;
                            for (int h = 0; h < k; h++) normal[j, h] += jacobian[j] * jacobian[h];
                        }
                    }
                    if (!valid)
                    {
                        terminationReason = "jacobiana não finita";
                        break;
                    }
                    var columnScale = new double[k];
                    double gradient = 0;
                    for (int j = 0; j < k; j++)
                    {
                        columnScale[j] = double.IsFinite(columnSquares[j]) && columnSquares[j] > 1e-24
                            ? Math.Sqrt(columnSquares[j]) : 1;
                        gradient = Math.Max(gradient, Math.Abs(gradientNumerator[j] / columnScale[j]));
                    }
                    if (gradient < 1e-8 * Math.Max(1, Math.Sqrt(score)))
                    {
                        converged = true;
                        terminationReason = "tolerância de gradiente escalado";
                        break;
                    }
                    double[] step;
                    double[,]? undampedUpper = null;
                    double[]? undampedRhs = null;
                    if (!useGadaQr)
                    {
                        // Preserve the established optimizer for the other nonlinear families.
                        // The dedicated GADA path below uses QR because its six parameters are
                        // strongly coupled; changing every family at once broke known-curve fits.
                        var a = (double[,])normal.Clone();
                        var rhs = (double[])gradientNumerator.Clone();
                        for (int j = 0; j < k; j++)
                        {
                            rhs[j] /= columnScale[j];
                            for (int h = 0; h < k; h++)
                                a[j, h] /= columnScale[j] * columnScale[h];
                            a[j, j] += lambda;
                        }
                        if (!InventoryMath.Solve(a, rhs, out step))
                        {
                            lambda *= 10;
                            if (lambda > 1e15) { terminationReason = "sistema normal singular ou mal condicionado"; break; }
                            continue;
                        }
                    }
                    else
                    {
                        // Solve the damped GADA subproblem with streaming Givens QR,
                        // avoiding formation of J'J for this ill-conditioned six-parameter curve.
                        var upper = new double[k, k];
                        var transformedRhs = new double[k];
                        void AddQrRow(double[] row, double target)
                        {
                            for (int col = 0; col < k; col++)
                            {
                                double diagonal = upper[col, col], entry = row[col];
                                double radius = double.Hypot(diagonal, entry);
                                if (radius == 0) continue;
                                double cosine = diagonal / radius, sine = entry / radius;
                                upper[col, col] = radius;
                                for (int nextCol = col + 1; nextCol < k; nextCol++)
                                {
                                    double oldUpper = upper[col, nextCol], oldRow = row[nextCol];
                                    upper[col, nextCol] = cosine * oldUpper + sine * oldRow;
                                    row[nextCol] = -sine * oldUpper + cosine * oldRow;
                                }
                                double oldRhs = transformedRhs[col];
                                transformedRhs[col] = cosine * oldRhs + sine * target;
                                target = -sine * oldRhs + cosine * target;
                            }
                        }
                        jacobian = new double[k];
                        scratch = new double[k];
                        foreach (var p in points)
                        {
                            double residual = ObjectiveResidual(b, p);
                            ObjectiveJacobian(b, p, jacobian, scratch);
                            for (int j = 0; j < k; j++) jacobian[j] /= columnScale[j];
                            AddQrRow(jacobian, residual);
                        }
                        undampedUpper = (double[,])upper.Clone();
                        undampedRhs = (double[])transformedRhs.Clone();
                        for (int j = 0; j < k; j++)
                        {
                            var dampingRow = new double[k];
                            dampingRow[j] = Math.Sqrt(lambda);
                            AddQrRow(dampingRow, 0);
                        }
                        step = new double[k];
                        bool solvable = true;
                        for (int col = k - 1; col >= 0; col--)
                        {
                            double diagonal = upper[col, col];
                            if (!double.IsFinite(diagonal) || Math.Abs(diagonal) < 1e-14)
                            {
                                solvable = false;
                                break;
                            }
                            double value = transformedRhs[col];
                            for (int j = col + 1; j < k; j++) value -= upper[col, j] * step[j];
                            step[col] = value / diagonal;
                        }
                        if (!solvable)
                        {
                            lambda *= 10;
                            if (lambda > 1e15) { terminationReason = "jacobiana sem posto numérico suficiente"; break; }
                            continue;
                        }
                    }
                    var trial = (double[])b.Clone();
                    double relative = 0;
                    for (int j = 0; j < k; j++)
                    {
                        double parameterStep = step[j] / columnScale[j];
                        trial[j] += parameterStep;
                        relative = Math.Max(
                            relative,
                            Math.Abs(step[j]) / Math.Max(1, Math.Abs(b[j] * columnScale[j]))
                        );
                    }
                    double next = Score(trial);
                    if (!useGadaQr)
                    {
                        if (next < score)
                        {
                            double improvement = score - next;
                            b = trial;
                            score = next;
                            lambda = Math.Max(lambda * .3, 1e-12);
                            if (relative < 1e-8 || improvement < 1e-12 * Math.Max(1, score))
                            {
                                converged = true;
                                terminationReason = relative < 1e-8 ? "tolerância de passo" : "tolerância de melhoria";
                                break;
                            }
                        }
                        else
                        {
                            lambda *= 10;
                            if (relative < 1e-10)
                            {
                                converged = true;
                                terminationReason = "passo pequeno sem melhoria";
                                break;
                            }
                            if (lambda > 1e15) { terminationReason = "amortecimento máximo"; break; }
                        }
                        continue;
                    }
                    double linearCross = 0, projectedStepNorm = 0;
                    for (int j = 0; j < k; j++)
                    {
                        linearCross += undampedRhs![j] * step[j];
                        double projected = 0;
                        for (int h = j; h < k; h++) projected += undampedUpper![j, h] * step[h];
                        projectedStepNorm += projected * projected;
                    }
                    double predictedReduction = 2 * linearCross - projectedStepNorm;
                    double actualReduction = score - next;
                    double ratio = predictedReduction > 0 ? actualReduction / predictedReduction : double.NegativeInfinity;
                    if (ratio > 0 && double.IsFinite(next))
                    {
                        double improvement = actualReduction;
                        b = trial;
                        score = next;
                        lambda = Math.Max(lambda * Math.Max(1d / 3, 1 - Math.Pow(2 * ratio - 1, 3)), 1e-12);
                        if (relative < 1e-8 || improvement < 1e-12 * Math.Max(1, score))
                        {
                            converged = true;
                            terminationReason = relative < 1e-8 ? "tolerância de passo" : "tolerância de melhoria";
                            break;
                        }
                    }
                    else
                    {
                        lambda *= ratio < 0 ? 4 : 2;
                        if (lambda > 1e15)
                        {
                            terminationReason = "amortecimento máximo";
                            break;
                        }
                    }
                }
                if (converged && score < best)
                {
                    best = score;
                    bestB = b;
                    success = true;
                    optimizerConverged = true;
                    preservedNestedStart = false;
                    bestTerminationReason = terminationReason;
                }
            }
            result["termination_reason"] = optimizerConverged ? bestTerminationReason
                : preservedNestedStart ? "candidato aninhado preservado; refinamento não melhorou o objetivo"
                : bestTerminationReason;
        }
        result["optimizer_converged"] = optimizerConverged;
        result["iterations"] = iterations;
        result["function_evaluations"] = functionEvaluations;
        result["objective_evaluations"] = objectiveEvaluations;
        result["initial_parameters"] = initialParameters == null ? null
            : new JsonArray(initialParameters.Select(value => (JsonNode?)JsonValue.Create(value)).ToArray());
        result["initial_objective"] = double.IsFinite(initialObjective) ? initialObjective : null;
        result["objective"] = double.IsFinite(best) ? best : null;
        result["elapsed_ms"] = timer.ElapsedMilliseconds;
        if (!double.IsFinite(initialObjective) && double.IsFinite(best))
            result["initial_objective"] = best;
        if (success)
        {
            result["converged"] = true;
            result["status"] = optimizerConverged ? "OK" : "Candidato aninhado preservado";
            for (int i = 0; i < k; i++)
                result["b" + i] = bestB[i];
            double originalSse = 0, absoluteError = 0, bias = 0;
            foreach (var point in points)
            {
                double residual = MetricObserved(point) - MetricPredict(bestB, point);
                if (!double.IsFinite(residual)) continue;
                originalSse += residual * residual;
                absoluteError += Math.Abs(residual);
                bias += residual;
            }
            result["rmse"] = Math.Sqrt(originalSse / n);
            result["mae"] = absoluteError / n;
            result["bias"] = bias / n;
            result["r2"] = JsonExtensions.Finite(sst > 0 ? 1 - originalSse / sst : double.NaN);
            result["adj"] = JsonExtensions.Finite(
                sst > 0 ? 1 - originalSse / sst * (n - 1) / (n - k) : double.NaN
            );
            if (objectiveId == "ols")
            {
                double ll = n * Math.Log(Math.Max(originalSse / n, 2.2250738585072014e-308));
                result["aic"] = ll + 2 * k;
                result["bic"] = ll + k * Math.Log(n);
            }
            else
            {
                result["aic"] = null;
                result["bic"] = null;
            }
            double predictedMean = 0,
                predictedSst = 0,
                predictedMin = double.PositiveInfinity,
                predictedMax = double.NegativeInfinity;
            int predictedCount = 0;
            foreach (var point in points)
            {
                double predicted = MetricPredict(bestB, point);
                predictedMin = Math.Min(predictedMin, predicted);
                predictedMax = Math.Max(predictedMax, predicted);
                double delta = predicted - predictedMean;
                predictedMean += delta / ++predictedCount;
                predictedSst += delta * (predicted - predictedMean);
            }
            bool degenerate = sst > 0 && predictedCount > 0
                && Math.Sqrt(predictedSst / predictedCount) <= Math.Sqrt(sst / n) * 1e-6
                && predictedMax - predictedMin <= Math.Sqrt(sst / n) * 1e-5;
            var diagnosticMessages = new JsonArray();
            if (preservedNestedStart)
                diagnosticMessages.Add("Uma solução aninhada válida foi preservada; as tentativas não a melhoraram.");
            if (degenerate)
                diagnosticMessages.Add("As predições são praticamente constantes em relação à variação observada.");
            result["diagnostics"] = diagnosticMessages;
            result["diagnostic_status"] = degenerate ? "SOLUÇÃO DEGENERADA"
                : preservedNestedStart ? "SOLUÇÃO ANINHADA PRESERVADA"
                : optimizerConverged ? "CONVERGENTE" : "CONVERGÊNCIA SUSPEITA";
            if (degenerate)
                result["termination_reason"] = "predições praticamente constantes";
        }
        timer.Stop();
        result["elapsed_ms"] = timer.ElapsedMilliseconds;
        return result;
    }

    private static string[] ReadObjectives(JsonObject chart)
    {
        if (chart["fit_objectives"] is not JsonArray configured) return ["ols"];
        var selected = configured.Select(value => value?.GetValue<string>() ?? "")
            .Where(value => value.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
        if (selected.Length == 0)
            throw new InvalidDataException("Selecione pelo menos uma função objetivo.");
        var known = Objectives.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        if (selected.Any(value => !known.Contains(value)))
            throw new InvalidDataException("Uma das funções objetivo selecionadas não é válida.");
        return selected;
    }

    private static bool ObjectiveDomainValid(ChartPoint point, string objectiveId, double weightExponent, double tolerance)
    {
        if (!double.IsFinite(point.Y) || !double.IsFinite(point.X)
            || (point.InputCount > 1 && !double.IsFinite(point.X2))
            || (point.InputCount > 2 && !double.IsFinite(point.X3))) return false;
        return objectiveId switch
        {
            "ols" => true,
            "wls" => weightExponent == 0 || point.Y > tolerance,
            "relative" => Math.Abs(point.Y) > tolerance,
            "log" => point.Y > tolerance,
            "projection" => point.X > tolerance && point.ProjectionI2 > tolerance
                && point.ProjectionY1 > tolerance && point.ProjectionY2 > tolerance,
            _ => false,
        };
    }

    public static JsonObject ToJson(ChartResult result)
    {
        var output = new JsonObject
        {
            ["chart"] = result.Chart.DeepClone(),
            ["curves"] = new JsonArray(
                result
                    .Curves.Select(line =>
                        (JsonNode?)
                            new JsonArray(
                                line.Select(p => (JsonNode?)new JsonArray(p[0], p[1])).ToArray()
                            )
                    )
                    .ToArray()
            ),
            ["invalid"] = result.Invalid,
            ["filtered"] = result.Filtered,
        };
        if (result.Points.Length <= 30_000)
        {
            output["points"] = new JsonArray(result.Points.Select(point => (JsonNode?)new JsonObject
            {
                ["x"] = point.X,
                ["y"] = point.Y,
                ["row"] = point.Row,
                ["group"] = point.Group,
                ["excluded"] = point.Excluded,
            }).ToArray());
            return output;
        }

        string[] groups = result.Points.Select(point => point.Group).Distinct(StringComparer.Ordinal).ToArray();
        var groupIds = groups.Select((name, id) => (name, id)).ToDictionary(item => item.name, item => item.id, StringComparer.Ordinal);
        var visibleGroups = new HashSet<string>(StringComparer.Ordinal);
        var distinctX = new HashSet<double>();
        int kept = 0;
        byte[] packed = new byte[checked(result.Points.Length * ChartPointView.PackedRecordBytes)];
        for (int index = 0; index < result.Points.Length; index++)
        {
            int offset = index * ChartPointView.PackedRecordBytes;
            var point = result.Points[index];
            BinaryPrimitives.WriteInt32LittleEndian(packed.AsSpan(offset, 4), point.Row);
            BinaryPrimitives.WriteInt64LittleEndian(packed.AsSpan(offset + 4, 8), BitConverter.DoubleToInt64Bits(point.X));
            BinaryPrimitives.WriteInt64LittleEndian(packed.AsSpan(offset + 12, 8), BitConverter.DoubleToInt64Bits(point.Y));
            BinaryPrimitives.WriteInt32LittleEndian(packed.AsSpan(offset + 20, 4), groupIds[point.Group]);
            if (!point.Excluded)
            {
                kept++;
                visibleGroups.Add(point.Group);
                if (distinctX.Count < 2) distinctX.Add(Math.Round(point.X, 10));
            }
        }
        output["point_format"] = ChartPointView.PackedFormat;
        output["point_count"] = result.Points.Length;
        output["point_kept_count"] = kept;
        output["point_distinct_x"] = distinctX.Count;
        output["point_groups"] = new JsonArray(groups.Select(group => (JsonNode?)JsonValue.Create(group)).ToArray());
        output["point_groups_visible"] = new JsonArray(visibleGroups.Order(StringComparer.Ordinal).Select(group => (JsonNode?)JsonValue.Create(group)).ToArray());
        output["point_blob"] = Convert.ToBase64String(packed);
        return output;
    }
}

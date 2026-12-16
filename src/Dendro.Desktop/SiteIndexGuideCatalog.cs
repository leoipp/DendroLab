using System.Data;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using Dendro.Core.Mathematics;

namespace Dendro.Desktop;

internal sealed record SiteIndexGuideValues(string Label, string SourceY, double BaseAgeYears,
    double[] IndexValues, string[] ClassNames, int[] CurveNumbers);

internal static class SiteIndexGuideCatalog
{
    internal static SiteIndexGuideValues[] Load(ProjectSession session)
    {
        var guides = new List<SiteIndexGuideValues>();
        foreach (var chart in session.Meta.Arr("charts").OfType<JsonObject>().Where(chart => chart.B("site_index_overlay")))
        {
            if (chart["site_index_guide"] is not JsonObject saved
                || saved["coefficients"] is not JsonArray coefficientArray)
                continue;
            double chartBaseAge = chart.N("site_index_reference_age", double.NaN);
            double guideBaseAge = saved.N("reference_age", double.NaN)
                / (saved.S("age_unit") == "meses" ? 12 : 1);
            double deviation = chart.N("site_index_deviation_percent", double.NaN);
            if (!double.IsFinite(chartBaseAge) || !double.IsFinite(guideBaseAge)
                || Math.Abs(chartBaseAge - guideBaseAge) > 1e-8 * Math.Max(1, Math.Abs(guideBaseAge))
                || (saved["index_values"] is not JsonArray
                    && (!double.IsFinite(deviation) || deviation <= 0 || deviation > 90)))
                continue;
            double[] coefficients = coefficientArray.Select(value => JsonExtensions.Number(value)).ToArray();
            if (coefficients.Length is < 1 or > 4 || coefficients.Any(value => !double.IsFinite(value)))
                continue;
            double baseY;
            try
            {
                var formula = new Formula(saved.S("formula"), Enumerable.Range(0, coefficients.Length)
                    .Select(index => "b" + index).Concat(["x", "x1", "t"]));
                double age = chartBaseAge * (saved.S("age_unit") == "meses" ? 12 : 1);
                baseY = formula.Evaluate(symbol => symbol switch
                {
                    "x" or "x1" or "t" => age,
                    _ when symbol.Length > 1 && symbol[0] == 'b'
                        && int.TryParse(symbol.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int index)
                        && index >= 0 && index < coefficients.Length => coefficients[index],
                    _ => throw new InvalidDataException($"Símbolo não reconhecido na curva-guia: {symbol}."),
                });
            }
            catch (Exception exception) when (exception is InvalidDataException or ArgumentException or ArithmeticException)
            { continue; }
            if (!double.IsFinite(baseY) || baseY <= 0) continue;

            double[] indices;
            if (saved["index_values"] is JsonArray savedValues)
            {
                indices = savedValues.Select(value => JsonExtensions.Number(value)).ToArray();
                if (indices.Length is < 2 or > 50 || indices.Any(value => !double.IsFinite(value) || value <= 0))
                    continue;
            }
            else
                indices = Enumerable.Range(0, 9).Select(index =>
                {
                    double offset = -deviation + 2 * deviation * index / 8;
                    return baseY * (1 + offset / 100);
                }).ToArray();
            var classes = new string[indices.Length];
            var numbers = Enumerable.Range(1, indices.Length).ToArray();
            for (int index = 0; index < indices.Length; index++)
                classes[index] = ClassName(index, indices.Length);
            string source = Path.GetFileName(chart.S("path"));
            string method = saved.S("curve_method") switch
            {
                "ada_chapman_richards" => "ADA · Chapman–Richards",
                "gada_chapman_richards" => "GADA · Chapman–Richards",
                _ => "anamórfica",
            };
            string anchor = saved.S("site_anchor") == "maximum" ? "IS máximo" : "IS mínimo";
            string rangeLabel = saved.S("curve_mode") == SiteIndexCurveOverlay.CountAndSpacing
                ? $"{indices.Length} sítios · Δ {saved.N("site_spacing"):G5} · {anchor} {saved.N("site_anchor_value"):G5}"
                : $"±{deviation:G4}%";
            string label = $"{saved.S("code")} · {saved.S("source_y")} · {method} · base {chartBaseAge:G6} anos · {rangeLabel}"
                + (source.Length > 0 ? $" · {source}" : "");
            guides.Add(new(label, saved.S("source_y"), chartBaseAge, indices, classes, numbers));
        }
        return guides.ToArray();
    }

    private static string ClassName(int index, int count)
    {
        int classIndex = count == 2 ? (index == 0 ? 0 : 2) : Math.Min(2, index * 3 / count);
        return classIndex switch { 0 => "Inferior", 1 => "Intermediária", _ => "Superior" };
    }

    internal static DataTable ToTable(SiteIndexGuideValues guide)
    {
        var table = new DataTable();
        table.Columns.Add("Classe", typeof(string));
        table.Columns.Add("Curva", typeof(int));
        table.Columns.Add($"IS = {guide.SourceY} na base", typeof(double));
        for (int index = 0; index < guide.IndexValues.Length; index++)
            table.Rows.Add(guide.ClassNames[index], guide.CurveNumbers[index], guide.IndexValues[index]);
        return table;
    }
}

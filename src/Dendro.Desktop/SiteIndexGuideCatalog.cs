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
                || !double.IsFinite(deviation) || deviation <= 0 || deviation > 90)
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

            var indices = new double[9];
            var classes = new string[9];
            var numbers = new int[9];
            for (int index = 0; index < 9; index++)
            {
                double offset = -deviation + 2 * deviation * index / 8;
                indices[index] = baseY * (1 + offset / 100);
                classes[index] = index < 3 ? "Inferior" : index < 6 ? "Intermediária" : "Superior";
                numbers[index] = index + 1;
            }
            string source = Path.GetFileName(chart.S("path"));
            string method = saved.S("curve_method") switch
            {
                "ada_chapman_richards" => "ADA · Chapman–Richards",
                "gada_chapman_richards" => "GADA · Chapman–Richards",
                _ => "anamórfica",
            };
            string label = $"{saved.S("code")} · {saved.S("source_y")} · {method} · base {chartBaseAge:G6} anos · ±{deviation:G4}%"
                + (source.Length > 0 ? $" · {source}" : "");
            guides.Add(new(label, saved.S("source_y"), chartBaseAge, indices, classes, numbers));
        }
        return guides.ToArray();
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

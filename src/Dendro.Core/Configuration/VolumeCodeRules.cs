using System.Text;
using System.Text.Json.Nodes;
using Dendro.Core;

namespace Dendro.Core.Configuration;

/// <summary>Resolves an inventory lot and age to the ID used by the volume catalog.</summary>
public static class VolumeCodeRules
{
    public static JsonObject Defaults() => new()
    {
        ["inicio_prefixo_lote"] = 5,
        ["comprimento_prefixo_lote"] = 2,
        ["posicao_classe_lote"] = 12,
        ["valores_classe_2r"] = "RJKLMNO",
        ["sufixo_2r"] = "2R",
        ["sufixo_padrao"] = "1R",
        ["codigo_geral_idade"] = "> 15 anos",
        ["mapa_prefixos"] = new JsonArray(),
    };

    public static string Resolve(string lot, double age, JsonObject volume)
    {
        var rules = volume.Obj("codigo_modelo");
        ProjectStore.MergeDefaults(rules, Defaults());
        if (age > volume.N("idade_limite_equacao_geral", 15))
            return rules.S("codigo_geral_idade");

        int start = (int)rules.N("inicio_prefixo_lote", 5);
        int length = (int)rules.N("comprimento_prefixo_lote", 2);
        string prefix = lot.Length >= start
            ? lot.Substring(start - 1, Math.Min(length, lot.Length - start + 1)).Trim()
            : "";
        string normalizedPrefix = prefix.ToUpperInvariant();
        var alias = rules.Arr("mapa_prefixos").OfType<JsonObject>()
            .FirstOrDefault(item => string.Equals(item.S("prefixo_lote").Trim(), normalizedPrefix, StringComparison.OrdinalIgnoreCase));
        if (alias != null) prefix = alias.S("prefixo_modelo").Trim();

        int position = (int)rules.N("posicao_classe_lote", 12);
        char marker = lot.Length >= position ? char.ToUpperInvariant(lot[position - 1]) : '\0';
        string twoR = rules.S("valores_classe_2r", "RJKLMNO").ToUpperInvariant();
        string suffix = twoR.Contains(marker)
            ? rules.S("sufixo_2r", "2R")
            : rules.S("sufixo_padrao", "1R");
        return prefix + suffix;
    }

    public static void Validate(JsonObject volume)
    {
        ProjectStore.MergeDefaults(volume.Obj("codigo_modelo"), Defaults());
        var rules = volume.Obj("codigo_modelo");
        static int Position(JsonObject obj, string key, int min, int max)
        {
            double value = obj.N(key, double.NaN);
            if (!double.IsFinite(value) || Math.Floor(value) != value || value < min || value > max)
                throw new InvalidDataException($"Regra de código inválida: {key}.");
            return (int)value;
        }
        Position(rules, "inicio_prefixo_lote", 1, 255);
        Position(rules, "comprimento_prefixo_lote", 1, 31);
        Position(rules, "posicao_classe_lote", 1, 255);
        string twoR = rules.S("valores_classe_2r");
        string suffixTwoR = rules.S("sufixo_2r");
        string suffixDefault = rules.S("sufixo_padrao");
        string generalCode = rules.S("codigo_geral_idade");
        if (twoR.Length is < 1 or > 128 || suffixTwoR.Length is < 1 or > 31 || suffixDefault.Length is < 1 or > 31
            || generalCode.Length is < 1 or > 31 || Encoding.UTF8.GetByteCount(generalCode) > 31)
            throw new InvalidDataException("Informe os valores de classe, sufixos e ID geral dentro dos limites permitidos.");
        if (rules["mapa_prefixos"] is not JsonArray aliases || aliases.Count > 1000)
            throw new InvalidDataException("Mapa de prefixos inválido.");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var alias in aliases)
        {
            string lotPrefix = alias.S("prefixo_lote").Trim();
            string modelPrefix = alias.S("prefixo_modelo").Trim();
            if (alias is not JsonObject || lotPrefix.Length is < 1 or > 31 || modelPrefix.Length > 31 || !seen.Add(lotPrefix))
                throw new InvalidDataException("Cada exceção de prefixo deve ter um prefixo de lote único e um prefixo de modelo.");
        }
    }
}

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Dendro.Core.Mathematics;
using Dendro.Core.Spreadsheets;

namespace Dendro.Core.Processing;

public static class FeaturePreparation
{
    private sealed class RowValueResolver
    {
        private readonly DataTable table;
        private readonly IReadOnlyDictionary<string, int> symbols;
        public RowValueResolver(DataTable table, IReadOnlyDictionary<string, int> symbols)
        {
            this.table = table;
            this.symbols = symbols;
            Resolve = ResolveValue;
        }

        public int Row { get; set; }
        public Func<string, double> Resolve { get; }

        private double ResolveValue(string symbol) => table.Number(Row, symbols[symbol]);
    }

    private sealed class GroupValueResolver(
        DataTable table,
        IReadOnlyDictionary<string, int> symbols,
        IReadOnlyList<int> rows
    ) : IReadOnlyList<Func<string, double>>
    {
        private readonly RowValueResolver rowValues = new(table, symbols);
        public int Count => rows.Count;
        public Func<string, double> this[int index]
        {
            get
            {
                rowValues.Row = rows[index];
                return rowValues.Resolve;
            }
        }

        public IEnumerator<Func<string, double>> GetEnumerator()
        {
            for (int i = 0; i < Count; i++) yield return this[i];
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public static Dictionary<string, int> RegistryIndex(DataTable registry, string key)
    {
        int c = registry.Require(key);
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int r = 1; r < registry.Count; r++)
        {
            string value = registry.Text(r, c);
            if (value.Length > 0 && !index.TryAdd(value, r))
                throw new InvalidDataException(
                    $"Cadastro com chave duplicada: {value}. Revise antes de processar."
                );
        }
        return index;
    }

    public static void Join(DataTable input, DataTable registry, JsonObject config, IReadOnlySet<string>? neededRegistryColumns = null)
    {
        RegistryAgeFallback.Apply(input, registry, config);
        int key = input.Require(config["arquivo_entrada"].S("chave", "Talhão"));
        var index = RegistryIndex(registry, config["cadastro"].S("chave", "Talhão"));
        string plantingName = config.At("cadastro.colunas").S("data_plantio", "Data de Plantio");
        var map = Enumerable.Range(0, registry.Width).Select(c =>
        {
            string name = registry.Text(0, c);
            // The configured registry planting date is authoritative even if the
            // inventory already has a same-named (possibly stale) column.
            return (name == plantingName || input.Column(name) < 0)
                && (neededRegistryColumns == null || neededRegistryColumns.Contains(name))
                ? input.Ensure(name) : -1;
        }).ToArray();
        for (int r = 1; r < input.Count; r++)
        {
            if (!index.TryGetValue(input.Text(r, key), out int rr))
                throw new InvalidDataException(
                    $"Chave não encontrada no cadastro: {input.Text(r, key)}."
                );
            for (int c = 0; c < map.Length; c++)
                if (map[c] >= 0)
                    input.Set(r, map[c], registry.Value(rr, c));
        }
    }

    public static void Prepare(DataTable t, DataTable registry, JsonObject cfg, IReadOnlySet<string>? modelFeatures = null)
    {
        var identification = new InventoryIdentity(t, cfg);
        var cols = cfg["arquivo_entrada"]?["colunas"];
        var cc = cfg["cadastro"]?["colunas"];
        var h = cfg["ajuste_altura"]!;
        var stats = h["estatisticas_parcela"] as JsonArray ?? [];
        var customVariables = h["variaveis_customizadas"] as JsonArray ?? [];
        HashSet<string>? neededRegistryColumns = modelFeatures == null ? null : new(modelFeatures, StringComparer.Ordinal);
        if (neededRegistryColumns != null)
        {
            neededRegistryColumns.Add(cc.S("data_plantio", "Data de Plantio"));
            foreach (var entry in stats.OfType<JsonObject>())
                if (entry.S("coluna").Length > 0) neededRegistryColumns.Add(entry.S("coluna"));
            foreach (var variable in customVariables.OfType<JsonObject>())
            {
                if (variable.S("fonte") == "cadastro")
                    neededRegistryColumns.Add(variable.S("coluna", variable.S("nome")));
                if (variable.S("tipo").StartsWith("data_diff_", StringComparison.Ordinal))
                    neededRegistryColumns.Add(cc.S(variable.S("col_data2")));
            }
            string[] generated = stats.OfType<JsonObject>().Select(entry => entry.S("nome"))
                .Concat(customVariables.OfType<JsonObject>().Select(entry => entry.S("nome")))
                .Where(name => name.Length > 0).ToArray();
            string[] availableSymbols = t.Rows[0].Select(value => value?.ToString() ?? "")
                .Concat(registry.Rows[0].Select(value => value?.ToString() ?? ""))
                .Concat(generated).Distinct(StringComparer.Ordinal).ToArray();
            foreach (var entry in stats.OfType<JsonObject>().Concat(customVariables.OfType<JsonObject>()))
            {
                string expression = entry.S("formula");
                if (expression.Length == 0) continue;
                var textSource = Regex.Match(expression, @"^\s*(?:np\.where\(np\.isin\()?([^\[\]]+)\[\d+:\d+\]");
                if (textSource.Success)
                {
                    string column = textSource.Groups[1].Value.Trim();
                    if (registry.Column(column) >= 0) neededRegistryColumns.Add(column);
                    continue;
                }
                foreach (string dependency in new Formula(expression, availableSymbols).Dependencies)
                    if (registry.Column(dependency) >= 0) neededRegistryColumns.Add(dependency);
            }
        }
        Join(t, registry, cfg, neededRegistryColumns);
        int dc = t.Require(cols.S("data_medicao", "Data")),
            pc = t.Require(cc.S("data_plantio", "Data de Plantio")),
            age = t.Ensure("Idade_anos"),
            year = t.Ensure("Ano_Medicao");
        for (int r = 1; r < t.Count; r++)
        {
            string measuredText = t.Text(r, dc), plantedText = t.Text(r, pc);
            double measured = InventoryMath.Date(measuredText), planted = InventoryMath.Date(plantedText);
            if (!double.IsFinite(measured) || !double.IsFinite(planted))
                throw new InvalidDataException($"Linha {r + 1}: data de plantio ou medição inválida. Informe datas completas nas colunas '{t.Text(0, pc)}' e '{t.Text(0, dc)}'.");
            if (planted > measured)
                throw new InvalidDataException($"Linha {r + 1}: data de plantio posterior à data de medição.");
            t.Set(r, age, Math.Floor(measured - planted) / 365.25);
            t.Set(r, year, (double)InventoryMath.Year(measured));
        }
        int stand = t.Require(cols.S("talhao", "Talhão")),
            plot = t.Require(cols.S("parcela", "Parcela"));
        string statisticsPeriod = h.S("periodo_estatisticas", "ANO_MEDICAO");
        if (statisticsPeriod is not ("ANO_MEDICAO" or "DATA_MEDICAO"))
            throw new InvalidDataException("Período das estatísticas da RNA inválido. Escolha ano ou data de medição.");
        Dictionary<string, List<int>>? groups = null;
        IEnumerable<List<int>> GetGroups()
        {
            if (groups == null)
            {
                groups = new Dictionary<string, List<int>>(StringComparer.Ordinal);
                for (int row = 1; row < t.Count; row++)
                {
                    int measurementYear = (int)t.Number(row, year);
                    string key = statisticsPeriod == "ANO_MEDICAO"
                        ? identification.PlotYearKey(row, measurementYear)
                        : identification.PlotKey(row);
                    if (!groups.TryGetValue(key, out var rows)) groups.Add(key, rows = []);
                    rows.Add(row);
                }
            }
            return groups.Values;
        }
        foreach (var entry in stats)
        {
            if (entry.S("formula").Length > 0)
                continue;
            string name = entry.S("nome");
            int from = t.Require(entry.S("coluna")),
                dest = t.Ensure(name);
            Guard(dest, name);
            foreach (var group in GetGroups())
            {
                double value = InventoryMath.Aggregate(
                    group.Select(r => t.Number(r, from)).Where(x => Filter(x, entry.S("filtro"))),
                    entry.S("funcao")
                );
                foreach (int r in group)
                    t.Set(r, dest, value);
            }
        }
        foreach (
            var entry in stats
                .Where(s => s.S("formula").Length > 0)
                .Concat(h["variaveis_customizadas"] as JsonArray ?? [])
        )
        {
            string name = entry.S("nome"),
                expression = entry.S("formula"),
                type = entry.S("tipo");
            int existing = t.Column(name),
                dest = t.Ensure(name);
            Guard(dest, name);
            if (type.StartsWith("data_diff_", StringComparison.Ordinal) && existing >= 0)
                continue;
            if (entry.S("fonte") == "cadastro")
            {
                int source = t.Require(entry.S("coluna", name));
                for (int r = 1; r < t.Count; r++)
                    t.Set(r, dest, t.Value(r, source));
                continue;
            }
            if (type.StartsWith("data_diff_", StringComparison.Ordinal))
            {
                double divisor = type switch
                {
                    "data_diff_anos" => 365.25,
                    "data_diff_meses" => 30.4375,
                    "data_diff_dias" => 1,
                    _ => throw new InvalidDataException($"Datas inválidas para {name}."),
                };
                int a = t.Require(cols.S(entry.S("col_data1"))),
                    b = t.Require(cc.S(entry.S("col_data2")));
                for (int r = 1; r < t.Count; r++)
                {
                    double firstDate = InventoryMath.Date(t.Text(r, a));
                    double secondDate = InventoryMath.Date(t.Text(r, b));
                    if (!double.IsFinite(firstDate) || !double.IsFinite(secondDate))
                        throw new InvalidDataException($"Linha {r + 1}: data inválida para calcular '{name}'. Informe datas completas nas colunas '{t.Text(0, a)}' e '{t.Text(0, b)}'.");
                    t.Set(r, dest, Math.Floor(firstDate - secondDate) / divisor);
                }
                continue;
            }
            if (TryString(expression, t, 1, out _))
            {
                for (int r = 1; r < t.Count; r++)
                {
                    if (!TryString(expression, t, r, out string value))
                        throw new InvalidDataException($"Fórmula de texto inválida: {name}.");
                    t.Set(r, dest, value);
                }
                continue;
            }
            var symbols = Enumerable
                .Range(0, t.Width)
                .Where(c => c != dest)
                .ToDictionary(c => t.Text(0, c), c => c, StringComparer.Ordinal);
            var formula = new Formula(expression, symbols.Keys);
            if (!formula.UsesGroupRows)
            {
                var rowValues = new RowValueResolver(t, symbols);
                for (int r = 1; r < t.Count; r++)
                {
                    rowValues.Row = r;
                    t.Set(r, dest, formula.Evaluate(rowValues.Resolve));
                }
                continue;
            }
            foreach (var group in GetGroups())
            {
                var rows = new GroupValueResolver(t, symbols, group);
                var rowValues = new RowValueResolver(t, symbols);
                foreach (int r in group)
                {
                    rowValues.Row = r;
                    t.Set(r, dest, formula.Evaluate(rowValues.Resolve, rows));
                }
            }
        }
        void Guard(int dest, string name)
        {
            if (dest == stand || dest == plot || dest == year)
                throw new InvalidDataException(
                    $"A variável {name} não pode substituir uma chave de agrupamento."
                );
        }
    }

    public static bool Filter(double value, string text)
    {
        if (text.Length == 0)
            return true;
        var match = Regex.Match(
            text,
            @"^\s*(>=|<=|==|!=|>|<)\s*([+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?)\s*$"
        );
        if (!match.Success)
            throw new InvalidDataException($"Filtro inválido: {text}.");
        double rhs = double.Parse(
            match.Groups[2].Value,
            System.Globalization.CultureInfo.InvariantCulture
        );
        return match.Groups[1].Value switch
        {
            ">=" => value >= rhs,
            "<=" => value <= rhs,
            "==" => value == rhs,
            "!=" => value != rhs,
            ">" => value > rhs,
            _ => value < rhs,
        };
    }

    private static bool TryString(string text, DataTable table, int row, out string value)
    {
        value = "";
        string slice = text;
        bool where = text.StartsWith("np.where(np.isin(", StringComparison.Ordinal);
        if (where)
            slice = text[17..];
        var m = Regex.Match(slice, @"^([^\[]+)\[(\d+):(\d+)\]");
        if (!m.Success)
            return false;
        int c = table.Column(m.Groups[1].Value.Trim());
        if (c < 0)
            return false;
        var chars = table.Text(row, c).EnumerateRunes().ToArray();
        int start = int.Parse(m.Groups[2].Value),
            end = int.Parse(m.Groups[3].Value);
        if (end < start || end > 10000)
            return false;
        value = string.Concat(chars.Skip(start).Take(end - start).Select(r => r.ToString()));
        string tail = slice[m.Length..].Trim();
        if (!where)
            return tail.Length == 0;
        var condition = Regex.Match(
            tail,
            "^,\\s*\\[(.*?)\\]\\s*\\)\\s*,\\s*(['\"])(.*?)\\2\\s*,\\s*(['\"])(.*?)\\4\\s*\\)\\s*$"
        );
        if (!condition.Success)
            return false;
        string chosen = value;
        bool found = Regex
            .Matches(condition.Groups[1].Value, "(['\"])(.*?)\\1")
            .Any(x => x.Groups[2].Value == chosen);
        value = condition.Groups[found ? 3 : 5].Value;
        return true;
    }
}

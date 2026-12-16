using System.Text.Json.Nodes;

namespace Dendro.Core.Configuration;

public static class ProjectModels
{
    public static JsonObject Metadata(JsonObject? project)
    {
        var growth = new JsonArray(
            ModelDefinition
                .Growth.Select(g =>
                    (JsonNode?)
                        new JsonObject
                        {
                            ["id"] = g.Id,
                            ["name"] = g.Name,
                            ["formula"] = g.Formula,
                            ["unit"] = "meses",
                        }
                )
                .ToArray()
        );
        foreach (var d in project?["curvas_crescimento"]?["modelos"] as JsonArray ?? [])
            growth.Add(
                new JsonObject
                {
                    ["id"] = d.S("id"),
                    ["name"] = d.S("nome"),
                    ["formula"] = d.S("formula"),
                    ["unit"] = d.S("unidade_idade", "meses"),
                }
            );
        return new()
        {
            ["fields"] = ProjectStore.Fields,
            ["growth"] = growth,
            ["models"] = new JsonArray(
                (project == null
                    ? Regression.RegressionEngine.Models.Select(m => (m, predictors: 1))
                    : Enumerable.Range(1, 3).SelectMany(predictors =>
                        RegressionCatalog.Families(project, predictors)
                            .Select(m => (m, predictors))))
                    .Select(item => (JsonNode?)new JsonObject
                    {
                        ["name"] = item.m.Name,
                        ["formula"] = item.m.Formula,
                        ["parameters"] = item.m.Parameters,
                        ["id"] = item.m.Id,
                        ["predictors"] = item.predictors,
                    })
                    .ToArray()
            ),
        };
    }

    public static void SetVolume(
        JsonObject project,
        int index,
        string id,
        double b0,
        double b1,
        double b2,
        string name,
        string formula,
        JsonNode? inputs,
        string? volumeType = null,
        string? outputMode = null,
        JsonObject? additionalCoefficients = null
    )
    {
        var models = project.Obj("volume").Arr("equacoes");
        Index(models, index, true);
        string type = volumeType ?? (index >= 0 ? models[index].S("tipo_volume", "VTCC") : "VTCC");
        if (type is not ("VTCC" or "VCCC" or "VCSC" or "VTSC"))
            throw new InvalidDataException("Tipo de volume inválido. Use VTCC, VCCC, VCSC ou VTSC.");
        string mode = outputMode ?? (index >= 0
            ? models[index].S("modo_saida", type == "VCCC" ? "razao" : "direto")
            : type == "VCCC" ? "razao" : "direto");
        if (mode is not ("direto" or "razao") || mode == "razao" && type == "VTCC")
            throw new InvalidDataException("VTCC deve ser direto; os demais tipos podem ser diretos ou razão do volume anterior.");
        bool vigente = index < 0 || models[index].B("vigente", true);
        var model = index >= 0 ? models[index]!.DeepClone().AsObject() : new JsonObject();
        model["codigo"] = id;
        model["tipo_volume"] = type;
        model["modo_saida"] = mode;
        model["vigente"] = vigente;
        model["b0"] = b0;
        model["b1"] = b1;
        model["b2"] = b2;
        foreach (string coefficient in ModelDefinition.Coefficients.Skip(3)) model.Remove(coefficient);
        if (additionalCoefficients != null)
            foreach (var pair in additionalCoefficients)
                if (ModelDefinition.Coefficients.Skip(3).Contains(pair.Key, StringComparer.Ordinal) && pair.Value != null)
                    model[pair.Key] = pair.Value.DeepClone();
        if (formula.Length > 0)
        {
            model["formula"] = formula;
            model["modelo_nome"] = name;
            model["entradas"] = inputs?.DeepClone();
            if (model["entradas"] is JsonArray a)
                foreach (var input in a)
                    input?.AsObject().Remove("agregacao");
        }
        ProjectStore.ValidateCoefficients(model);
        ModelDefinition.Validate(model, false);
        if (vigente)
            foreach (var other in models.Where((_, i) => i != index))
                if (other.S("codigo") == id && other.S("tipo_volume", "VTCC") == type)
                    other!["vigente"] = false;
        if (index < 0)
            models.Add(model);
        else
            models[index] = model;
    }

    public static void SetGrowth(JsonObject project, JsonObject request)
    {
        int index = (int)request.N("index", -1);
        var section = project.Obj("curvas_crescimento");
        var models = section.Arr("equacoes");
        Index(models, index, true);
        if (request["definition"] is JsonObject definition)
        {
            string id = definition.S("id");
            if (id.Length is < 1 or > 63 || ModelDefinition.Growth.Any(g => g.Id == id))
                throw new InvalidDataException(
                    "Use outro ID; este identifica um modelo predefinido."
                );
            var d = new JsonObject
            {
                ["id"] = id,
                ["nome"] = definition.S("name"),
                ["formula"] = definition.S("formula"),
                ["unidade_idade"] = definition.S("unit"),
                ["entradas"] = definition["inputs"]?.DeepClone(),
            };
            ModelDefinition.Validate(d, true);
            var definitions = section.Arr("modelos");
            int found = definitions.ToList().FindIndex(v => v.S("id") == id);
            if (found < 0)
                definitions.Add(d);
            else
                definitions[found] = d;
        }
        string code = request.S("id"),
            family = request.S("model");
        var builtin = ModelDefinition.Growth.FirstOrDefault(g => g.Id == family);
        var custom = (section["modelos"] as JsonArray ?? []).FirstOrDefault(d =>
            d.S("id") == family
        );
        if (builtin is null && custom is null)
            throw new InvalidDataException(
                "Cadastre a definição do modelo antes de salvar seus coeficientes."
            );
        var row = new JsonObject
        {
            ["codigo"] = code,
            ["modelo"] = family,
            ["ano"] = request.N("year"),
            ["b0"] = request.N("b0"),
            ["b1"] = request.N("b1"),
            ["b2"] = request.N("b2"),
            ["vigente"] = request.B("current"),
            ["formula"] = builtin?.Formula ?? custom.S("formula"),
            ["modelo_nome"] = builtin?.Name ?? custom.S("nome"),
            ["unidade_idade"] = custom.S("unidade_idade", "meses"),
        };
        var coefficients = request["coefficients"] as JsonObject;
        if (coefficients is not null)
        {
            foreach (string coefficient in ModelDefinition.Coefficients.Skip(3))
                if (coefficients[coefficient] is { } value)
                    row[coefficient] = value.DeepClone();
        }
        else if (request["b3"] is not null)
        {
            // Keep compatibility with callers that still send the original single extra beta.
            row["b3"] = request["b3"]!.DeepClone();
        }
        else if (index >= 0 && models[index].S("modelo") == family)
        {
            foreach (string coefficient in ModelDefinition.Coefficients.Skip(3))
                if (models[index]?[coefficient] is { } value)
                    row[coefficient] = value.DeepClone();
        }
        if (custom?["entradas"] is not null)
            row["entradas"] = custom["entradas"]!.DeepClone();
        if (request["fixed_inputs"] is JsonObject fixedInputs)
            row["fixed_inputs"] = fixedInputs.DeepClone();
        if (index >= 0 && models[index].S("modelo") == family)
            foreach (string key in new[] { "formula", "modelo_nome", "unidade_idade", "entradas", "fixed_inputs", "fixed_input_references" })
                if (request[key] is null && models[index]![key] is { } old)
                    row[key] = old.DeepClone();
        if (request["inputs"] is not null)
        {
            row["modelo_nome"] = request.S("name");
            row["formula"] = request.S("formula");
            row["entradas"] = request["inputs"]!.DeepClone();
        }
        if (request["fixed_input_references"] is JsonObject references)
            row["fixed_input_references"] = references.DeepClone();
        if (
            models
                .Where((_, i) => i != index)
                .Any(e =>
                    e.S("codigo") == code && e.S("modelo") == family && e.N("ano") == row.N("ano")
                )
        )
            throw new InvalidDataException(
                "Já existe uma versão desse ID, modelo e ano. Edite-a ou use outro ano/modelo."
            );
        ProjectStore.ValidateCoefficients(row);
        ModelDefinition.Validate(row, true);
        if (index < 0)
            models.Add(row);
        else
            models[index] = row;
        if (row.B("vigente"))
            foreach (var other in models)
                if (!ReferenceEquals(other, row) && other.S("codigo") == code)
                    other!["vigente"] = false;
        ProjectStore.Validate(project);
    }

    public static void Activate(JsonObject project, int index)
    {
        ActivateMany(project, [index]);
    }

    public static void ActivateMany(JsonObject project, IEnumerable<int> indices)
    {
        var models = project.Obj("curvas_crescimento").Arr("equacoes");
        int[] selected = indices.Distinct().ToArray();
        if (selected.Length == 0) throw new InvalidDataException("Selecione ao menos uma versão para torná-la vigente.");
        foreach (int index in selected) Index(models, index);
        string[] ids = selected.Select(index => models[index].S("codigo")).ToArray();
        if (ids.Distinct(StringComparer.Ordinal).Count() != selected.Length)
            throw new InvalidDataException("Selecione no máximo uma versão de cada ID para ativar várias versões ao mesmo tempo.");
        var selectedById = selected.Select(index => (Id: models[index].S("codigo"), Index: index))
            .ToDictionary(pair => pair.Id, pair => pair.Index, StringComparer.Ordinal);
        for (int index = 0; index < models.Count; index++)
        {
            var model = models[index];
            if (model is JsonObject row && selectedById.TryGetValue(row.S("codigo"), out int selectedIndex))
                row["vigente"] = index == selectedIndex;
        }
    }

    public static void DeactivateMany(JsonObject project, IEnumerable<int> indices)
    {
        var models = project.Obj("curvas_crescimento").Arr("equacoes");
        int[] selected = indices.Distinct().ToArray();
        if (selected.Length == 0)
            throw new InvalidDataException("Selecione ao menos uma versão para desabilitar.");
        foreach (int index in selected)
        {
            Index(models, index);
            if (models[index] is not JsonObject row)
                throw new InvalidDataException("Uma das versões selecionadas não está disponível no catálogo.");
            row["vigente"] = false;
        }
    }

    public static void Remove(JsonObject project, int index, bool growth)
    {
        var models = project.Obj(growth ? "curvas_crescimento" : "volume").Arr("equacoes");
        Index(models, index);
        models.RemoveAt(index);
    }

    public static void SetVolumeVigency(JsonObject project, IEnumerable<int> indices, bool current)
    {
        var models = project.Obj("volume").Arr("equacoes");
        int[] selected = indices.Distinct().ToArray();
        if (selected.Length == 0)
            throw new InvalidDataException("Selecione os modelos volumétricos que deseja alterar.");
        foreach (int index in selected)
            Index(models, index);
        if (current && selected
            .Select(index => (models[index].S("codigo"), models[index].S("tipo_volume", "VTCC")))
            .Distinct()
            .Count() != selected.Length)
            throw new InvalidDataException("Selecione apenas uma versão por ID e tipo de volume para torná-las vigentes.");
        foreach (int index in selected)
        {
            var selectedModel = models[index]!;
            selectedModel["vigente"] = current;
            if (!current) continue;
            foreach (var other in models.Where((_, i) => i != index))
                if (other.S("codigo") == selectedModel.S("codigo")
                    && other.S("tipo_volume", "VTCC") == selectedModel.S("tipo_volume", "VTCC"))
                    other!["vigente"] = false;
        }
    }

    public static string[] RemoveFile(JsonObject project, int index)
    {
        var meta = project.Obj("_dendro");
        var files = meta.Arr("files");
        Index(files, index);
        static string Key(string path) => path.Replace('/', '\\');
        string selectedPath = Key(files[index].Display());
        var removed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { selectedPath };
        var children = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (string key in new[] { "derived_tables", "processing_results", "sampling_results" })
            foreach (var edge in (meta[key] as JsonArray ?? []).OfType<JsonObject>())
            {
                string parent = Key(edge.S("source_path")), child = Key(edge.S("path"));
                if (parent.Length == 0 || child.Length == 0) continue;
                if (!children.TryGetValue(parent, out var targets)) children[parent] = targets = [];
                targets.Add(child);
            }
        // Traverse before removing links, so every generation remains discoverable.
        // The visited set also protects against cyclic or duplicated project metadata.
        var pending = new Queue<string>(removed);
        while (pending.TryDequeue(out string? parent))
            if (children.TryGetValue(parent, out var targets))
                foreach (string child in targets)
                    if (removed.Add(child)) pending.Enqueue(child);
        bool Contains(string? path) => !string.IsNullOrEmpty(path) && removed.Contains(Key(path));
        for (int i = files.Count - 1; i >= 0; i--)
            if (Contains(files[i].Display())) files.RemoveAt(i);
        foreach (
            string key in new[] { "file_options", "charts", "derived_tables", "content_names", "processing_results", "sampling_results", "analyses", "taper_fits" }
        )
        {
            var array = meta[key] as JsonArray;
            if (array is null)
                continue;
            for (int i = array.Count - 1; i >= 0; i--)
                if (
                    Contains(array[i].S("path"))
                    || (key == "derived_tables" || key == "processing_results" || key == "sampling_results")
                        && Contains(array[i].S("source_path"))
                    || key == "analyses" && (Contains(array[i]?["definition"].S("path"))
                        || Contains(array[i]?["definition"]?["chart"].S("path")))
                )
                    array.RemoveAt(i);
        }
        if (meta["gis_layer_visibility"] is JsonObject visibility)
            foreach (string path in visibility.Select(entry => entry.Key).Where(Contains).ToArray()) visibility.Remove(path);
        if (meta["batch_inputs"] is JsonArray selected)
            for (int i = selected.Count - 1; i >= 0; i--)
                if (Contains(selected[i].Display())) selected.RemoveAt(i);
        foreach (string key in new[] { "input", "output" })
            if (Contains(meta.S(key))) meta[key] = "";
        return removed.ToArray();
    }

    private static void Index(JsonArray array, int index, bool append = false)
    {
        if (index < (append ? -1 : 0) || index >= array.Count)
            throw new InvalidDataException("Selecione um item válido.");
    }
}

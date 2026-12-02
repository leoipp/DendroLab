using System.Buffers.Binary;
using System.IO;

namespace Dendro.Core.NeuralNetworks;

/// <summary>Data-only loader for joblib RandomForestRegressor artifacts and sklearn tree inference.</summary>
public sealed class SklearnRandomForestModel
{
    private sealed record Tree(int[] Left, int[] Right, int[] Feature, double[] Threshold, double[] Value);

    private readonly Tree[] trees;
    public string[] FeatureNames { get; }
    public IReadOnlyDictionary<string, string[]> OheCategories { get; }
    public int TreeCount => trees.Length;

    private SklearnRandomForestModel(string[] featureNames, Tree[] trees, IReadOnlyDictionary<string, string[]> oheCategories)
    {
        FeatureNames = featureNames;
        this.trees = trees;
        OheCategories = oheCategories;
    }

    public static SklearnRandomForestModel Load(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists) throw new FileNotFoundException("Modelo Random Forest não encontrado.", path);
        if (file.Length is < 2 or > 512L * 1024 * 1024)
            throw new InvalidDataException("O modelo joblib está vazio ou excede o limite de 512 MB.");
        var root = PickleData.ReadJoblib(File.ReadAllBytes(file.FullName));
        if (root.Kind != 5) throw new InvalidDataException("O joblib deve conter o dicionário exportado pelo treinamento do Mestrado.");
        var model = root.Get("model");
        if (model?.ClassName != "RandomForestRegressor")
            throw new InvalidDataException("O artefato não contém um sklearn RandomForestRegressor compatível.");
        var features = root.Get("feature_names")?.Strings()
            ?? throw new InvalidDataException("O modelo não contém a ordem original das features.");
        int modelFeatures = ReadInt(model.Get("n_features_in_"), "n_features_in_");
        if (features.Length == 0 || features.Length != modelFeatures || features.Distinct(StringComparer.Ordinal).Count() != features.Length)
            throw new InvalidDataException("A lista de features do modelo está ausente, duplicada ou incompatível com as árvores.");
        var oheCategories = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var categories = root.Get("ohe_categories");
        if (categories?.Kind == 5)
        {
            for (int i = 0; i + 1 < categories.Items.Count; i += 2)
            {
                if (categories.Items[i].Kind != 2 || categories.Items[i + 1].Kind != 4) continue;
                oheCategories[categories.Items[i].Text] = categories.Items[i + 1].Strings();
            }
        }
        var estimators = model.Get("estimators_");
        if (estimators?.Kind != 4 || estimators.Items.Count is < 1 or > 10000)
            throw new InvalidDataException("O Random Forest não contém uma quantidade suportada de árvores.");
        var trees = estimators.Items.Select((estimator, index) => ReadTree(estimator, index)).ToArray();
        return new(features, trees, oheCategories);
    }

    public (double Mean, double StandardDeviation) Predict(double[] features)
    {
        if (features.Length != FeatureNames.Length || features.Any(value => !double.IsFinite(value)))
            throw new ArgumentException("O vetor de predição deve ter uma observação finita para cada feature do modelo.", nameof(features));
        double sum = 0, squares = 0;
        foreach (var tree in trees)
        {
            double prediction = PredictTree(tree, features);
            if (!double.IsFinite(prediction)) throw new InvalidDataException("Uma árvore produziu uma predição não finita.");
            sum += prediction;
            squares += prediction * prediction;
        }
        double mean = sum / trees.Length;
        double variance = Math.Max(0, squares / trees.Length - mean * mean);
        return (mean, Math.Sqrt(variance));
    }

    private static Tree ReadTree(PickleValue estimator, int index)
    {
        if (estimator.ClassName != "DecisionTreeRegressor")
            throw new InvalidDataException($"O estimador {index + 1} não é uma árvore de regressão sklearn.");
        var state = estimator.Get("tree_");
        if (state?.Get("node_count") is null)
            throw new InvalidDataException($"A árvore {index + 1} não contém sua estrutura sklearn.");
        int count = ReadInt(state.Get("node_count"), "node_count");
        if (count is < 1 or > 10_000_000)
            throw new InvalidDataException($"A árvore {index + 1} excede o limite de nós.");
        var nodes = state.Get("nodes");
        var values = state.Get("values");
        if (nodes?.Kind != 10 || values?.Kind != 10 || nodes.ArrayItemSize is not (56 or 64)
            || nodes.ArrayShape.Length != 1 || nodes.ArrayShape[0] != count
            || values.ArrayShape.Length != 3 || values.ArrayShape[0] != count
            || values.ArrayShape[1] != 1 || values.ArrayShape[2] != 1
            || values.ArrayItemSize != sizeof(double) || nodes.ArrayBytes.Length != checked(count * nodes.ArrayItemSize)
            || values.ArrayBytes.Length != checked(count * sizeof(double)))
            throw new InvalidDataException($"O formato de nós ou valores da árvore {index + 1} não é compatível com sklearn.");
        if (nodes.ArrayDtype != "V" + nodes.ArrayItemSize || values.ArrayDtype.TrimStart('<', '>', '=', '|') != "f8")
            throw new InvalidDataException($"Os tipos numéricos da árvore {index + 1} não são compatíveis.");

        int[] left = new int[count], right = new int[count], feature = new int[count];
        double[] threshold = new double[count], value = new double[count];
        int stride = nodes.ArrayItemSize;
        for (int node = 0; node < count; node++)
        {
            int offset = node * stride;
            left[node] = checked((int)BinaryPrimitives.ReadInt64LittleEndian(nodes.ArrayBytes.AsSpan(offset, 8)));
            right[node] = checked((int)BinaryPrimitives.ReadInt64LittleEndian(nodes.ArrayBytes.AsSpan(offset + 8, 8)));
            feature[node] = checked((int)BinaryPrimitives.ReadInt64LittleEndian(nodes.ArrayBytes.AsSpan(offset + 16, 8)));
            threshold[node] = BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(nodes.ArrayBytes.AsSpan(offset + 24, 8)));
            value[node] = BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(values.ArrayBytes.AsSpan(node * 8, 8)));
            if (feature[node] >= 0 && (left[node] < 0 || left[node] >= count || right[node] < 0 || right[node] >= count
                || !double.IsFinite(threshold[node])))
                throw new InvalidDataException($"A árvore {index + 1} contém um nó de divisão inválido.");
            if (!double.IsFinite(value[node])) throw new InvalidDataException($"A árvore {index + 1} contém valor não finito.");
        }
        return new(left, right, feature, threshold, value);
    }

    private static double PredictTree(Tree tree, double[] features)
    {
        int node = 0, steps = 0;
        while (tree.Feature[node] >= 0)
        {
            int feature = tree.Feature[node];
            if (feature >= features.Length || ++steps > tree.Left.Length)
                throw new InvalidDataException("Árvore inválida: índice de feature ou ciclo de nós.");
            // sklearn's tree predictor validates inputs as float32 (DTYPE), even
            // when the caller supplied a float64 matrix.
            float sample = (float)features[feature];
            node = sample <= tree.Threshold[node] ? tree.Left[node] : tree.Right[node];
        }
        return tree.Value[node];
    }

    private static int ReadInt(PickleValue? value, string label)
    {
        if (value?.Kind != 1 || value.Number < 0 || value.Number > int.MaxValue || value.Number != Math.Truncate(value.Number))
            throw new InvalidDataException($"Valor inválido no modelo Random Forest: {label}.");
        return (int)value.Number;
    }
}

using System.Text.Json.Nodes;
using Dendro.Core.Mathematics;
using Dendro.Core.Processing;
using Dendro.Core.Spreadsheets;

namespace Dendro.Core.NeuralNetworks;

public static class HeightProcessor
{
    private static readonly HashSet<string> HeightSummaryFeatures = new(StringComparer.Ordinal)
    {
        "Mín. de H",
        "Média de H",
        "Máx. de H",
    };

    private static void ImputeMissingHeightSummaries(NeuralModel model, double[] numerical)
    {
        for (int i = 0; i < numerical.Length && i < model.Numerical.Length && i < model.Mean.Length; i++)
            if (!double.IsFinite(numerical[i])
                && HeightSummaryFeatures.Contains(model.Numerical[i])
                && double.IsFinite(model.Mean[i]))
                // The model mean becomes zero after its own normalization, a neutral
                // value for plots without any observed heights in that year.
                numerical[i] = model.Mean[i];
    }

    private sealed class PredictionState(NeuralModel model, int numericalCount, int categoricalCount, int hiddenCount)
    {
        public PredictionWorkspace Workspace { get; } = model.CreatePredictionWorkspace();
        public double[] Numerical { get; } = new double[numericalCount];
        public string[] Categorical { get; } = new string[categoricalCount];
        public float[] Hidden { get; } = new float[hiddenCount];
        public int PendingRows;
    }

    private sealed record Calibration(
        int Method = 0,
        double Intercept = 0,
        double Slope = 1,
        double[]? Weights = null
    )
    {
        public double Predict(double prediction, ReadOnlySpan<float> hidden)
        {
            if (!double.IsFinite(prediction)) return double.NaN;
            if (Method != 3) return Slope * prediction + Intercept;
            double value = Intercept;
            for (int i = 0; i < Weights!.Length; i++) value += Weights[i] * hidden[i];
            return value;
        }
    }

    private sealed class CalibrationAccumulator(int width)
    {
        private readonly object gate = new();
        private readonly double[] hiddenSum = new double[width];
        private readonly double[] hiddenTarget = new double[width];
        private readonly double[] hiddenCross = new double[checked(width * width)];
        public int Count { get; private set; }
        public double PredictionSum { get; private set; }
        public double TargetSum { get; private set; }
        public double TargetSquareSum { get; private set; }

        public void Add(double prediction, double target, ReadOnlySpan<float> hidden)
        {
            if (!(target > 0) || !double.IsFinite(prediction)) return;
            lock (gate)
                AddUnsafe(prediction, target, hidden);
        }

        public void AddUnsafe(double prediction, double target, ReadOnlySpan<float> hidden)
        {
            if (!(target > 0) || !double.IsFinite(prediction)) return;
            Count++;
            PredictionSum += prediction;
            TargetSum += target;
            TargetSquareSum += target * target;
            for (int j = 0; j < width; j++)
            {
                double x = hidden[j];
                hiddenSum[j] += x;
                hiddenTarget[j] += x * target;
                int row = j * width;
                for (int k = j; k < width; k++)
                    hiddenCross[row + k - j] += x * hidden[k];
            }
        }

        public void Merge(CalibrationAccumulator source)
        {
            Count += source.Count;
            PredictionSum += source.PredictionSum;
            TargetSum += source.TargetSum;
            TargetSquareSum += source.TargetSquareSum;
            for (int j = 0; j < width; j++)
            {
                hiddenSum[j] += source.hiddenSum[j];
                hiddenTarget[j] += source.hiddenTarget[j];
                int row = j * width;
                for (int k = j; k < width; k++)
                    hiddenCross[row + k - j] += source.hiddenCross[row + k - j];
            }
        }

        public Calibration Bias() => Count == 0
            ? new()
            : new(1, (TargetSum - PredictionSum) / Count);

        public Calibration Fit(JsonNode? config)
        {
            int n = Count;
            if (n == 0) return new();
            double xmean = PredictionSum / n, ymean = TargetSum / n;
            if (n >= config.N("min_amostras_finetune", 30) && width is > 0 and <= 512)
            {
                var means = new double[width];
                for (int j = 0; j < width; j++) means[j] = hiddenSum[j] / n;
                var covariance = new double[width, width];
                var matrix = new double[width, width];
                var rhs = new double[width];
                for (int j = 0; j < width; j++)
                {
                    rhs[j] = hiddenTarget[j] - hiddenSum[j] * TargetSum / n;
                    int row = j * width;
                    for (int k = j; k < width; k++)
                    covariance[j, k] = covariance[k, j] =
                            hiddenCross[row + k - j] - hiddenSum[j] * hiddenSum[k] / n;
                }
                for (int j = 0; j < width; j++)
                    for (int k = 0; k < width; k++) matrix[j, k] = covariance[j, k];
                for (int j = 0; j < width; j++)
                    matrix[j, j] += config.N("ridge_alpha", 10);
                if (InventoryMath.Solve(matrix, rhs, out var weights))
                {
                    double intercept = ymean;
                    for (int j = 0; j < width; j++) intercept -= means[j] * weights[j];
                    var fit = new Calibration(3, intercept, 1, weights);
                    double ss = TargetSquareSum - TargetSum * TargetSum / n;
                    double residual = ss;
                    for (int j = 0; j < width; j++)
                    {
                        residual -= 2 * weights[j] * rhs[j];
                        for (int k = 0; k < width; k++)
                            residual += weights[j] * covariance[j, k] * weights[k];
                    }
                    double r2 = ss > 0 ? 1 - residual / ss
                        : residual < 1e-12 ? 1
                        : 0;
                    if (n <= 1 || r2 >= .5) return fit;
                }
            }
            return new(1, ymean - xmean);
        }
    }

    private readonly record struct FineTuneGroupKey(string Context, string Lot, int MeasurementYear);

    private static void ApplyFineTuneStreaming(
        DataTable input,
        NeuralModel model,
        JsonNode? fineTuneConfig,
        InventoryIdentity identity,
        int[] numericalColumns,
        int[] categoricalColumns,
        int heightColumn,
        int dapColumn,
        int lotColumn,
        int measurementYearColumn,
        int observedColumn,
        int estimatedColumn,
        int finalColumn,
        int methodColumn,
        CancellationToken cancellation,
        Action<int, string>? progress
    )
    {
        int rowCount = input.Count, hiddenWidth = model.HiddenSize;
        var numericalViews = numericalColumns.Select(input.NumericView).ToArray();
        bool directNumericalReads = numericalViews.All(view => view.HasValue);
        var heightView = input.NumericView(heightColumn);
        var dapView = input.NumericView(dapColumn);
        var rowGroups = new int[rowCount];
        var groupLookup = new Dictionary<FineTuneGroupKey, int>();
        for (int row = 1; row < rowCount; row++)
        {
            if ((row & 8191) == 0) cancellation.ThrowIfCancellationRequested();
            string context = identity.Context(row).Id;
            var key = new FineTuneGroupKey(context, input.Text(row, lotColumn),
                (int)input.Number(row, measurementYearColumn));
            if (!groupLookup.TryGetValue(key, out int groupIndex))
            {
                groupIndex = groupLookup.Count;
                groupLookup.Add(key, groupIndex);
            }
            rowGroups[row] = groupIndex;
        }

        int partitionCount = Math.Min(
            Math.Clamp(Environment.ProcessorCount, 1, 8),
            Math.Max(1, (int)(((long)rowCount - 1 + 199_999) / 200_000)));
        long accumulatorBytes = (long)partitionCount * groupLookup.Count
            * (32L + (long)(hiddenWidth * hiddenWidth + hiddenWidth * 2 + 5) * sizeof(double));
        bool usePrivateAccumulators = accumulatorBytes <= 192L * 1024 * 1024;
        CalibrationAccumulator[][]? partitionSums = usePrivateAccumulators
            ? Enumerable.Range(0, partitionCount)
                .Select(_ => Enumerable.Range(0, groupLookup.Count)
                    .Select(_ => new CalibrationAccumulator(hiddenWidth)).ToArray())
                .ToArray()
            : null;
        CalibrationAccumulator[]? sharedSums = usePrivateAccumulators ? null
            : Enumerable.Range(0, groupLookup.Count)
                .Select(_ => new CalibrationAccumulator(hiddenWidth)).ToArray();
        int finitePredictions = 0, processedRows = 0;
        object progressLock = new();
        var options = new ParallelOptions
        {
            CancellationToken = cancellation,
            MaxDegreeOfParallelism = partitionCount,
        };
        progress?.Invoke(25, "Executando RNA e acumulando calibração por lote e ano…");
        Parallel.For(0, partitionCount, options, partition =>
        {
            int start = 1 + (int)((long)(rowCount - 1) * partition / partitionCount);
            int end = 1 + (int)((long)(rowCount - 1) * (partition + 1) / partitionCount);
            var state = new PredictionState(model, numericalColumns.Length, categoricalColumns.Length, hiddenWidth);
            var sums = partitionSums?[partition] ?? sharedSums!;
            for (int row = start; row < end; row++)
            {
                if ((row & 8191) == 0) cancellation.ThrowIfCancellationRequested();
                if (directNumericalReads)
                {
                    for (int i = 0; i < numericalViews.Length; i++)
                        state.Numerical[i] = numericalViews[i]!.Value.Number(row);
                }
                else
                {
                    for (int i = 0; i < numericalColumns.Length; i++)
                        state.Numerical[i] = input.Number(row, numericalColumns[i]);
                }
                for (int i = 0; i < categoricalColumns.Length; i++)
                    state.Categorical[i] = input.Text(row, categoricalColumns[i]);
                ImputeMissingHeightSummaries(model, state.Numerical);
                double prediction = model.Predict(state.Numerical, state.Categorical,
                    state.Workspace, state.Hidden);
                var accumulator = sums[rowGroups[row]];
                double observed = heightView?.Number(row) ?? input.Number(row, heightColumn);
                double dap = dapView?.Number(row) ?? input.Number(row, dapColumn);
                if (usePrivateAccumulators)
                {
                    if (dap > 0) accumulator.AddUnsafe(prediction, observed, state.Hidden);
                }
                else if (dap > 0) accumulator.Add(prediction, observed, state.Hidden);
                if (double.IsFinite(prediction)) Interlocked.Increment(ref finitePredictions);
                if (++state.PendingRows >= 8192)
                {
                    int done = state.PendingRows;
                    state.PendingRows = 0;
                    int total = Interlocked.Add(ref processedRows, done);
                    int percent = 25 + (int)(3L * total / Math.Max(1, rowCount - 1));
                    lock (progressLock)
                        progress?.Invoke(Math.Min(28, percent),
                            $"RNA: {total:N0} de {rowCount - 1:N0} árvores processadas…");
                }
            }
            if (state.PendingRows > 0)
            {
                int total = Interlocked.Add(ref processedRows, state.PendingRows);
                int percent = 25 + (int)(3L * total / Math.Max(1, rowCount - 1));
                lock (progressLock)
                    progress?.Invoke(Math.Min(28, percent),
                        $"RNA: {total:N0} de {rowCount - 1:N0} árvores processadas…");
            }
        });
        cancellation.ThrowIfCancellationRequested();
        if (finitePredictions == 0)
            throw new InvalidDataException(
                "Nenhuma linha possui variáveis completas para executar a RNA. Revise as estatísticas e as variáveis do modelo.");

        CalibrationAccumulator[] localSums;
        if (partitionSums != null)
        {
            localSums = Enumerable.Range(0, groupLookup.Count)
                .Select(_ => new CalibrationAccumulator(hiddenWidth)).ToArray();
            for (int partition = 0; partition < partitionCount; partition++)
                for (int group = 0; group < localSums.Length; group++)
                    localSums[group].Merge(partitionSums[partition][group]);
            partitionSums = null;
        }
        else localSums = sharedSums!;

        progress?.Invoke(28, "RNA concluída; ajustando calibração por lote e ano…");

        var localFits = new Calibration[localSums.Length];
        var localBiasFits = new Calibration[localSums.Length];
        var methodNames = new string[localSums.Length];
        for (int group = 0; group < localSums.Length; group++)
        {
            if ((group & 255) == 0) cancellation.ThrowIfCancellationRequested();
            Calibration fit = localSums[group].Fit(fineTuneConfig);
            localFits[group] = fit;
            localBiasFits[group] = localSums[group].Bias();
            methodNames[group] = fit.Method switch { 3 => "FINETUNE", 1 => "BIAS", _ => "MODEL_GENERAL" };
            if ((group & 255) == 255)
                progress?.Invoke(29, $"Ajuste fino: {group + 1:N0} de {localSums.Length:N0} grupos lote/ano…");
        }

        progress?.Invoke(29, "Recalculando alturas com a calibração por lote e ano…");
        var estimated = new double[rowCount];
        var estimateMethods = new byte[rowCount];
        processedRows = 0;
        Parallel.For(1, rowCount, options,
            () => new PredictionState(model, numericalColumns.Length, categoricalColumns.Length, hiddenWidth),
            (int row, ParallelLoopState _, PredictionState state) =>
            {
                if ((row & 8191) == 0) cancellation.ThrowIfCancellationRequested();
                if (directNumericalReads)
                {
                    for (int i = 0; i < numericalViews.Length; i++)
                        state.Numerical[i] = numericalViews[i]!.Value.Number(row);
                }
                else
                {
                    for (int i = 0; i < numericalColumns.Length; i++)
                        state.Numerical[i] = input.Number(row, numericalColumns[i]);
                }
                for (int i = 0; i < categoricalColumns.Length; i++)
                    state.Categorical[i] = input.Text(row, categoricalColumns[i]);
                ImputeMissingHeightSummaries(model, state.Numerical);
                double prediction = model.Predict(state.Numerical, state.Categorical,
                    state.Workspace, state.Hidden);
                int group = rowGroups[row];
                Calibration fit = localFits[group];
                double calibrated = fit.Predict(prediction, state.Hidden);
                int method = fit.Method;
                if (!(calibrated > 0) && method == 3)
                {
                    calibrated = localBiasFits[group].Predict(prediction, state.Hidden);
                    method = 1;
                }
                if (!(calibrated > 0) && method == 1)
                {
                    calibrated = prediction;
                    method = 0;
                }
                estimated[row] = double.IsFinite(calibrated) && calibrated > 0 ? calibrated : double.NaN;
                estimateMethods[row] = (byte)method;
                if (++state.PendingRows >= 8192)
                {
                    int batch = state.PendingRows;
                    state.PendingRows = 0;
                    int done = Interlocked.Add(ref processedRows, batch);
                    if ((done & 131_071) == 0)
                        lock (progressLock)
                            progress?.Invoke(29, $"Aplicando alturas: {done:N0} de {rowCount - 1:N0} árvores…");
                }
                return state;
            }, _ => { });
        cancellation.ThrowIfCancellationRequested();

        for (int row = 1; row < rowCount; row++)
        {
            if ((row & 8191) == 0) cancellation.ThrowIfCancellationRequested();
            double observed = heightView?.Number(row) ?? input.Number(row, heightColumn);
            double prediction = estimated[row];
            double dap = dapView?.Number(row) ?? input.Number(row, dapColumn);
            if (dap > 0 && !(observed > 0) && !(double.IsFinite(prediction) && prediction > 0))
                throw InvalidHeightPrediction(input, row, dap, "RNA, viés e modelo geral produziram altura não positiva ou inválida.");
            double height = dap > 0
                ? observed > 0 ? observed : prediction
                : 0;
            input.Set(row, observedColumn, observed);
            input.Set(row, estimatedColumn, prediction);
            input.Set(row, finalColumn, height);
            input.Set(row, heightColumn, height);
            input.Set(row, methodColumn, methodNames[estimateMethods[row]]);
        }
    }

    public static void Apply(DataTable input, DataTable registry, JsonObject cfg, NeuralModel? loadedModel = null,
        CancellationToken cancellation = default, Action<int, string>? progress = null)
    {
        var h = cfg["ajuste_altura"]!;
        var model = loadedModel ?? NeuralModel.Load(h["modelo_geral"].S("caminho"));
        var identification = new InventoryIdentity(input, cfg);
        FeaturePreparation.Prepare(input, registry, cfg,
            model.Numerical.Concat(model.Categorical).ToHashSet(StringComparer.Ordinal));
        int[] numeric = model.Numerical.Select(input.Require).ToArray(),
            categorical = model.Categorical.Select(input.Require).ToArray();
        var cols = cfg["arquivo_entrada"]?["colunas"];
        int hc = input.Require(cols.S("altura", "H")),
            dc = input.Require(cols.S("dap", "DAP")),
            lc = input.Require(cols.S("lote", "Lote")),
            measurementYear = input.Require("Ano_Medicao");
        int obs = input.Ensure("H_obs"),
            est = input.Ensure("H_est"),
            final = input.Ensure("H_final"),
            method = input.Ensure("H_ajuste");
        bool fine = h.S("h_mode") == "FINETUNE_MODEL";
        if (fine && model.ModelType != "neural_net")
            throw new InvalidDataException("O ajuste fino está disponível apenas para modelos de rede neural Dense.");
        if (
            fine
            && (
                model.HiddenSize > 512
                || (long)input.Count * model.HiddenSize * 4 > 256 * 1024 * 1024
            )
        )
            throw new InvalidDataException(
                "Representação oculta excede o limite do finetune (512 variáveis, 256 MB)."
            );
        int n = input.Count;
        if (fine)
        {
            ApplyFineTuneStreaming(input, model, h["finetune"], identification,
                numeric, categorical, hc, dc, lc, measurementYear, obs, est, final, method, cancellation, progress);
            return;
        }
        int hiddenWidth = 0;
        var observed = new double[n];
        var predictions = new double[n];
        int completed = 0, lastProgress = 25;
        object progressLock = new();
        void Report(int count)
        {
            if (count <= 0) return;
            int done = Interlocked.Add(ref completed, count);
            int percent = 25 + (int)(3L * done / Math.Max(1, n - 1));
            lock (progressLock)
                if (percent > lastProgress)
                {
                    lastProgress = percent;
                    progress?.Invoke(Math.Min(28, percent), $"RNA: {done:N0} de {n - 1:N0} árvores processadas…");
                }
        }
        var options = new ParallelOptions
        {
            CancellationToken = cancellation,
            MaxDegreeOfParallelism = n < 50_000 ? 1 : Math.Clamp(Environment.ProcessorCount, 1, 8),
        };
        Parallel.For(1, n, options,
            () => new PredictionState(model, numeric.Length, categorical.Length, hiddenWidth),
            (r, _, state) =>
            {
                if ((r & 8191) == 0) cancellation.ThrowIfCancellationRequested();
                observed[r] = input.Number(r, hc);
                for (int i = 0; i < numeric.Length; i++) state.Numerical[i] = input.Number(r, numeric[i]);
                for (int i = 0; i < categorical.Length; i++) state.Categorical[i] = input.Text(r, categorical[i]);
                ImputeMissingHeightSummaries(model, state.Numerical);
                predictions[r] = model.Predict(
                    state.Numerical, state.Categorical, state.Workspace);
                if (++state.PendingRows >= 8192)
                {
                    Report(state.PendingRows);
                    state.PendingRows = 0;
                }
                return state;
            },
            state => Report(state.PendingRows));
        cancellation.ThrowIfCancellationRequested();
        progress?.Invoke(28, "RNA concluída; aplicando alturas e calibração…");
        if (!predictions.Skip(1).Any(double.IsFinite))
            throw new InvalidDataException(
                "Nenhuma linha possui variáveis completas para executar a RNA. Revise as estatísticas e as variáveis do modelo."
            );
        for (int r = 1; r < n; r++)
        {
            double measured = observed[r],
                prediction = predictions[r],
                dap = input.Number(r, dc);
            if (dap > 0 && !(measured > 0) && !(double.IsFinite(prediction) && prediction > 0))
                throw InvalidHeightPrediction(input, r, dap, "O modelo geral da RNA produziu altura não positiva ou inválida.");
            double validPrediction = double.IsFinite(prediction) && prediction > 0 ? prediction : double.NaN;
            double height = dap > 0 ? measured > 0 ? measured : validPrediction : 0;
            input.Set(r, obs, measured);
            input.Set(r, est, validPrediction);
            input.Set(r, final, height);
            input.Set(r, hc, height);
            input.Set(r, method, "MODEL_GENERAL");
        }
    }

    private static InvalidDataException InvalidHeightPrediction(DataTable input, int row, double dap, string reason)
    {
        string lot = input.Column("Lote") >= 0 ? input.Text(row, input.Require("Lote")) : "";
        string year = input.Column("Ano_Medicao") >= 0 ? input.Text(row, input.Require("Ano_Medicao")) : "";
        string context = string.Join(" · ", new[] { lot, year }.Where(value => value.Length > 0));
        return new InvalidDataException($"Altura estimada inválida na linha {row + 1} (DAP={dap:G8}{(context.Length > 0 ? "; lote/ano=" + context : "")}). {reason} Alturas observadas positivas foram preservadas.");
    }
}

using System.Diagnostics;
using System.Globalization;
using System.IO;
using Dendro.Core.Tabular;

namespace Dendro.Desktop;

internal sealed record LidarMetricPipelineOptions(double CellSize, int Epsg, LidarRasterFormat Format, int MinimumPoints, string Suffix);
internal sealed record LidarPipelineOptions(string LastoolsPath, string WorkBase, string InputSubfolder, string[] Projects,
    int Buffer, int NoiseStep, int IsolatedNeighbors, int DtmResolution, double TargetDensity, int GridResolution,
    bool GenerateCubicMean, LidarMetricPipelineOptions CubicMean, bool GenerateStdDev, LidarMetricPipelineOptions StdDev,
    bool ConvertAsciiToTiff, int TiffEpsg, bool MosaicTiffs, string[] MosaicSuffixes, RasterMosaicMethod MosaicMethod, int MosaicEpsgIfMissing,
    bool DetectTrees, LidarTreeDetectionOptions TreeDetection, bool CleanupIntermediates);

internal static class LidarPipelineRunner
{
    private static readonly string[] RequiredExecutables = ["lasinfo64.exe", "lastile64.exe", "lasnoise64.exe", "lasground_new64.exe", "las2dem64.exe", "lasthin64.exe", "lasgrid64.exe", "lascanopy64.exe", "las2txt64.exe"];

    internal static async Task<bool> RunAsync(LidarPipelineOptions options, IProgress<string> log, IProgress<int> progress, CancellationToken token)
    {
        Validate(options);
        int completed = 0, totalStages = options.Projects.Length * (11 + (options.GenerateCubicMean ? 1 : 0) + (options.GenerateStdDev ? 1 : 0) + (options.ConvertAsciiToTiff ? 1 : 0) + (options.MosaicTiffs ? 1 : 0) + (options.DetectTrees ? 1 : 0) + (options.CleanupIntermediates ? 1 : 0));
        // Leave CPU and memory bandwidth for the rest of the desktop. LAStools creates
        // internal workers per command; using every logical processor makes a batch
        // monopolize the machine and multiplies each worker's temporary buffers.
        int cores = Math.Max(1, Environment.ProcessorCount / 2);
        string lp = Path.GetFullPath(options.LastoolsPath), root = Path.GetFullPath(options.WorkBase);
        bool allOk = true;
        log.Report($"Recursos: projetos em sequência; até {cores} núcleo(s) por etapa do LAStools (de {Environment.ProcessorCount} disponíveis).");
        foreach (string project in options.Projects)
        {
            token.ThrowIfCancellationRequested();
            log.Report($"\n══ Projeto: {project} ══");
            string work = Path.Combine(root, project), source = Path.Combine(work, options.InputSubfolder);
            Directory.CreateDirectory(work);
            string[] originalFiles = Directory.Exists(source)
                ? Directory.EnumerateFiles(source, "*.*", SearchOption.TopDirectoryOnly)
                    .Where(path => Path.GetExtension(path).Equals(".las", StringComparison.OrdinalIgnoreCase)
                        || Path.GetExtension(path).Equals(".laz", StringComparison.OrdinalIgnoreCase))
                    .GroupBy(path => Path.GetFileNameWithoutExtension(path), StringComparer.OrdinalIgnoreCase)
                    .Select(group => group.OrderByDescending(path => Path.GetExtension(path).Equals(".las", StringComparison.OrdinalIgnoreCase))
                        .ThenBy(path => path, StringComparer.OrdinalIgnoreCase).First())
                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                    .ToArray()
                : [];
            if (originalFiles.Length == 0)
            { log.Report($"ERRO: não encontrei arquivos .las ou .laz em {source}; projeto ignorado."); allOk = false; continue; }
            int duplicateFormats = Directory.EnumerateFiles(source, "*.*", SearchOption.TopDirectoryOnly)
                .Count(path => Path.GetExtension(path).Equals(".las", StringComparison.OrdinalIgnoreCase)
                    || Path.GetExtension(path).Equals(".laz", StringComparison.OrdinalIgnoreCase)) - originalFiles.Length;

            string info = Path.Combine(work, "00info"), tiles = Path.Combine(work, "01tiles"), clean = Path.Combine(work, "02clean"), ground = Path.Combine(work, "03gnd"), dtm = Path.Combine(work, "04dtm");
            string thin = Path.Combine(work, "05thin"), norm = Path.Combine(work, "06norm"), chm = Path.Combine(work, "07chm"), dsm = Path.Combine(work, "08dsm"), metrics = Path.Combine(work, "09metrics");
            foreach (string directory in new[] { info, tiles, clean, ground, dtm, thin, norm, chm, dsm, metrics }) Directory.CreateDirectory(directory);
            string Wildcard(string directory) => Path.Combine(directory, "*.laz");
            string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
            string c = cores.ToString(CultureInfo.InvariantCulture);
            string step = N(Math.Round(Math.Sqrt(1d / options.TargetDensity), 2));
            string inputList = Path.Combine(info, "input_files.txt");
            File.WriteAllLines(inputList, originalFiles, new System.Text.UTF8Encoding(false));
            log.Report($"Entradas: {originalFiles.Length:N0} arquivos LAS/LAZ únicos.{(duplicateFormats > 0 ? $" {duplicateFormats:N0} pares com mesmo nome foram deduplicados, priorizando LAS." : "")}");
            var stages = new (string Label, string Exe, string[] Args)[]
            {
                ("1/9 · Catálogo", "lasinfo64.exe", ["-cpu64", "-lof", inputList, "-merged", "-o", Path.Combine(info, "catalog.txt"), "-cd", "-histo", "gps_time", "20"]),
                ("2/9 · Divisão em tiles", "lastile64.exe", ["-lof", inputList, "-tile_size", "1000", "-buffer", N(options.Buffer), "-o", Path.Combine(tiles, "tile.laz")]),
                ("3/9 · Remoção de ruído", "lasnoise64.exe", ["-i", Wildcard(tiles), "-odir", clean, "-odix", "_denoised", "-olaz", "-step", N(options.NoiseStep), "-isolated", N(options.IsolatedNeighbors), "-remove_noise", "-cores", c]),
                ("4/9 · Classificação do terreno", "lasground_new64.exe", ["-i", Wildcard(clean), "-odir", ground, "-odix", "_gnd", "-olaz", "-nature", "-spike", "0.5", "-spike_down", "2.5", "-cores", c]),
                ("4/9 · Modelo digital do terreno", "las2dem64.exe", ["-i", Wildcard(ground), "-odir", dtm, "-oasc", "-keep_class", "2", "-use_tile_bb", "-step", N(options.DtmResolution), "-cores", c]),
                ("5/9 · Redução de densidade", "lasthin64.exe", ["-i", Wildcard(clean), "-odir", thin, "-odix", "_thin", "-olaz", "-step", step, "-random", "-cores", c]),
                ("6/9 · Normalização de altura", "lasground_new64.exe", ["-i", Wildcard(thin), "-odir", norm, "-odix", "_norm", "-olaz", "-nature", "-spike", "0.5", "-compute_height", "-replace_z", "-cores", c]),
                ("7/9 · CHM", "lasgrid64.exe", ["-i", Wildcard(norm), "-odir", chm, "-oasc", "-step", "1", "-highest", "-use_tile_bb", "-cores", c]),
                ("8/9 · DSM", "lasgrid64.exe", ["-i", Wildcard(thin), "-odir", dsm, "-oasc", "-odix", "_dsm", "-step", "1", "-highest", "-use_tile_bb", "-cores", c]),
                ("9/9 · Métricas de dossel", "lascanopy64.exe", ["-i", Wildcard(norm), "-step", N(options.GridResolution), "-p", "90", "95", "-kur", "-odir", metrics, "-oasc", "-use_tile_bb", "-cores", c]),
                ("9/9 · Exportação XYZ", "las2txt64.exe", ["-i", Wildcard(norm), "-odir", metrics, "-parse", "xyz", "-cores", c]),
            };
            bool coreOk = true;
            foreach (var stage in stages)
            {
                token.ThrowIfCancellationRequested(); log.Report($"\n{stage.Label}");
                if (!await RunCommandAsync(Path.Combine(lp, stage.Exe), stage.Args, log, token)) { coreOk = false; break; }
                progress.Report(++completed * 100 / Math.Max(totalStages, 1));
            }
            if (!coreOk) { allOk = false; log.Report($"Projeto {project}: etapas posteriores foram interrompidas após uma falha."); continue; }
            bool projectOk = true;

            string[] txtFiles = Directory.EnumerateFiles(metrics, "*.txt", SearchOption.TopDirectoryOnly).OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray();
            if (options.GenerateCubicMean)
            { bool metricOk = await GenerateMetric("Média cúbica", txtFiles, options.CubicMean, work, log, token); projectOk &= metricOk; progress.Report(++completed * 100 / Math.Max(totalStages, 1)); }
            if (options.GenerateStdDev)
            { bool metricOk = await GenerateMetric("Desvio padrão", txtFiles, options.StdDev, work, log, token); projectOk &= metricOk; progress.Report(++completed * 100 / Math.Max(totalStages, 1)); }
            if (options.ConvertAsciiToTiff)
            {
                string[] ascii = Directory.EnumerateFiles(work, "*.asc", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray();
                log.Report($"\nConvertendo {ascii.Length} ASCII para GeoTIFF float32 sem compressão.");
                bool convertOk = ascii.Length > 0;
                if (ascii.Length == 0) log.Report("ERRO: nenhum arquivo .asc encontrado.");
                foreach (string path in ascii)
                {
                    token.ThrowIfCancellationRequested(); string target = Path.ChangeExtension(path, ".tif");
                    try
                    {
                        if (options.TiffEpsg > 0) AsciiGridGeoTiff.Write(path, target, options.TiffEpsg);
                        else AsciiGridGeoTiff.WriteWithoutCrs(path, target);
                        log.Report($"✓ {Path.GetFileName(path)} → {Path.GetFileName(target)}");
                    }
                    catch (Exception ex) { convertOk = false; log.Report($"ERRO ao converter {path}: {ex.Message}"); }
                }
                projectOk &= convertOk; progress.Report(++completed * 100 / Math.Max(totalStages, 1));
            }
            if (options.MosaicTiffs)
            {
                bool mosaicOk = await MosaicProjectTiffs(work, options.MosaicSuffixes, options.MosaicMethod, options.MosaicEpsgIfMissing, completed, totalStages, log, progress, token);
                projectOk &= mosaicOk;
                progress.Report(++completed * 100 / Math.Max(totalStages, 1));
            }

            if (options.DetectTrees)
            {
                string treeFolder = Path.Combine(work, "10trees");
                var treeOptions = options.TreeDetection with { InputFolder = norm, OutputFolder = treeFolder, Recursive = false };
                log.Report($"\nDetecção de árvores individuais nos arquivos normalizados: {norm}");
                try
                {
                    bool treeOk = await LidarTreeDetection.RunAsync(treeOptions, log,
                        new Progress<int>(value => progress.Report(Math.Min(99, (completed * 100 + value) / Math.Max(totalStages, 1)))), token);
                    projectOk &= treeOk;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    projectOk = false;
                    log.Report($"ERRO na detecção de árvores do projeto {project}: {ex.Message}");
                }
                progress.Report(++completed * 100 / Math.Max(totalStages, 1));
            }

            if (options.CleanupIntermediates)
            {
                log.Report($"\nLimpando arquivos intermediários do projeto {project}; nuvens de entrada serão preservadas.");
                bool cleanupOk = CleanupGeneratedFolders(work, options.DetectTrees, log, token);
                projectOk &= cleanupOk;
                progress.Report(++completed * 100 / Math.Max(totalStages, 1));
            }
            allOk &= projectOk;
            log.Report($"Projeto {project}: pipeline concluído.");
        }
        progress.Report(100);
        log.Report(allOk ? "\nPipeline concluído sem erros." : "\nPipeline finalizado com falhas; confira o registro acima.");
        return allOk;
    }

    private static bool CleanupGeneratedFolders(string projectFolder, bool keepTreeShapefile, IProgress<string> log, CancellationToken token)
    {
        bool success = true;
        string[] folders = ["00info", "01tiles", "02clean", "03gnd", "04dtm", "05thin", "06norm", "07chm", "08dsm", "09metrics", "10trees"];
        foreach (string name in folders)
        {
            token.ThrowIfCancellationRequested();
            string root = Path.Combine(projectFolder, name);
            if (!Directory.Exists(root)) continue;
            bool isTreeFolder = name == "10trees";
            try
            {
                Clean(root, isTreeFolder);
                log.Report($"✓ {name}: mantidos GeoTIFFs{(isTreeFolder && keepTreeShapefile ? " e shapefile de árvores" : "")}; removidos os arquivos intermediários.");
            }
            catch (Exception ex)
            {
                success = false;
                log.Report($"ERRO ao limpar {name}: {ex.Message}");
            }
        }
        return success;

        void Clean(string directory, bool treeFolder)
        {
            token.ThrowIfCancellationRequested();
            foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly))
            {
                string extension = Path.GetExtension(file).ToLowerInvariant();
                bool raster = extension.Equals(".tif", StringComparison.OrdinalIgnoreCase)
                    || extension.Equals(".tiff", StringComparison.OrdinalIgnoreCase);
                bool shapefileSidecar = Path.GetFileNameWithoutExtension(file).Equals("ARVORES_LIDAR_ITS", StringComparison.OrdinalIgnoreCase)
                    && extension is ".shp" or ".shx" or ".dbf" or ".prj" or ".cpg";
                bool shapefileMetadata = Path.GetFileName(file).Equals("ARVORES_LIDAR_ITS.shp.xml", StringComparison.OrdinalIgnoreCase);
                bool treeSidecar = treeFolder && keepTreeShapefile && (shapefileSidecar || shapefileMetadata);
                if (!raster && !treeSidecar) File.Delete(file);
            }
            foreach (string child in Directory.EnumerateDirectories(directory, "*", SearchOption.TopDirectoryOnly))
            {
                if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0) continue;
                Clean(child, treeFolder);
            }
            if (!Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory);
        }
    }

    private static async Task<bool> MosaicProjectTiffs(string projectFolder, string[] selectedSuffixes, RasterMosaicMethod method, int epsgIfMissing,
        int completedStages, int totalStages, IProgress<string> log, IProgress<int> progress, CancellationToken token)
    {
        string[] stageFolders = new[] { "04dtm", "07chm", "08dsm", "09metrics" }
            .Select(name => Path.Combine(projectFolder, name)).Where(Directory.Exists).ToArray();
        var wanted = selectedSuffixes.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var groups = new List<(string Folder, string Suffix, string[] Files)>();
        foreach (string folder in stageFolders)
        {
            var files = Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly)
                .Where(path => Path.GetExtension(path) is string ext && (ext.Equals(".tif", StringComparison.OrdinalIgnoreCase) || ext.Equals(".tiff", StringComparison.OrdinalIgnoreCase)))
                .Where(path => !Path.GetFileNameWithoutExtension(path).EndsWith("_mosaic", StringComparison.OrdinalIgnoreCase))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (var suffixGroup in files.GroupBy(GetFinalSuffix, StringComparer.OrdinalIgnoreCase)
                .Where(group => wanted.Count == 0 || wanted.Contains(group.Key)))
                if (suffixGroup.Count() >= 2) groups.Add((folder, suffixGroup.Key, suffixGroup.ToArray()));
        }
        if (groups.Count == 0)
        {
            string requested = wanted.Count == 0 ? "nenhum grupo com dois ou mais TIFs" : "nenhum grupo para os sufixos: " + string.Join(", ", wanted);
            log.Report($"Mosaico: {requested}; etapa ignorada.");
            return true;
        }

        log.Report($"\nMosaico: {groups.Count:N0} grupo(s) encontrado(s) em {stageFolders.Length:N0} pasta(s).");
        bool ok = true;
        for (int i = 0; i < groups.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var group = groups[i]; string output = Path.Combine(group.Folder, group.Suffix + "_mosaic.tif");
            log.Report($"Mosaico {i + 1:N0}/{groups.Count:N0}: sufixo '{group.Suffix}' · {group.Files.Length:N0} TIFs em {Path.GetRelativePath(projectFolder, group.Folder)}.");
            int groupIndex = i;
            var mosaicProgress = new Progress<TableProgress>(update =>
            {
                if (!update.Percent.HasValue) return;
                double fraction = (groupIndex + Math.Clamp(update.Percent.Value, 0, 100) / 100d) / groups.Count;
                progress.Report((int)Math.Round((completedStages + fraction) * 100 / Math.Max(totalStages, 1)));
            });
            try
            {
                await Task.Run(() => RasterMosaic.MergeFiles(group.Files, output, method, RasterMosaicResampling.Nearest, epsgIfMissing, mosaicProgress, token), token);
                log.Report($"✓ {Path.GetFileName(output)} · originais mantidos.");
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { ok = false; log.Report($"ERRO ao mosaicar sufixo '{group.Suffix}' em {group.Folder}: {ex.Message}"); }
        }
        return ok;
    }

    private static string GetFinalSuffix(string path)
    {
        string stem = Path.GetFileNameWithoutExtension(path); int separator = stem.LastIndexOf('_');
        return separator >= 0 && separator < stem.Length - 1 ? stem[(separator + 1)..] : stem;
    }

    private static async Task<bool> GenerateMetric(string name, string[] files, LidarMetricPipelineOptions config, string work,
        IProgress<string> log, CancellationToken token)
    {
        if (files.Length == 0) { log.Report($"ERRO: nenhum .txt na pasta de métricas; {name} não foi calculado."); return false; }
        string output = Path.Combine(work, "09metrics"); bool ok = true;
        log.Report($"\nCalculando {name} para {files.Length} arquivo(s) usando C#.");
        var metric = name == "Média cúbica" ? LidarRasterMetric.CubicMean : LidarRasterMetric.StandardDeviation;
        foreach (string file in files)
        {
            token.ThrowIfCancellationRequested();
            var settings = new LidarRasterOptions(file, output, config.CellSize, config.Epsg, -9999,
                Math.Max(config.MinimumPoints, metric == LidarRasterMetric.StandardDeviation ? 2 : 1), config.Suffix, config.Format);
            try
            {
                var result = await Task.Run(() => LidarRasterizer.Generate(settings, metric, cancellationToken: token), token);
                log.Report($"✓ {Path.GetFileName(file)} → {Path.GetFileName(result.Path)} ({result.ValidCells:N0} células)");
            }
            catch (Exception ex) { ok = false; log.Report($"ERRO em {Path.GetFileName(file)}: {ex.Message}"); }
        }
        return ok;
    }

    private static async Task<bool> RunCommandAsync(string executable, string[] arguments, IProgress<string> log, CancellationToken token)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        log.Report($"> {Path.GetFileName(executable)} {string.Join(" ", arguments.Select(QuoteForDisplay))}");
        using var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        try
        {
            if (!process.Start()) { log.Report("ERRO: não foi possível iniciar o executável."); return false; }
            Task<CommandOutput> stdout = PumpAsync(process.StandardOutput, "stdout", log),
                stderr = PumpAsync(process.StandardError, "stderr", log);
            using var registration = token.Register(() => { try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { } });
            try { await process.WaitForExitAsync(token); }
            catch (OperationCanceledException)
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
                try { await process.WaitForExitAsync(); } catch { }
                try { await Task.WhenAll(stdout, stderr); } catch { }
                throw;
            }
            var output = await Task.WhenAll(stdout, stderr);
            if (process.ExitCode == 0) return true;
            foreach (string line in output.SelectMany(item => item.Tail).TakeLast(20)) log.Report("  Saída final: " + line);
            log.Report($"ERRO: {Path.GetFileName(executable)} terminou com código {process.ExitCode}."); return false;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { log.Report($"ERRO ao executar {executable}: {ex.Message}"); return false; }
    }

    private sealed record CommandOutput(long Lines, string[] Tail);

    private static async Task<CommandOutput> PumpAsync(StreamReader reader, string streamName, IProgress<string> log)
    {
        const int tailCapacity = 40;
        var tail = new Queue<string>(tailCapacity);
        long totalLines = 0, linesSinceReport = 0;
        var timer = Stopwatch.StartNew();
        while (await reader.ReadLineAsync() is { } line)
        {
            totalLines++;
            linesSinceReport++;
            string compact = line.Length > 500 ? line[..500] + "…" : line;
            if (tail.Count == tailCapacity) tail.Dequeue();
            tail.Enqueue($"{streamName}: {compact}");
            // Do not post every LAStools line to WPF's dispatcher. Large tile batches can
            // otherwise queue UI callbacks much faster than the UI can append and render them.
            if (timer.Elapsed >= TimeSpan.FromSeconds(5))
            {
                log.Report($"  {streamName}: {linesSinceReport:N0} linhas recebidas; última: {compact}");
                linesSinceReport = 0;
                timer.Restart();
            }
        }
        if (linesSinceReport > 0) log.Report($"  {streamName}: {linesSinceReport:N0} linha(s) recebida(s).");
        return new(totalLines, tail.ToArray());
    }
    private static string QuoteForDisplay(string value) => value.Any(char.IsWhiteSpace) ? "\"" + value.Replace("\"", "\\\"") + "\"" : value;

    private static void Validate(LidarPipelineOptions o)
    {
        if (string.IsNullOrWhiteSpace(o.LastoolsPath) || !Directory.Exists(o.LastoolsPath)) throw new InvalidOperationException("Configure uma pasta LAStools válida em Configurações → Ferramentas LiDAR.");
        foreach (string exe in RequiredExecutables) if (!File.Exists(Path.Combine(o.LastoolsPath, exe))) throw new FileNotFoundException($"Executável necessário do LAStools não encontrado: {exe}", Path.Combine(o.LastoolsPath, exe));
        if (!Directory.Exists(o.WorkBase)) throw new DirectoryNotFoundException("Selecione uma pasta-base existente.");
        if (string.IsNullOrWhiteSpace(o.InputSubfolder) || Path.IsPathRooted(o.InputSubfolder)) throw new InvalidOperationException("A subpasta dos LAS/LAZ deve ser um caminho relativo dentro de cada projeto.");
        if (o.Projects.Length == 0) throw new InvalidOperationException("Selecione pelo menos um projeto.");
        string[] generatedFolders = ["00info", "01tiles", "02clean", "03gnd", "04dtm", "05thin", "06norm", "07chm", "08dsm", "09metrics", "10trees"];
        foreach (string project in o.Projects)
        {
            string projectFolder = Path.GetFullPath(Path.Combine(o.WorkBase, project));
            string inputFolder = Path.GetFullPath(Path.Combine(projectFolder, o.InputSubfolder));
            string relativeInput = Path.GetRelativePath(projectFolder, inputFolder);
            if (Path.IsPathRooted(relativeInput) || relativeInput == ".." || relativeInput.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new InvalidOperationException($"A subpasta de entrada do projeto {project} precisa ficar dentro da pasta do projeto.");
            foreach (string generated in generatedFolders)
            {
                string generatedPath = Path.GetFullPath(Path.Combine(projectFolder, generated));
                if (string.Equals(inputFolder, generatedPath, StringComparison.OrdinalIgnoreCase)
                    || inputFolder.StartsWith(generatedPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"A subpasta de entrada do projeto {project} não pode ser {generated} nem uma subpasta dela, pois essa pasta é gerada pelo pipeline.");
            }
        }
        if (o.Buffer < 0 || o.NoiseStep < 1 || o.IsolatedNeighbors < 1 || o.DtmResolution < 1 || o.GridResolution < 1 || !(o.TargetDensity > 0) || !double.IsFinite(o.TargetDensity)) throw new InvalidOperationException("Revise buffer, resoluções, vizinhos e densidade; os valores precisam ser válidos e positivos.");
        if (o.GenerateCubicMean && (o.CubicMean.Format is LidarRasterFormat.GeoTiff or LidarRasterFormat.Both) && o.CubicMean.Epsg < 0) throw new InvalidOperationException("EPSG de média cúbica deve ser zero (sem CRS) ou positivo.");
        if (o.GenerateStdDev && (o.StdDev.Format is LidarRasterFormat.GeoTiff or LidarRasterFormat.Both) && o.StdDev.Epsg < 0) throw new InvalidOperationException("EPSG de desvio padrão deve ser zero (sem CRS) ou positivo.");
        if (o.ConvertAsciiToTiff && o.TiffEpsg < 0) throw new InvalidOperationException("EPSG de conversão deve ser zero (sem CRS) ou positivo.");
        if (o.DetectTrees)
        {
            string existingFolder = Path.Combine(Path.GetFullPath(o.WorkBase), o.Projects[0]);
            LidarTreeDetection.Validate(o.TreeDetection with { InputFolder = existingFolder, OutputFolder = existingFolder });
        }
    }
}

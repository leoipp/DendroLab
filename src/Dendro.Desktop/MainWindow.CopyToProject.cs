using System.IO;
using System.Buffers.Binary;
using System.Text.Json.Nodes;
using Dendro.Core.Tabular;

namespace Dendro.Desktop;

public partial class MainWindow
{
    private static readonly string[] ShapefileSidecars = [".shx", ".dbf", ".prj", ".cpg", ".qix", ".sbn", ".sbx", ".fbn", ".fbx", ".ain", ".aih", ".ixs", ".mxs", ".shp.xml"];
    private static readonly string[] RasterSidecars = [".tfw", ".tifw", ".wld", ".prj", ".aux.xml", ".ovr", ".pgw"];

    private Task CopyFilesToProject()
    {
        var picker = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Copiar arquivos para o projeto",
            Filter = "Planilhas, shapefiles e rasters|*.xls;*.xlsx;*.shp;*.tif;*.tiff;*.asc;*.png|Todos os arquivos|*.*",
            Multiselect = true,
            CheckFileExists = true,
        };
        return picker.ShowDialog(this) == true
            ? CopyPathsToProject(picker.FileNames.Select(Path.GetFullPath))
            : Task.CompletedTask;
    }

    private Task CopyFolderToProject()
    {
        string? folder = Ui.PickFolder();
        if (folder == null) return Task.CompletedTask;
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        string[] files = Directory.EnumerateFiles(Path.GetFullPath(folder), "*", options)
            .Where(IsSupportedProjectCopySource)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (files.Length == 0)
            throw new InvalidOperationException("A pasta não contém planilhas, shapefiles ou rasters aceitos pelo projeto.");
        return CopyPathsToProject(files);
    }

    private Task CopyContentsToProject(string clickedPath)
    {
        string[] paths = selectedContentPaths.Contains(clickedPath)
            ? selectedContentPaths.Where(path => Session.Files.Contains(path, StringComparer.OrdinalIgnoreCase)).ToArray()
            : [clickedPath];
        return CopyPathsToProject(paths, useContentNames: true);
    }

    private async Task ExportShapefileToFolder(string contentPath)
    {
        string source = Path.GetFullPath(Session.Resolve(contentPath));
        if (!File.Exists(source)) throw new FileNotFoundException("O shapefile do projeto não foi encontrado.", source);
        ValidateShapefileBundle(source);

        var picker = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Exportar shapefile para uma pasta do computador",
            Filter = "Shapefile (*.shp)|*.shp",
            FileName = Path.GetFileName(source),
            DefaultExt = ".shp",
            AddExtension = true,
            CheckPathExists = true,
            OverwritePrompt = false,
        };
        if (picker.ShowDialog(this) != true) return;
        string destination = Path.ChangeExtension(Path.GetFullPath(picker.FileName), ".shp");
        if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Escolha uma pasta ou um nome diferente do shapefile que está no projeto.");

        if (ShapefileBundlePaths(destination).Any(File.Exists)
            && !Ui.Confirm("Substituir shapefile?", "Já existe um conjunto de arquivos com esse nome. O shapefile e os arquivos auxiliares existentes serão substituídos ou removidos para evitar índices antigos. Deseja continuar?", "Substituir", destructive: true))
            return;

        StartTableOperation("Exportando e conferindo shapefile…");
        await Task.Run(() => ExportShapefileBundle(source, destination));
        Log($"Shapefile exportado e conferido: {destination}");
    }

    private static string[] ShapefileBundlePaths(string shapefile)
    {
        string full = Path.GetFullPath(shapefile);
        return new[] { full }.Concat(ShapefileSidecars.Select(extension => extension == ".shp.xml"
            ? full + ".xml" : Path.ChangeExtension(full, extension))).ToArray();
    }

    private static void ExportShapefileBundle(string source, string destination)
    {
        source = Path.ChangeExtension(Path.GetFullPath(source), ".shp");
        destination = Path.ChangeExtension(Path.GetFullPath(destination), ".shp");
        if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("A origem e o destino do shapefile são o mesmo arquivo.");
        ValidateShapefileBundle(source);

        string destinationFolder = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(destinationFolder);
        string staging = Path.Combine(destinationFolder, ".dendrolab-export-" + Guid.NewGuid().ToString("N"));
        string backup = Path.Combine(staging, "backup");
        Directory.CreateDirectory(staging);
        Directory.CreateDirectory(backup);
        string[] sourcePaths = ShapefileBundlePaths(source).Where(File.Exists).ToArray();
        string[] destinationPaths = ShapefileBundlePaths(destination);
        var installed = new List<string>();
        var backedUp = new List<(string Original, string Backup)>();
        bool preserveStagingForRecovery = false;
        try
        {
            var staged = sourcePaths.Select(path => (Source: path,
                Final: path.EndsWith(".shp.xml", StringComparison.OrdinalIgnoreCase)
                    ? destination + ".xml" : Path.ChangeExtension(destination, Path.GetExtension(path)),
                Temporary: Path.Combine(staging, Path.GetFileName(path.EndsWith(".shp.xml", StringComparison.OrdinalIgnoreCase)
                    ? destination + ".xml" : Path.ChangeExtension(destination, Path.GetExtension(path)))))).ToArray();
            foreach (var copy in staged) File.Copy(copy.Source, copy.Temporary);
            ValidateShapefileBundle(Path.Combine(staging, Path.GetFileName(destination)));

            foreach (string existing in destinationPaths.Where(File.Exists))
            {
                string backupPath = Path.Combine(backup, Path.GetFileName(existing));
                File.Move(existing, backupPath);
                backedUp.Add((existing, backupPath));
            }
            foreach (var copy in staged.OrderBy(copy => string.Equals(copy.Final, destination, StringComparison.OrdinalIgnoreCase) ? 1 : 0))
            {
                File.Move(copy.Temporary, copy.Final);
                installed.Add(copy.Final);
            }
            ValidateShapefileBundle(destination);
        }
        catch (Exception failure)
        {
            var rollbackErrors = new List<Exception>();
            foreach (string path in installed)
            {
                try { if (File.Exists(path)) File.Delete(path); }
                catch (Exception ex) { rollbackErrors.Add(ex); }
            }
            foreach (var item in backedUp.AsEnumerable().Reverse())
            {
                try { if (File.Exists(item.Backup)) File.Move(item.Backup, item.Original); }
                catch (Exception ex) { rollbackErrors.Add(ex); }
            }
            if (rollbackErrors.Count > 0)
            {
                preserveStagingForRecovery = true;
                rollbackErrors.Insert(0, failure);
                throw new IOException($"A exportação falhou e a restauração automática não foi concluída. Os arquivos de recuperação foram mantidos em: {staging}", new AggregateException(rollbackErrors));
            }
            throw;
        }
        finally
        {
            if (!preserveStagingForRecovery && Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }

    private static void ValidateShapefileBundle(string shapefile)
    {
        string shp = Path.ChangeExtension(shapefile, ".shp");
        string shx = Path.ChangeExtension(shapefile, ".shx");
        string dbf = Path.ChangeExtension(shapefile, ".dbf");
        foreach (string required in new[] { shp, shx, dbf })
            if (!File.Exists(required)) throw new FileNotFoundException("O conjunto do shapefile precisa conter .shp, .shx e .dbf.", required);

        using var shpStream = new FileStream(shp, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.RandomAccess);
        using var shxStream = new FileStream(shx, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.RandomAccess);
        using var dbfStream = new FileStream(dbf, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.RandomAccess);
        Span<byte> shpHeader = stackalloc byte[100];
        Span<byte> shxHeader = stackalloc byte[100];
        Span<byte> dbfHeader = stackalloc byte[32];
        if (shpStream.Length < 100 || shxStream.Length < 100 || dbfStream.Length < 33)
            throw new InvalidDataException("Um dos arquivos do shapefile está incompleto.");
        shpStream.ReadExactly(shpHeader); shxStream.ReadExactly(shxHeader); dbfStream.ReadExactly(dbfHeader);
        long declaredShpLength = BinaryPrimitives.ReadInt32BigEndian(shpHeader[24..28]) * 2L;
        long declaredShxLength = BinaryPrimitives.ReadInt32BigEndian(shxHeader[24..28]) * 2L;
        if (BinaryPrimitives.ReadInt32BigEndian(shpHeader[..4]) != 9994
            || BinaryPrimitives.ReadInt32BigEndian(shxHeader[..4]) != 9994
            || declaredShpLength != shpStream.Length || declaredShxLength != shxStream.Length
            || (shxStream.Length - 100) % 8 != 0
            || !shpHeader[32..36].SequenceEqual(shxHeader[32..36]))
            throw new InvalidDataException("Cabeçalhos .shp/.shx inconsistentes ou comprimento declarado inválido.");

        long featureCount = (shxStream.Length - 100) / 8;
        int dbfRecords = BinaryPrimitives.ReadInt32LittleEndian(dbfHeader[4..8]);
        int dbfHeaderLength = BinaryPrimitives.ReadUInt16LittleEndian(dbfHeader[8..10]);
        int dbfRecordLength = BinaryPrimitives.ReadUInt16LittleEndian(dbfHeader[10..12]);
        if (dbfRecords < 0 || dbfHeaderLength < 33 || dbfRecordLength < 1
            || dbfHeaderLength + (long)dbfRecords * dbfRecordLength > dbfStream.Length
            || dbfRecords != featureCount)
            throw new InvalidDataException($"A contagem de registros não confere: {featureCount:N0} feições no índice .shx e {dbfRecords:N0} registros no .dbf.");

        shxStream.Position = 100;
        Span<byte> entry = stackalloc byte[8];
        Span<byte> recordHeader = stackalloc byte[8];
        long previousEnd = 100;
        for (long i = 0; i < featureCount; i++)
        {
            shxStream.ReadExactly(entry);
            long offset = BinaryPrimitives.ReadInt32BigEndian(entry[..4]) * 2L;
            long contentLength = BinaryPrimitives.ReadInt32BigEndian(entry[4..8]) * 2L;
            if (offset < previousEnd || contentLength < 4 || offset + 8 + contentLength > shpStream.Length)
                throw new InvalidDataException($"O índice .shx aponta para uma feição inválida na posição {i + 1:N0}.");
            shpStream.Position = offset;
            shpStream.ReadExactly(recordHeader);
            int recordNumber = BinaryPrimitives.ReadInt32BigEndian(recordHeader[..4]);
            int recordLength = BinaryPrimitives.ReadInt32BigEndian(recordHeader[4..8]);
            if (recordNumber != i + 1 || recordLength * 2L != contentLength)
                throw new InvalidDataException($"O registro {i + 1:N0} do .shp não corresponde à entrada do índice .shx.");
            previousEnd = offset + 8 + contentLength;
        }
    }

    private async Task CopyPathsToProject(IEnumerable<string> sourcePaths, bool useContentNames = false)
    {
        if (Session.FilePath.Length == 0)
            throw new InvalidOperationException("Salve o projeto antes de copiar dados para ele.");
        var sources = sourcePaths.Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(IsSupportedProjectCopySource)
            .Select(path => (Path: Path.GetFullPath(path),
                Name: useContentNames && Session.Files.Contains(path, StringComparer.OrdinalIgnoreCase)
                    ? Session.ContentName(path)
                    : Path.GetFileName(path)))
            .ToArray();
        if (sources.Length == 0)
            throw new InvalidOperationException("Nenhum dos itens selecionados é uma planilha, um shapefile ou um raster aceito.");

        string work = Session.ProjectWorkFolder();
        string stageFolder = Path.Combine(work, "copy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stageFolder);
        string assetFolder = Path.Combine(Path.GetDirectoryName(Session.FilePath)!,
            Path.GetFileNameWithoutExtension(Session.FilePath) + "_camadas");
        var temporaryExcelOptions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var tableResults = new List<TableResult>();
        var copiedAssets = new List<(string Source, string Path)>();
        var publishedAssetFiles = new List<string>();
        var filesBeforeCopy = Session.Files.ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool tableCommitCompleted = false;
        try
        {
            var usedTableNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var source in sources.Where(source => Session.IsTabular(source.Path)
                && !Session.IsManagedTable(source.Path)))
            {
                string sheet;
                int headerRow;
                if (Session.Files.Contains(source.Path, StringComparer.OrdinalIgnoreCase))
                {
                    var settings = Session.ExcelOptions(source.Path);
                    sheet = settings.S("sheet");
                    headerRow = (int)settings.N("header_row", 1);
                }
                else if (Session.IsSpreadsheet(source.Path))
                {
                    if (!await ExcelSelectionDialog.Configure(this, Session, source.Path))
                        throw new OperationCanceledException("Cópia cancelada durante a seleção da worksheet.");
                    temporaryExcelOptions.Add(source.Path);
                    var settings = Session.ExcelOptions(source.Path);
                    sheet = settings.S("sheet");
                    headerRow = (int)settings.N("header_row", 1);
                }
                else
                {
                    var settings = Session.ExcelOptions(source.Path);
                    sheet = settings.S("sheet");
                    if (sheet.Length == 0) sheet = TableStore.Tables(source.Path).FirstOrDefault() ?? "";
                    headerRow = 1;
                }

                string stem = TableTools.SuggestedName(Path.GetFileNameWithoutExtension(source.Name));
                string candidate = stem;
                for (int suffix = 2; !usedTableNames.Add(candidate); suffix++) candidate = $"{stem}_{suffix}";
                tableResults.Add(await Task.Run(() => TableTools.Import(
                    new TableSource(Session.Resolve(source.Path), sheet, headerRow), stageFolder,
                    candidate)));
            }

            Directory.CreateDirectory(assetFolder);
            var usedAssetStems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var source in sources.Where(source => IsGisLayer(source.Path)))
            {
                string sourceStem = Path.GetFileNameWithoutExtension(source.Path);
                string displayStem = TableTools.SuggestedName(Path.GetFileNameWithoutExtension(source.Name));
                string extension = Path.GetExtension(source.Path);
                string destinationStem = displayStem;
                for (int suffix = 2; !AssetBundleIsAvailable(assetFolder, destinationStem, extension, usedAssetStems); suffix++)
                    destinationStem = $"{displayStem}_{suffix}";
                usedAssetStems.Add(destinationStem + "\0" + extension);
                string target = Path.Combine(assetFolder, destinationStem + extension);
                CopyAssetBundle(source.Path, target);
                foreach (string copied in AssetBundlePaths(target)) publishedAssetFiles.Add(copied);
                copiedAssets.Add((source.Path, target));
            }

            if (tableResults.Count > 0)
            {
                await Session.AddTableResults(tableResults);
                tableCommitCompleted = true;
            }

            foreach (var (source, target) in copiedAssets)
            {
                if (!Session.Files.Contains(target, StringComparer.OrdinalIgnoreCase))
                    Session.Meta.Arr("files").Add(JsonValue.Create(target));
                CopyLayerMetadata(source, target);
                string? mapId = GisMapForLayer(source);
                if (mapId != null && FindGisMap(mapId) is JsonObject map)
                {
                    if (!map.Arr("layers").Any(layer => string.Equals(layer?.GetValue<string>(), target, StringComparison.OrdinalIgnoreCase)))
                        map.Arr("layers").Add(JsonValue.Create(target));
                }
                else EnsureGisMapForLayer(target);
                foreach (var group in Session.Meta.Arr("content_groups").OfType<JsonObject>().Where(group => group.S("type") == "vector"))
                    if (group.Arr("paths").Any(item => string.Equals(item?.GetValue<string>(), source, StringComparison.OrdinalIgnoreCase))
                        && !group.Arr("paths").Any(item => string.Equals(item?.GetValue<string>(), target, StringComparison.OrdinalIgnoreCase)))
                        group.Arr("paths").Add(JsonValue.Create(target));
                sourceAvailability.Remove(target);
            }
            if (copiedAssets.Count > 0 || tableResults.Count > 0) Session.Touch();
        }
        catch
        {
            if (!tableCommitCompleted)
                foreach (string path in publishedAssetFiles)
                    if (File.Exists(path)) File.Delete(path);
            throw;
        }
        finally
        {
            foreach (string path in temporaryExcelOptions)
                if (!Session.Files.Contains(path, StringComparer.OrdinalIgnoreCase))
                    for (int index = Session.Meta.Arr("file_options").Count - 1; index >= 0; index--)
                        if (string.Equals(Session.Meta.Arr("file_options")[index].S("path"), path, StringComparison.OrdinalIgnoreCase))
                            Session.Meta.Arr("file_options").RemoveAt(index);
            if (Directory.Exists(stageFolder)) Directory.Delete(stageFolder, recursive: true);
        }

        string[] added = Session.Files.Where(path => !filesBeforeCopy.Contains(path)).ToArray();
        foreach (string path in added) sourceAvailability.Remove(path);
        RefreshTree();
        RevealAddedContents(added);
        var lastMappedAsset = copiedAssets.LastOrDefault(asset => GisMapForLayer(asset.Path) != null);
        if (lastMappedAsset.Path != null)
            await OpenGIS(GisMapForLayer(lastMappedAsset.Path)!, lastMappedAsset.Path);
        Log($"Cópia para o projeto concluída: {tableResults.Count:N0} tabela(s) e {copiedAssets.Count:N0} camada(s) GIS.");
    }

    private bool IsSupportedProjectCopySource(string path)
    {
        if (!File.Exists(path)) return false;
        string extension = Path.GetExtension(path);
        return Session.IsSpreadsheet(path)
            || extension.Equals(".shp", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".tif", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".tiff", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".asc", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".png", StringComparison.OrdinalIgnoreCase) && IsRasterPath(path)
            || TableStore.IsBank(path);
    }

    private static bool AssetBundleIsAvailable(string folder, string stem, string extension, HashSet<string> used)
    {
        string key = stem + "\0" + extension;
        if (used.Contains(key)) return false;
        string candidate = Path.Combine(folder, stem + extension);
        return AssetBundlePaths(candidate).All(path => !File.Exists(path));
    }

    private static IEnumerable<string> AssetBundlePaths(string destination)
    {
        yield return destination;
        string extension = Path.GetExtension(destination);
        string[] sidecars = extension.Equals(".shp", StringComparison.OrdinalIgnoreCase)
            ? ShapefileSidecars
            : RasterSidecars;
        string stem = Path.Combine(Path.GetDirectoryName(destination)!, Path.GetFileNameWithoutExtension(destination));
        foreach (string sidecar in sidecars) yield return stem + sidecar;
    }

    private static void CopyAssetBundle(string source, string destination)
    {
        string extension = Path.GetExtension(source);
        try
        {
            File.Copy(source, destination, overwrite: false);
            string[] sidecars = extension.Equals(".shp", StringComparison.OrdinalIgnoreCase)
                ? ShapefileSidecars
                : RasterSidecars;
            string sourceStem = Path.Combine(Path.GetDirectoryName(source)!, Path.GetFileNameWithoutExtension(source));
            string targetStem = Path.Combine(Path.GetDirectoryName(destination)!, Path.GetFileNameWithoutExtension(destination));
            foreach (string sidecar in sidecars)
            {
                string sidecarPath = sourceStem + sidecar;
                if (File.Exists(sidecarPath)) File.Copy(sidecarPath, targetStem + sidecar, overwrite: false);
            }
        }
        catch
        {
            foreach (string path in AssetBundlePaths(destination))
                if (File.Exists(path)) File.Delete(path);
            throw;
        }
    }

    private void CopyLayerMetadata(string source, string target)
    {
        foreach (string key in new[] { "gis_symbology", "gis_raster_symbology", "gis_layer_visibility", "gis_layer_epsg" })
        {
            JsonObject settings = Session.Meta.Obj(key);
            JsonNode? value = settings[source]?.DeepClone();
            if (value == null)
            {
                var pair = settings.FirstOrDefault(item => string.Equals(Session.Resolve(item.Key), Session.Resolve(source), StringComparison.OrdinalIgnoreCase));
                value = pair.Value?.DeepClone();
            }
            if (value != null) settings[target] = value;
        }
    }
}

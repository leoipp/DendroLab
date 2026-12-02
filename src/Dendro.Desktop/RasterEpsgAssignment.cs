using System.IO;
using Dendro.Core.Tabular;

namespace Dendro.Desktop;

internal sealed record RasterEpsgAssignmentResult(RasterMosaicOutput[] Outputs, string[] Skipped, string[] Errors);

internal static class RasterEpsgAssignment
{
    internal static RasterEpsgAssignmentResult Run(string[] inputs, string outputFolder, int epsg, bool replaceExisting,
        bool overwrite, IProgress<TableProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        if (inputs.Length == 0) throw new InvalidDataException("Selecione ao menos um GeoTIFF.");
        if (!IsSupportedEpsg(epsg)) throw new InvalidDataException("EPSG não suportado pelo mapa. Use 4326, 3857, UTM WGS84 (32601–32660/32701–32760) ou SIRGAS 2000 / UTM 18S–25S (31978–31985).");
        if (string.IsNullOrWhiteSpace(outputFolder)) throw new InvalidDataException("Selecione a pasta para salvar as cópias corrigidas.");
        string folder = Path.GetFullPath(outputFolder); Directory.CreateDirectory(folder);
        string[] fullInputs = inputs.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var outputs = new List<RasterMosaicOutput>(); var skipped = new List<string>(); var errors = new List<string>();
        for (int index = 0; index < fullInputs.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested(); string input = fullInputs[index];
            if (!File.Exists(input)) { errors.Add($"{Path.GetFileName(input)}: arquivo não encontrado."); continue; }
            if (Path.GetExtension(input) is not string extension
                || !(extension.Equals(".tif", StringComparison.OrdinalIgnoreCase) || extension.Equals(".tiff", StringComparison.OrdinalIgnoreCase)))
            { errors.Add($"{Path.GetFileName(input)}: selecione um GeoTIFF."); continue; }
            string target = Path.Combine(folder, Path.GetFileName(input));
            if (string.Equals(input, target, StringComparison.OrdinalIgnoreCase))
            { errors.Add($"{Path.GetFileName(input)}: escolha uma pasta de saída diferente da pasta original para preservar a fonte."); continue; }
            progress?.Report(new((double)index / fullInputs.Length * 90, $"Lendo {Path.GetFileName(input)}…"));
            string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp.tif";
            try
            {
                GeoTiffMetadata metadata = GeoTiffReader.ReadNumericRasterMetadata(input, allowMissingCrs: true);
                if (metadata.Epsg > 0 && !replaceExisting)
                { skipped.Add($"{Path.GetFileName(input)} (já tem EPSG:{metadata.Epsg})"); continue; }
                if (File.Exists(target) && !overwrite)
                { skipped.Add($"{Path.GetFileName(target)} (já existe na pasta de saída)"); continue; }
                var (grid, _) = GeoTiffReader.ReadNumericRaster(input, allowMissingCrs: true);
                AsciiGridGeoTiff.Write(temp, grid, epsg);
                File.Move(temp, target, overwrite);
                outputs.Add(new(target, grid.Width, grid.Height, grid.Bands, epsg));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or OverflowException)
            { errors.Add($"{Path.GetFileName(input)}: {ex.Message}"); }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        progress?.Report(new(100, "Atribuição de EPSG concluída."));
        return new(outputs.ToArray(), skipped.ToArray(), errors.ToArray());
    }

    internal static bool IsSupportedEpsg(int epsg) => epsg == 4326 || epsg == 3857
        || epsg is >= 32601 and <= 32660 or >= 32701 and <= 32760 or >= 31978 and <= 31985;
}

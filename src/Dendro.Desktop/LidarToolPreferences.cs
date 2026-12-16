using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;

namespace Dendro.Desktop;

internal static class LidarToolPreferences
{
    private static readonly string SettingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DENDRO", "lidar-tools.json");
    internal static JsonObject Current { get; private set; } = Load();

    private static JsonObject Load()
    {
        try { return JsonNode.Parse(File.ReadAllText(SettingsPath))?.AsObject() ?? new(); }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { return new(); }
    }

    internal static void Save(JsonObject settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        Dendro.Core.Configuration.ProjectStore.AtomicWrite(SettingsPath, temp => File.WriteAllText(temp, settings.ToJsonString()), true);
        Current = settings;
    }

    internal sealed class Editor : StackPanel
    {
        private readonly TextBox path = Ui.Input(Current.S("lastools_path"));
        internal Editor()
        {
            Margin = new Thickness(18);
            Children.Add(Ui.SectionTitle("Pré-processamento LiDAR"));
            var row = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 6, 0, 8) };
            var browse = Ui.IconButton("Selecionar pasta do LAStools", CommandIconKind.Folder, () =>
            {
                string? selected = Ui.PickFolder();
                if (selected != null) path.Text = Path.GetFullPath(selected);
            });
            browse.Margin = new Thickness(6, 0, 0, 0); DockPanel.SetDock(browse, Dock.Right); row.Children.Add(browse); row.Children.Add(path);
            Ui.Field(this, "Pasta bin do LAStools", row);
            Ui.AddHelp(this, "O pipeline usa executáveis externos do LAStools. Informe a pasta bin que contém lasinfo64.exe, lastile64.exe, lasnoise64.exe, lasground_new64.exe, las2dem64.exe, lasthin64.exe, lasgrid64.exe, lascanopy64.exe e las2txt64.exe. O caminho fica salvo neste computador, não no arquivo do projeto.");
            Children.Add(Ui.Text("As etapas de desvio padrão e média cúbica usam o processamento interno em C#. A conversão ASCII para GeoTIFF também é interna (float32, sem compressão)."));
        }
        internal JsonObject Read() => new() { ["lastools_path"] = path.Text.Trim() };
    }
}

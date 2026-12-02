using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;

namespace Dendro.Desktop;

internal sealed record RasterDisplayStyle(string Palette = "Viridis", double? Minimum = null, double? Maximum = null);

internal static class RasterDisplayStyleStore
{
    internal static RasterDisplayStyle Load(ProjectSession session, string path)
    {
        string key = session.Files.FirstOrDefault(item => string.Equals(session.Resolve(item), session.Resolve(path), StringComparison.OrdinalIgnoreCase)) ?? path;
        try { return session.Meta.Obj("gis_raster_symbology")[key]?.Deserialize<RasterDisplayStyle>() ?? new(); }
        catch (JsonException) { return new(); }
    }

    internal static void Save(ProjectSession session, string path, RasterDisplayStyle style)
    {
        string key = session.Files.FirstOrDefault(item => string.Equals(session.Resolve(item), session.Resolve(path), StringComparison.OrdinalIgnoreCase)) ?? path;
        session.Meta.Obj("gis_raster_symbology")[key] = JsonSerializer.SerializeToNode(style);
        session.Touch();
    }
}

internal static class RasterDisplayStyleDialog
{
    private static readonly string[] Palettes = ["Viridis", "Azul–amarelo–vermelho", "Cinza"];

    internal static RasterDisplayStyle? Show(Window owner, string path, RasterDisplayStyle current)
    {
        var minimum = Ui.Input(current.Minimum?.ToString("G17", CultureInfo.InvariantCulture) ?? "");
        var maximum = Ui.Input(current.Maximum?.ToString("G17", CultureInfo.InvariantCulture) ?? "");
        var palette = Ui.Combo(Palettes, Palettes.Contains(current.Palette) ? current.Palette : Palettes[0]);
        var form = new StackPanel { Margin = new Thickness(16) };
        form.Children.Add(Ui.Text(Path.GetFileName(path), 15));
        Ui.Field(form, "Rampa de cores", palette);
        Ui.Field(form, "Mínimo (vazio = mínimo válido do raster)", minimum);
        Ui.Field(form, "Máximo (vazio = máximo válido do raster)", maximum);
        Ui.AddHelp(form, "Os pixels válidos são mapeados do mínimo ao máximo escolhidos. No modo automático, usa os valores válidos mínimo e máximo do raster; NoData fica transparente.");

        Window? dialog = null;
        RasterDisplayStyle? result = null;
        var cancel = Ui.Button("Cancelar", () => dialog!.DialogResult = false, Ui.ActionEmphasis.Secondary, size: Ui.ActionSize.Small);
        var apply = Ui.Button("Aplicar", () => { }, Ui.ActionEmphasis.Primary);
        apply.Click += (_, _) =>
        {
            if (!TryRange(minimum.Text, out double? min) || !TryRange(maximum.Text, out double? max))
            {
                Ui.Alert("Faixa inválida", "Informe valores numéricos finitos ou deixe o campo vazio para usar o intervalo automático.", Ui.MessageTone.Warning);
                return;
            }
            if (min.HasValue && max.HasValue && min.Value >= max.Value)
            {
                Ui.Alert("Faixa inválida", "O mínimo precisa ser menor que o máximo.", Ui.MessageTone.Warning);
                return;
            }
            result = new RasterDisplayStyle(palette.SelectedItem?.ToString() ?? Palettes[0], min, max);
            dialog!.DialogResult = true;
        };
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        footer.Children.Add(cancel);
        footer.Children.Add(apply);
        form.Children.Add(footer);
        dialog = Ui.Dialog("Simbologia raster", Ui.Scroll(form), 500, 390);
        dialog.Owner = owner;
        dialog.ShowDialog();
        return result;
    }

    private static bool TryRange(string text, out double? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
            || !double.IsFinite(parsed)) return false;
        value = parsed;
        return true;
    }
}

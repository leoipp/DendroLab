using System.Data;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace Dendro.Desktop;

/// <summary>Copies selected table rows as tab-delimited text that Excel can paste.</summary>
internal static class DataGridClipboard
{
    internal static void Attach(DataGrid grid)
    {
        grid.ClipboardCopyMode = DataGridClipboardCopyMode.IncludeHeader;
        grid.PreviewKeyDown += (_, args) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            if (args.Key == Key.A)
            {
                grid.SelectAll();
                args.Handled = true;
            }
            else if (args.Key == Key.C && grid.SelectedItems.Count > 0)
            {
                CopyRows(grid);
                args.Handled = true;
            }
        };
    }

    private static void CopyRows(DataGrid grid)
    {
        try
        {
            var columns = grid.Columns
                .Where(column => column.Visibility == Visibility.Visible)
                .OrderBy(column => column.DisplayIndex)
                .ToArray();
            var selected = grid.SelectedItems.Cast<object>().ToHashSet();
            var rows = grid.Items.Cast<object>().Where(selected.Contains).ToArray();
            if (columns.Length == 0 || rows.Length == 0) return;

            var lines = new List<string>(rows.Length + 1)
            {
                string.Join('\t', columns.Select(column => Clean(column.Header?.ToString() ?? "")))
            };
            foreach (object row in rows)
                lines.Add(string.Join('\t', columns.Select(column => Clean(GetValue(column, row)))));

            Clipboard.SetText(string.Join("\r\n", lines), TextDataFormat.UnicodeText);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"Não foi possível copiar as linhas selecionadas.\n\n{ex.Message}",
                "DendroLab",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private static string GetValue(DataGridColumn column, object row)
    {
        BindingBase? bindingBase = column switch
        {
            DataGridBoundColumn bound => bound.Binding,
            DataGridTemplateColumn template => template.ClipboardContentBinding,
            _ => null,
        };
        if (bindingBase is not Binding binding || string.IsNullOrWhiteSpace(binding.Path?.Path))
            return "";

        string path = binding.Path.Path;
        object? value = row switch
        {
            DataRowView dataRow => dataRow.Row.Table.Columns.Contains(path) ? dataRow[path] : null,
            _ => ResolveProperty(row, path),
        };
        if (value is null or DBNull) return "";
        if (!string.IsNullOrEmpty(binding.StringFormat))
        {
            try { return string.Format(CultureInfo.CurrentCulture, binding.StringFormat, value); }
            catch (FormatException) { }
        }
        return Convert.ToString(value, CultureInfo.CurrentCulture) ?? "";
    }

    private static object? ResolveProperty(object row, string path)
    {
        object? current = row;
        foreach (string segment in path.Split('.'))
        {
            if (current is null) return null;
            if (current is DataRowView dataRow)
            {
                current = dataRow.Row.Table.Columns.Contains(segment) ? dataRow[segment] : null;
                continue;
            }
            PropertyInfo? property = current.GetType().GetProperty(segment);
            current = property?.GetValue(current);
        }
        return current;
    }

    private static string Clean(string value) => value
        .Replace('\t', ' ')
        .Replace("\r\n", " ")
        .Replace('\r', ' ')
        .Replace('\n', ' ');
}

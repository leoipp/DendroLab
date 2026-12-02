using System.Collections;
using System.ComponentModel;
using System.Data;
using System.Windows.Controls;
using System.Windows.Data;
using Dendro.Core.Configuration;
using Dendro.Core.Spreadsheets;

namespace Dendro.Desktop;

internal static class TableGridExport
{
    internal static async Task Export(MainWindow owner, DataGrid grid, string fileName, IEnumerable? source = null)
    {
        var rows = (source ?? grid.ItemsSource as IEnumerable
            ?? throw new InvalidOperationException("A tabela não contém dados para exportar.")).Cast<object>().ToArray();
        var columns = grid.Columns
            .Where(column => column.Visibility == System.Windows.Visibility.Visible)
            .Select(column => (Header: column.Header?.ToString() ?? "Coluna", Path: (column as DataGridBoundColumn)?.Binding is Binding binding
                ? binding.Path?.Path
                : null))
            .Where(column => !string.IsNullOrWhiteSpace(column.Path))
            .ToArray();
        if (columns.Length == 0)
            throw new InvalidOperationException("A tabela não contém dados para exportar.");
        if (rows.Length == 0) return;

        var table = new Dendro.Core.Spreadsheets.DataTable(columns.Select(column => column.Header));
        foreach (object item in rows)
        {
            var values = new object?[columns.Length];
            for (int index = 0; index < columns.Length; index++)
            {
                string member = columns[index].Path!;
                values[index] = item is DataRowView dataRow && dataRow.Row.Table.Columns.Contains(member)
                    ? dataRow[member]
                    : TypeDescriptor.GetProperties(item).Find(member, false)?.GetValue(item);
            }
            table.Add(values);
        }

        string? path = Ui.SaveFile("Planilha Excel|*.xlsx", fileName);
        if (path == null) return;
        var cancellation = owner.OperationCancellation;
        owner.StartTableOperation("Exportando tabela…");
        await Task.Run(() => ProjectStore.AtomicWrite(path,
            temporary => WorkbookWriter.Write(temporary, [new("Resultados", table)]), true), cancellation);
        owner.Log("Tabela exportada em XLSX: " + path);
    }
}

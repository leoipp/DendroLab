using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Dendro.Core.Regression;

namespace Dendro.Desktop;

internal sealed class SavedRegressionCatalogView : DockPanel, IDisposable, IContextRibbonActions
{
    private sealed record Row(SavedRegressionModel Model)
    {
        public string Id => Model.Id;
        public string Name => Model.Name;
        public string Predictors => Model.Predictors + "P";
        public string Formula => Model.Formula;
        public string Coefficients => string.Join("; ", Model.Coefficients.Select((value, index) => $"b{index}={value:G8}"));
        public string SourcePredictors => string.Join(", ", Model.SourcePredictors.Select((value, index) => $"X{index + 1}={value}"));
    }

    private readonly MainWindow owner;
    private readonly ProjectSession session;
    private readonly DataGrid grid = new();
    private readonly Button remove;
    private readonly Button export;
    private readonly TextBlock status = Ui.Text("");
    private readonly StackPanel ribbonActions = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private Row[] rows = [];
    private bool disposed;
    public bool UseRibbonActions => true;
    public string RibbonTabHeader => "Tabela";

    internal SavedRegressionCatalogView(MainWindow owner, ProjectSession session)
    {
        this.owner = owner;
        this.session = session;
        session.Changed += SessionChanged;
        LastChildFill = true;
        Background = System.Windows.Media.Brushes.White;

        grid.AutoGenerateColumns = false;
        grid.IsReadOnly = true;
        grid.CanUserAddRows = false;
        grid.SelectionMode = DataGridSelectionMode.Extended;
        grid.SelectionUnit = DataGridSelectionUnit.FullRow;
        grid.MinColumnWidth = 75;
        grid.EnableColumnVirtualization = false;
        grid.RowHeight = 32;
        grid.Columns.Add(Column("ID", nameof(Row.Id), 135));
        grid.Columns.Add(Column("Regressão", nameof(Row.Name), 190));
        grid.Columns.Add(Column("Variáveis", nameof(Row.Predictors), 80));
        grid.Columns.Add(Column("Coeficientes", nameof(Row.Coefficients), 200));
        grid.Columns.Add(Column("Fórmula", nameof(Row.Formula), new DataGridLength(1, DataGridLengthUnitType.Star)));
        grid.Columns.Add(Column("Preditores originais", nameof(Row.SourcePredictors), 220));
        grid.SelectionChanged += (_, _) => UpdateActions();
        var refresh = ContextRibbonActions.Action(owner, "Atualizar catálogo", CommandIconKind.Restore, Refresh);
        remove = ContextRibbonActions.Action(owner, "Excluir selecionados", CommandIconKind.Remove, () => _ = owner.Execute(RemoveSelected));
        export = ContextRibbonActions.Action(owner, "Exportar", CommandIconKind.Export,
            () => _ = owner.Execute(() => TableGridExport.Export(owner, grid, "Regressoes_salvas.xlsx", rows)));

        ribbonActions.Children.Add(ContextRibbonActions.Group(owner, "Catálogo", refresh, remove, export));

        status.Margin = new Thickness(8, 4, 8, 8);
        DockPanel.SetDock(status, Dock.Bottom);
        Children.Add(status);
        Children.Add(grid);

        Refresh();
    }

    private static DataGridTextColumn Column(string header, string binding, double width) =>
        new() { Header = header, Binding = new Binding(binding), Width = width };

    private static DataGridTextColumn Column(string header, string binding, DataGridLength width) =>
        new() { Header = header, Binding = new Binding(binding), Width = width };

    public void AttachRibbonActions(Panel target) => ContextRibbonActions.Attach(ribbonActions, target);
    public void DetachRibbonActions() => ContextRibbonActions.Detach(ribbonActions);

    private void Refresh()
    {
        var catalog = session.Meta.Arr(RegressionApplication.StorageKey);
        RegressionApplication.ValidateCatalog(catalog);
        rows = catalog.OfType<JsonObject>()
            .Reverse()
            .Select(item => new Row(RegressionApplication.Read(item)))
            .ToArray();
        status.Text = rows.Length == 0
            ? "Nenhuma regressão salva. Salve um ajuste pelo menu de contexto do resultado de Ajuste de regressão."
            : $"{rows.Length:N0} regressão(ões) no catálogo do projeto.";
        grid.ItemsSource = rows;
        export.IsEnabled = rows.Length > 0;
        UpdateActions();
    }

    private void SessionChanged()
    {
        if (disposed) return;
        if (Dispatcher.CheckAccess()) Refresh();
        else Dispatcher.BeginInvoke(Refresh);
    }

    private async Task RemoveSelected()
    {
        var selected = grid.SelectedItems.OfType<Row>().ToArray();
        if (selected.Length == 0) return;
        string names = string.Join(", ", selected.Take(3).Select(row => row.Name));
        string suffix = selected.Length > 3 ? $" e mais {selected.Length - 3:N0}" : "";
        if (!Ui.Confirm("Excluir regressões salvas",
            $"Excluir {selected.Length:N0} regressão(ões) do catálogo e da ferramenta Aplicar regressões?\n\n{names}{suffix}",
            "Excluir", destructive: true)) return;

        var ids = selected.Select(row => row.Id).ToHashSet(StringComparer.Ordinal);
        var catalog = session.Meta.Arr(RegressionApplication.StorageKey);
        int removed = 0;
        for (int index = catalog.Count - 1; index >= 0; index--)
        {
            if (catalog[index] is JsonObject model && ids.Contains(model.S("id")))
            {
                catalog.RemoveAt(index);
                removed++;
            }
        }
        if (removed > 0) session.Touch();
        Refresh();
        status.Text = removed == 0
            ? "Nenhuma regressão selecionada foi encontrada no catálogo atual. Atualize a lista."
            : $"{removed:N0} regressão(ões) excluída(s) do catálogo em memória. Salve o projeto para persistir a alteração.";
        await Task.CompletedTask;
    }

    private void UpdateActions() => remove.IsEnabled = grid.SelectedItems.Count > 0;

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        session.Changed -= SessionChanged;
    }
}

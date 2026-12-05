using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Collections.ObjectModel;
using System.Data;
using System.Text.Json.Nodes;
using System.Windows.Input;
using Dendro.Core.Tabular;

namespace Dendro.Desktop;

/// <summary>Bounded table preview; database pages use the row index.</summary>
internal sealed class TableBrowser : DockPanel, IDisposable, IContextRibbonActions
{
    private sealed record Clause(TableFilter Filter, string Label);
    private static readonly (string Label, FilterOperator Operator)[] Operators = [
        ("Igual a", FilterOperator.Equal), ("Diferente de", FilterOperator.NotEqual), ("Contém", FilterOperator.Contains),
        ("Começa com", FilterOperator.StartsWith), ("Termina com", FilterOperator.EndsWith), ("Maior que", FilterOperator.Greater), ("Maior ou igual a", FilterOperator.GreaterOrEqual),
        ("Menor que", FilterOperator.Less), ("Menor ou igual a", FilterOperator.LessOrEqual), ("Está vazio", FilterOperator.Empty), ("Não está vazio", FilterOperator.NotEmpty)];
    private readonly ObservableCollection<Clause> clauses = new();
    private readonly Button export;
    private FilteredTable? filtered;
    private TableSort? sort;
    private IReadOnlySet<long>? includedSourceRows;
    internal event Action<long[]>? RowsSelected;
    private bool syncingSelection;
    private long[] linkedSelection=[];
    internal IEnumerable<long> ViewSourceRows()=>filtered?.SourceRowNumbers()??Enumerable.Range(0,checked((int)Total)).Select(i=>(long)source.HeaderRow+i+1);
    internal async Task SetIncludedSourceRows(IEnumerable<long> rows)
    {
        var included = await Task.Run(() => rows.ToHashSet());
        var update = Dispatcher.InvokeAsync(() =>
        {
            includedSourceRows = included;
            return ApplyFilters(clauses.ToArray());
        });
        await await update.Task;
    }
    internal void SelectSourceRows(IEnumerable<long> rows)
    {
        linkedSelection=rows.ToArray();if(grid.Content is not DataGrid table||displayedPage==null)return;
        var ids=linkedSelection.ToHashSet();syncingSelection=true;
        try {table.SelectedItems.Clear();foreach(DataRowView row in table.Items){int index=row.Row.Table.Rows.IndexOf(row.Row);long id=displayedPage.SourceRows.Length>index?displayedPage.SourceRows[index]:source.HeaderRow+Offset+index+1;if(ids.Contains(id))table.SelectedItems.Add(row);}}
        finally {syncingSelection=false;}
    }
    private CompactTable? version;
    private FilteredPage? displayedPage;
    private readonly Button deleteSelected, deleteFiltered;
    internal Button DeleteSelectedButton => deleteSelected;
    internal Button DeleteFilteredButton => deleteFiltered;
    private readonly TextBlock selectionCaption = Ui.Text("");
    private readonly Button filterAction;
    internal Func<long, Task<bool>>? DeleteConfirmation { get; set; }
    internal Func<string[], Task<string[]?>>? ColumnRemovalSelection { get; set; }
    private bool CanEdit => !readOnly && Path.GetExtension(source.Path).Equals(".dlb", StringComparison.OrdinalIgnoreCase) && source.HeaderRow == 1
        && !owner.Session.IsHistoricalTable(exportReference ?? owner.Session.ProjectReference(source.Path));
    private readonly MainWindow owner;
    private readonly TableSource source;
    private readonly string? exportReference;
    private readonly bool readOnly;
    private readonly bool useRibbonActions;
    public bool UseRibbonActions => useRibbonActions;
    public string RibbonTabHeader => "Tabela";
    private Action? releaseSource;
    private readonly ContentControl grid = new();
    private readonly TextBlock caption = Ui.Text("");
    private readonly Button previous,
        next;
    private readonly StackPanel bar;
    internal long Offset { get; private set; }
    internal long Total { get; private set; }

    public TableBrowser(MainWindow owner, TableSource source, string? exportReference = null, bool readOnly = false, Action? releaseSource = null, bool selectionOnly = false, bool useRibbonActions = false)
    {
        this.owner = owner;
        this.source = source;
        this.exportReference = exportReference;
        this.readOnly = readOnly; this.releaseSource = releaseSource;
        this.useRibbonActions = useRibbonActions;
        Background = Brushes.White;
        ToolTip = "Use Filtrar para definir condições. Clique no cabeçalho para ordenar; o botão direito oferece formatos e ações de coluna.";
        bar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        previous = Ui.IconButton(
            "Página anterior",
            CommandIconKind.ArrowLeft,
            () => { _ = owner.Execute(() => Load(Math.Max(0, Offset - 500))); }
        );
        next = Ui.IconButton(
            "Próxima página",
            CommandIconKind.ArrowRight,
            () => { _ = owner.Execute(() => Load(Offset + 500)); }
        );
        foreach (var button in new[] { previous, next })
        {
            if (button.Content is CommandIcon icon)
            {
                icon.Width = CommandIcon.CompactSize;
                icon.Height = CommandIcon.CompactSize;
            }
            button.Width = button.MinWidth = 26;
            button.Height = button.MinHeight = 24;
            button.Padding = new Thickness(3);
            button.Margin = new Thickness(1);
        }
        caption.Margin = new Thickness(6, 3, 6, 3);
        caption.VerticalAlignment = VerticalAlignment.Center;
        var navigation = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        navigation.Children.Add(previous);
        navigation.Children.Add(caption);
        navigation.Children.Add(next);
        deleteSelected = Ui.IconButton("Excluir selecionadas…", CommandIconKind.Remove, () => { _ = owner.Execute(async () => { await DeleteRows(false); UpdateDeleteButtons(); }); });
        deleteFiltered = Ui.IconButton("Excluir filtradas…", CommandIconKind.Remove, () => { _ = owner.Execute(async () => { await DeleteRows(true); UpdateDeleteButtons(); }); });
        filterAction = TableAction("Filtrar…", () => ShowFilterDialog());
        var generateColumnAction = TableAction("Gerar coluna…", () => { _ = owner.Execute(async () =>
        {
            string path = exportReference ?? owner.Session.ProjectReference(source.Path);
            owner.Session.SetExcel(path, source.Table, source.HeaderRow);
            await owner.OpenTableTool(false, path, true);
        }); });
        var selectionAction = TableAction("Seleção ▾", () =>
        {
            var menu = new ContextMenu();
            void Item(string text, Action action)
            {
                var item = new MenuItem { Header = text };
                item.Click += (_, _) => action(); menu.Items.Add(item);
            }
            Item("Selecionar página atual", () => { if (grid.Content is DataGrid table) table.SelectAll(); });
            Item("Inverter seleção na página", () =>
            {
                if (grid.Content is not DataGrid table) return;
                var selected = table.SelectedItems.Cast<object>().ToHashSet();
                table.SelectedItems.Clear();
                foreach (var row in table.Items) if (!selected.Contains(row)) table.SelectedItems.Add(row);
            });
            Item("Limpar seleção", () => { if (grid.Content is DataGrid table) table.UnselectAll(); });
            menu.IsOpen = true;
        });
        var copyAction = TableAction("Copiar", () =>
        {
            if (grid.Content is not DataGrid table) return;
            table.ClipboardCopyMode = DataGridClipboardCopyMode.IncludeHeader;
            ApplicationCommands.Copy.Execute(null, table);
        });
        var deleteMenu = TableAction("Excluir ▾", () =>
        {
            UpdateDeleteButtons();
            var menu = new ContextMenu();
            var selected = new MenuItem { Header = "Linhas selecionadas na página…", IsEnabled = deleteSelected.IsEnabled };
            selected.Click += async (_, _) => await owner.Execute(() => DeleteRows(false));
            var matching = new MenuItem { Header = $"Todas as {Total:N0} linhas filtradas…", IsEnabled = deleteFiltered.IsEnabled };
            matching.Click += async (_, _) => await owner.Execute(() => DeleteRows(true));
            menu.Items.Add(selected); menu.Items.Add(matching); menu.IsOpen = true;
        });
        deleteMenu.IsEnabled = CanEdit;
        deleteMenu.ToolTip = CanEdit
            ? "Excluir as linhas selecionadas nesta página ou todas as linhas do filtro."
            : "A exclusão requer uma tabela DLB editável no banco do projeto.";
        export = TableAction("Exportar…", () => { _ = owner.Execute(Export); });
        export.ToolTip = "Exportar a tabela completa ou o resultado filtrado.";
        var refreshAction = TableAction("Atualizar", () => { _ = owner.Execute(() => ApplyFilters(clauses.ToArray())); });
        if (useRibbonActions)
        {
            bar.Children.Add(RibbonActionGroup("Dados", filterAction, generateColumnAction));
            bar.Children.Add(RibbonSeparator());
            bar.Children.Add(RibbonActionGroup("Seleção", selectionAction, copyAction));
            if (!selectionOnly)
            {
                bar.Children.Add(RibbonSeparator());
                bar.Children.Add(RibbonActionGroup("Edição", deleteMenu));
            }
            bar.Children.Add(RibbonSeparator());
            bar.Children.Add(RibbonActionGroup("Exportação", export));
            bar.Children.Add(RibbonSeparator());
            bar.Children.Add(RibbonActionGroup("Tabela", refreshAction));
        }
        else
        {
            bar.Children.Add(filterAction);
            bar.Children.Add(generateColumnAction);
            bar.Children.Add(selectionAction);
            bar.Children.Add(copyAction);
            if (!selectionOnly) bar.Children.Add(deleteMenu);
            bar.Children.Add(export);
            bar.Children.Add(refreshAction);
        }
        var footer = new DockPanel { Margin = new Thickness(8, 2, 8, 2) };
        DockPanel.SetDock(navigation, Dock.Right);
        footer.Children.Add(navigation);
        selectionCaption.VerticalAlignment = VerticalAlignment.Center;
        footer.Children.Add(selectionCaption);
        SetDock(footer, Dock.Bottom);
        Children.Add(footer);
        if (!useRibbonActions)
        {
            var toolbar = new DockPanel { Margin = new Thickness(4, 1, 4, 3), LastChildFill = true };
            toolbar.Children.Add(new ScrollViewer
            {
                Content = bar,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                CanContentScroll = false,
            });
            SetDock(toolbar, Dock.Top);
            Children.Add(toolbar);
        }
        Children.Add(grid);
    }

    internal void AddToolbarAction(UIElement action)
    {
        bar.Children.Add(action);
    }

    public void AttachRibbonActions(Panel target)
    {
        DetachRibbonActions();
        target.Children.Add(bar);
    }

    public void DetachRibbonActions()
    {
        if (bar.Parent is Panel panel)
            panel.Children.Remove(bar);
        else if (bar.Parent is ContentControl content && ReferenceEquals(content.Content, bar))
            content.Content = null;
    }

    private Task AddFilter(string column, ComboBox filterOperator, TextBox filterValue)
    {
        var operation = Operators[filterOperator.SelectedIndex];
        var filter = new TableFilter(column, operation.Operator, filterValue.Text);
        string label = column + " · " + operation.Label + (operation.Operator is not (FilterOperator.Empty or FilterOperator.NotEmpty) ? " · " + filterValue.Text : "");
        return ApplyFilters(clauses.Append(new Clause(filter, label)).ToArray());
    }

    private Button TableAction(string label, Action action)
    {
        var button = Ui.Button(label, action);
        SetTableActionContent(button, label);
        if (useRibbonActions)
        {
            if (owner.TryFindResource("RibbonCommand") is Style style) button.Style = style;
            button.MinWidth = 94;
            button.MinHeight = 64;
            button.Padding = new Thickness(8, 4, 8, 4);
            button.Margin = new Thickness(3);
            button.HorizontalAlignment = HorizontalAlignment.Center;
        }
        else
        {
            button.MinWidth = 0; button.Height = button.MinHeight = 28;
            button.Padding = new Thickness(8, 2, 8, 2); button.Margin = new Thickness(1);
        }
        button.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        ToolTipService.SetShowOnDisabled(button, true);
        return button;
    }

    private void SetTableActionContent(Button button, string label)
    {
        var kind = TableActionIcon(label);
        button.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        if (useRibbonActions)
        {
            button.Content = label;
            button.Tag = kind;
            return;
        }

        var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(new CommandIcon { Kind = kind, Width = CommandIcon.MenuSize, Height = CommandIcon.MenuSize, Margin = new Thickness(0, 0, 5, 0) });
        content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        button.Content = content;
    }

    private static CommandIconKind TableActionIcon(string label) => label.StartsWith("Filtrar") ? CommandIconKind.Filter
            : label.StartsWith("Gerar") ? CommandIconKind.CalculateColumn
            : label.StartsWith("Seleção") ? CommandIconKind.SelectRows
            : label.StartsWith("Copiar") ? CommandIconKind.Copy
            : label.StartsWith("Excluir") ? CommandIconKind.Remove
            : label.StartsWith("Exportar") ? CommandIconKind.Export
            : CommandIconKind.Updates;

    private StackPanel RibbonActionGroup(string label, params UIElement[] actions)
    {
        var group = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 2, 0) };
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var action in actions) buttons.Children.Add(action);
        group.Children.Add(buttons);
        var caption = new TextBlock { Text = label };
        if (owner.TryFindResource("RibbonGroupLabel") is Style style) caption.Style = style;
        group.Children.Add(caption);
        return group;
    }

    private static Border RibbonSeparator() => new()
    {
        Width = 1,
        Height = 78,
        Margin = new Thickness(6, 3, 6, 0),
        Background = new SolidColorBrush(Color.FromRgb(229, 235, 241)),
        VerticalAlignment = VerticalAlignment.Center,
    };

    private void ShowFilterDialog(string? initialColumn = null)
    {
        if (displayedPage == null) return;
        var form = Ui.Form();
        var columns = displayedPage.Page.Data.Rows[0].Select(c => c?.ToString() ?? "").ToArray();
        var column = Ui.Combo(columns, initialColumn);
        if (column.SelectedIndex < 0) column.SelectedIndex = 0;
        var operation = Ui.Combo(Operators.Select(o => o.Label)); operation.SelectedIndex = 0;
        var value = Ui.Input();
        var pending = new ObservableCollection<Clause>(clauses);
        bool draftAdded = false;
        var active = new ListBox { ItemsSource = pending, DisplayMemberPath = "Label", Height = 145 };
        form.Children.Add(Ui.Text("Filtrar tabela", 18));
        Ui.Field(form, "Coluna", column);
        Ui.Field(form, "Condição", operation);
        Ui.Field(form, "Valor", value);
        operation.SelectionChanged += (_, _) => value.IsEnabled = Operators[operation.SelectedIndex].Operator is not (FilterOperator.Empty or FilterOperator.NotEmpty);
        value.TextChanged += (_, _) => draftAdded = false;
        column.SelectionChanged += (_, _) => draftAdded = false;
        operation.SelectionChanged += (_, _) => draftAdded = false;
        form.Children.Add(Ui.Button("Adicionar condição", () =>
        {
            if (column.SelectedItem is not string name) return;
            var op = Operators[operation.SelectedIndex];
            pending.Add(new Clause(new TableFilter(name, op.Operator, value.Text), name + " · " + op.Label
                + (value.IsEnabled ? " · " + value.Text : "")));
            draftAdded = true;
        }));
        Ui.Field(form, "Condições combinadas por E · todas as páginas", active);
        var edits = new WrapPanel();
        edits.Children.Add(Ui.Button("Remover condição", () => { if (active.SelectedItem is Clause selected) pending.Remove(selected); }));
        edits.Children.Add(Ui.Button("Limpar condições", () => pending.Clear()));
        form.Children.Add(edits);
        var footer = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        var body = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom); body.Children.Add(footer); body.Children.Add(Ui.Scroll(form));
        var dialog = Ui.Dialog("Filtrar tabela", body, 560, 650);
        footer.Children.Add(Ui.Button("Cancelar", () => dialog.DialogResult = false));
        footer.Children.Add(Ui.Button("Aplicar", () =>
        {
            if (!draftAdded && (value.Text.Length > 0 || !value.IsEnabled) && column.SelectedItem is string name)
            {
                var op = Operators[operation.SelectedIndex];
                pending.Add(new Clause(new TableFilter(name, op.Operator, value.Text), name + " · " + op.Label + " · " + value.Text));
            }
            dialog.DialogResult = true;
        }));
        if (dialog.ShowDialog() == true) _ = owner.Execute(() => ApplyFilters(pending.ToArray()));
    }

    private async Task ApplyFilters(Clause[] nextFilters, TableSort? nextSort = null, bool updateSort = false)
    {
        var cancellation = owner.OperationCancellation;
        var order = updateSort ? nextSort : sort;
        var progress = owner.StartTableOperation(order == null ? "Filtrando a tabela completa…" : "Ordenando a tabela completa…");
        FilteredTable? replacement = null;
        try
        {
            bool editable = CanEdit;
            var nextVersion = editable ? await Task.Run(() => TableRowEditor.Version(source), cancellation) : null;
            if (nextFilters.Length > 0 || order != null || includedSourceRows != null)
                replacement = await Task.Run(() => FilteredTable.Create(source, nextFilters.Select(c => c.Filter).ToArray(), cancellation, progress, sort: order, includedSourceRows: includedSourceRows), cancellation);
            var nextPage = await Task.Run(() => replacement?.Page() ?? new FilteredPage(TableStore.Page(source), []), cancellation);
            cancellation.ThrowIfCancellationRequested();
            var previousFilter = filtered; filtered = replacement; replacement = null;
            version = nextVersion;
            sort = order;
            clauses.Clear(); foreach (var clause in nextFilters) clauses.Add(clause);
            ShowPage(nextPage);
            previousFilter?.Dispose();
        }
        finally { replacement?.Dispose(); }
    }

    private async Task Export()
    {
        await owner.Session.RefreshHistory(true);
        owner.Session.RequireApprovedExport(exportReference ?? owner.Session.ProjectReference(source.Path));
        string? path = Ui.SaveFile("Excel|*.xlsx|CSV|*.csv", "Tabela.xlsx");
        if (path == null) return;
        await Task.Run(() => Dendro.Core.Configuration.ProjectStore.AtomicWrite(path, temporary =>
        {
            using var cursor = new TableCursor(filtered?.Source ?? source);
            if (Path.GetExtension(path).Equals(".csv", StringComparison.OrdinalIgnoreCase))
            {
                using var writer = new StreamWriter(temporary, false, new System.Text.UTF8Encoding(true));
                string Cell(object? cell) => "\"" + TableCursor.Text(cell).Replace("\"", "\"\"") + "\"";
                writer.WriteLine(string.Join(";", cursor.Columns.Select(c => Cell(c))));
                foreach (var row in cursor.Rows()) writer.WriteLine(string.Join(";", row.Select(Cell)));
            }
            else
            {
                if (cursor.TotalRows.HasValue && !TableTools.FitsExcel(cursor.TotalRows.Value, cursor.Columns.Length))
                    throw new InvalidOperationException("A tabela ultrapassa o limite do Excel. Exporte em CSV.");
                StreamingExcelWriter.Write(temporary, cursor.Columns, cursor.Rows());
            }
        }, true));
        owner.Log("Tabela exportada: " + path);
    }

    internal async Task Load(long offset = 0)
    {
        if (filtered == null && CanEdit) version = await Task.Run(() => TableRowEditor.Version(source));
        var page = await Task.Run(() => filtered?.Page(offset) ?? new FilteredPage(TableStore.Page(source, offset), []));
        ShowPage(page);
    }

    private void ShowPage(FilteredPage result)
    {
        var page = result.Page;
        displayedPage = result;
        Offset = page.Offset;
        Total = page.Total;
        var table = Ui.Grid(page.Data.ToJson());
        // Each header contains a filter button and Popup. Recycling those header visuals
        // during horizontal column virtualization can detach/rebind the wrong header.
        table.EnableColumnVirtualization = false;
        table.SelectionMode = DataGridSelectionMode.Extended;
        table.SelectionUnit = DataGridSelectionUnit.FullRow;
        table.CanUserDeleteRows = false;
        table.IsReadOnly = true;
        table.SelectionChanged += (_, _) =>
        {
            UpdateDeleteButtons();if(syncingSelection)return;
            var rows=table.SelectedItems.OfType<DataRowView>().Select(r=>{int i=r.Row.Table.Rows.IndexOf(r.Row);return result.SourceRows.Length>i?result.SourceRows[i]:source.HeaderRow+Offset+i+1;}).ToArray();
            linkedSelection=rows;RowsSelected?.Invoke(rows);
        };
        table.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key != Key.Delete || !CanEdit) return;
            e.Handled = true; await owner.Execute(() => DeleteRows(false)); UpdateDeleteButtons();
        };
        table.HeadersVisibility = DataGridHeadersVisibility.All;
        long SourceRow(DataRowView row)
        {
            int index = row.Row.Table.Rows.IndexOf(row.Row);
            return result.SourceRows.Length > index ? result.SourceRows[index] : source.HeaderRow + Offset + index + 1;
        }
        table.LoadingRow += (_, e) => { if (e.Row.Item is DataRowView row) e.Row.Header = SourceRow(row).ToString("N0"); };
        table.Sorting += async (_, e) =>
        {
            e.Handled = true;
            string column = e.Column.SortMemberPath;
            int c = page.Data.Column(column);
            var format = ColumnFormatting(column);
            var kind = format is ColumnFormat.Number or ColumnFormat.Date or ColumnFormat.Time or ColumnFormat.DateTime
                || format == ColumnFormat.Automatic && page.Data.Rows.Skip(1).Any(r => r[c] is double) ? TableSortKind.Number : TableSortKind.Text;
            await owner.Execute(() => ApplyFilters(clauses.ToArray(), new(column,kind,sort?.Column==column && !sort.Descending),true));
        };
        table.AutoGeneratingColumn += (_, e) =>
        {
            int columnIndex = e.PropertyName.StartsWith('c')
                && int.TryParse(e.PropertyName[1..], out int parsedIndex) ? parsedIndex : -1;
            string name = e.Column.Header?.ToString() ?? "";
            if (columnIndex >= 0 && columnIndex < page.Data.Width)
            {
                string raw = page.Data.Text(0, columnIndex);
                string visible = new string(raw.Where(character =>
                {
                    var category = char.GetUnicodeCategory(character);
                    return !char.IsControl(character) && category != System.Globalization.UnicodeCategory.Format;
                }).ToArray()).Trim();
                name = visible.Length > 0 ? visible : $"Coluna {columnIndex + 1}";
            }
            e.Column.MinWidth = Math.Max(e.Column.MinWidth, Math.Clamp(name.Length * 7.0 + 18, 65, 190));
            ColumnFormat format = ColumnFormatting(name);
            if (e.Column is DataGridTextColumn textColumn)
                textColumn.Binding = new Binding(e.PropertyName) { Converter = new TableCellFormatting(format), StringFormat = "{0:G6}" };
            var formats = new ContextMenu();
            foreach (var option in new[] { ("Ordenar A → Z", TableSortKind.Text, false), ("Ordenar Z → A", TableSortKind.Text, true),
                ("Ordenar menor → maior", TableSortKind.Number, false), ("Ordenar maior → menor", TableSortKind.Number, true) })
            {
                var item = new MenuItem { Header = option.Item1 };
                item.Click += async (_, _) => await owner.Execute(() => ApplyFilters(clauses.ToArray(),new(name,option.Item2,option.Item3),true));
                formats.Items.Add(item);
            }
            var filterColumn = new MenuItem { Header = "Filtrar esta coluna…" };
            filterColumn.Click += (_, _) => ShowFilterDialog(name);
            formats.Items.Add(filterColumn);
            var clearOrder = new MenuItem { Header = "Limpar ordenação", IsEnabled = sort != null };
            clearOrder.Click += async (_, _) => await owner.Execute(() => ApplyFilters(clauses.ToArray(), null, true));
            formats.Items.Add(clearOrder);
            formats.Items.Add(new Separator());
            e.Column.SortDirection = sort?.Column == name ? sort.Descending ? System.ComponentModel.ListSortDirection.Descending : System.ComponentModel.ListSortDirection.Ascending : null;
            foreach (var item in new[] { (ColumnFormat.Automatic, "Automático"), (ColumnFormat.Number, "Número"), (ColumnFormat.Text, "Texto"),
                (ColumnFormat.Date, "Data"), (ColumnFormat.Time, "Hora"), (ColumnFormat.DateTime, "Data e hora") })
            {
                var choice = new MenuItem { Header = item.Item2, IsCheckable = true, IsChecked = SavedColumnFormat(name) == item.Item1 };
                choice.Click += (_, _) => { SaveColumnFormat(name, item.Item1); ShowPage(result); };
                formats.Items.Add(choice);
            }
            formats.Items.Add(new Separator());
            foreach (var action in new[] { ("Remover coluna…", false), ("Remover colunas…", true) })
            {
                var remove = new MenuItem { Header = action.Item1, IsEnabled = CanEdit,
                    ToolTip = CanEdit ? "Remove os dados das colunas escolhidas em todas as linhas da tabela, com confirmação." : "Copie tabelas de Excel ou do histórico para uma tabela DLB editável." };
                remove.Click += async (_, _) => await owner.Execute(() => RemoveColumns(name, action.Item2));
                formats.Items.Add(remove);
            }
            var headerStyle = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader), table.TryFindResource(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader)) as Style);
            headerStyle.Setters.Add(new Setter(ContextMenuProperty, formats)); e.Column.HeaderStyle = headerStyle;
            e.Column.SortMemberPath = e.PropertyName;
            e.Column.Header = name;
        };
        grid.Content = table;
        caption.Text =
            $"{(Total == 0 ? 0 : Offset + 1):N0}–{Math.Min(Offset + 500, Total):N0} de {Total:N0} linhas"
            + (clauses.Count > 0 && filtered != null ? $" filtradas (base: {filtered.SourceCount:N0})" : "")
            + (sort != null ? $" · {sort.Column} {(sort.Descending ? "↓" : "↑")}" : "");
        SetTableActionContent(filterAction, clauses.Count > 0 ? $"Filtrar ({clauses.Count})…" : "Filtrar…");
        UpdateExportButton();
        previous.IsEnabled = Offset > 0;
        next.IsEnabled = Offset + 500 < Total;
        UpdateDeleteButtons();
        SelectSourceRows(linkedSelection);
    }

    private void UpdateExportButton()
    {
        string label = clauses.Count == 0 ? "Exportar tabela…" : "Exportar resultado filtrado…";
        export.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(export, label);
        ToolTipService.SetShowOnDisabled(export, true);
    }

    private void UpdateDeleteButtons()
    {
        selectionCaption.Text = $"{(grid.Content is DataGrid current ? current.SelectedItems.Count : 0):N0} selecionadas nesta página";
        deleteSelected.IsEnabled = CanEdit && grid.Content is DataGrid table && table.SelectedItems.Count > 0;
        deleteFiltered.IsEnabled = CanEdit && filtered != null && clauses.Count > 0 && Total > 0;
        string help = CanEdit ? "Selecione linhas pelo número à esquerda; Ctrl e Shift permitem selecionar várias. A exclusão pede confirmação e modifica a tabela no arquivo DLB do projeto."
            : readOnly ? "Este relatório é somente para consulta. Corrija o cadastro ou os dados da tabela de origem."
            : owner.Session.IsHistoricalTable(exportReference ?? owner.Session.ProjectReference(source.Path))
                ? "As versões do processamento são preservadas. Copie esta tabela para o banco para editar os dados fora do histórico."
                : "Para excluir linhas, copie esta tabela para o banco DLB do projeto e abra a cópia.";
        deleteSelected.ToolTip = help;
        deleteFiltered.ToolTip = CanEdit ? "Exclui todas as linhas que correspondem aos filtros ativos, incluindo as outras páginas." : help;
        ToolTipService.SetShowOnDisabled(deleteSelected, true); ToolTipService.SetShowOnDisabled(deleteFiltered, true);
    }

    private async Task DeleteRows(bool allFiltered)
    {
        if (!CanEdit || version == null) throw new InvalidOperationException("A exclusão está disponível nas tabelas editáveis do banco DLB. Copie tabelas de Excel ou do histórico para o banco antes de editar.");
        if (allFiltered && (filtered == null || clauses.Count == 0)) throw new InvalidOperationException("Aplique um filtro antes de excluir linhas filtradas.");
        if (grid.Content is not DataGrid table || displayedPage == null) return;
        long[] selected = table.SelectedItems.OfType<DataRowView>().Select(row =>
        {
            int index = row.Row.Table.Rows.IndexOf(row.Row);
            return displayedPage.SourceRows.Length > index ? displayedPage.SourceRows[index] : source.HeaderRow + Offset + index + 1;
        }).Distinct().Order().ToArray();
        long count = allFiltered && filtered != null ? Total : selected.LongLength;
        if (count == 0) throw new InvalidOperationException("Selecione linhas ou aplique um filtro antes de excluir.");
        if (!(DeleteConfirmation != null ? await DeleteConfirmation(count) : ConfirmDeletion(count, allFiltered))) return;
        var cancellation = owner.OperationCancellation;
        var progress = owner.StartTableOperation($"Excluindo {count:N0} linhas…");
        IEnumerable<long> rows = allFiltered && filtered != null ? filtered.SourceRowNumbers().Order() : selected;
        var deleted = await Task.Run(() => TableRowEditor.Delete(source, version, rows, cancellation, progress), cancellation);
        filtered?.Dispose(); filtered = null; clauses.Clear(); sort = null;
        owner.Session.Touch(); await Load();
        owner.Log($"{deleted.Removed:N0} linha(s) excluída(s) · {deleted.Remaining:N0} preservada(s). Filtros limpos após a exclusão.");
    }

    private bool ConfirmDeletion(long count, bool allFiltered)
    {
        var content = Ui.Form();
        content.Children.Add(Ui.Text($"Excluir {count:N0} linha(s) da tabela?", 20));
        content.Children.Add(Ui.Text(allFiltered ? "Serão excluídas todas as linhas do filtro, inclusive as de outras páginas." : "Serão excluídas as linhas selecionadas na página atual."));
        content.Children.Add(Ui.Text("A exclusão será gravada no arquivo DLB do projeto e não pode ser desfeita por esta tela."));
        var accept = new Button { Content = $"Excluir {count:N0} linha(s)" }; var cancel = new Button { Content = "Cancelar" };
        var window = Ui.Dialog("Confirmar exclusão de linhas", Ui.WithToolbar(content, accept, cancel), 580, 340);
        accept.Click += (_, _) => window.DialogResult = true; cancel.Click += (_, _) => window.DialogResult = false;
        return window.ShowDialog() == true;
    }

    private async Task RemoveColumns(string column, bool multiple)
    {
        if (!CanEdit || version == null) throw new InvalidOperationException("A remoção de colunas está disponível em tabelas DLB editáveis.");
        string[]? selected = ColumnRemovalSelection != null ? await ColumnRemovalSelection([column]) : SelectColumns(column, multiple);
        if (selected == null || selected.Length == 0) return;
        var cancellation = owner.OperationCancellation; var progress = owner.StartTableOperation($"Removendo {selected.Length} coluna(s)…");
        long rows = await Task.Run(() => TableRowEditor.RemoveColumns(source, version, selected, cancellation, progress), cancellation);
        filtered?.Dispose(); filtered = null; clauses.Clear(); sort = null;
        owner.Session.Touch(); await Load();
        owner.Log($"{selected.Length} coluna(s) removida(s): {string.Join(", ", selected)}. {rows:N0} linhas preservadas.");
    }

    private string[]? SelectColumns(string initial, bool multiple)
    {
        var form = Ui.Form(); form.Children.Add(Ui.Text(multiple ? "Selecione as colunas para remover" : "Confirmar remoção da coluna", 20));
        var boxes = version!.Columns.Select(c => new CheckBox { Content = c, IsChecked = c == initial, Margin = new Thickness(0, 4, 0, 4) }).ToArray();
        if (!multiple) boxes = boxes.Where(b => b.IsChecked == true).ToArray();
        var choices = new StackPanel(); foreach (var box in boxes) choices.Children.Add(box);
        form.Children.Add(new ScrollViewer { Content = choices, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        form.Children.Add(Ui.Text("Os dados dessas colunas serão removidos de todas as linhas, inclusive das que não aparecem no filtro. As linhas e as demais colunas serão preservadas."));
        var accept = new Button(); var cancel = new Button { Content = "Cancelar" };
        void Update() { int count = boxes.Count(b => b.IsChecked == true); accept.Content = $"Remover {count} coluna(s)"; accept.IsEnabled = count > 0 && count < version.Columns.Length; }
        foreach (var box in boxes) box.Click += (_, _) => Update(); Update();
        var dialog = Ui.Dialog("Remover colunas", Ui.WithToolbar(form, accept, cancel), 650, 550);
        accept.Click += (_, _) => dialog.DialogResult = true; cancel.Click += (_, _) => dialog.DialogResult = false;
        return dialog.ShowDialog() == true ? boxes.Where(b => b.IsChecked == true).Select(b => b.Content.ToString()!).ToArray() : null;
    }

    private string FormatReference => exportReference ?? owner.Session.ProjectReference(source.Path);
    private ColumnFormat SavedColumnFormat(string column)
    {
        string value = owner.Session.Meta.Arr("table_column_formats").FirstOrDefault(f => f.S("path") == FormatReference && f.S("sheet") == source.Table && f.S("column") == column).S("format");
        return Enum.TryParse<ColumnFormat>(value, out var format) ? format : ColumnFormat.Automatic;
    }
    private ColumnFormat ColumnFormatting(string column)
    {
        var format = SavedColumnFormat(column); if (format != ColumnFormat.Automatic) return format;
        if (column == owner.Session.Data.At("arquivo_entrada.colunas").S("data_medicao") || column == owner.Session.Data.At("cadastro.colunas").S("data_plantio")) return ColumnFormat.Date;
        return TableCellFormatting.Guess(column);
    }
    private void SaveColumnFormat(string column, ColumnFormat format)
    {
        var settings = owner.Session.Meta.Arr("table_column_formats");
        foreach (var old in settings.Where(f => f.S("path") == FormatReference && f.S("sheet") == source.Table && f.S("column") == column).ToArray()) settings.Remove(old);
        settings.Add(new JsonObject { ["path"] = FormatReference, ["sheet"] = source.Table, ["column"] = column, ["format"] = format.ToString() });
        owner.Session.Touch();
    }

    public void Dispose() { DetachRibbonActions(); filtered?.Dispose(); filtered = null; releaseSource?.Invoke(); releaseSource = null; }
}

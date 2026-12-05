using System.IO;
using System.Buffers.Binary;
using System.Data;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Dendro.Core.Configuration;
using Dendro.Core.Tabular;

namespace Dendro.Desktop;

/// <summary>Editable DBF attribute table for a vector shapefile.</summary>
internal sealed class VectorAttributeTable : DockPanel, IContextRibbonActions
{
    private readonly MainWindow owner;
    private readonly DbfTable dbf;
    private readonly DataTable table = new("Atributos");
    private readonly DataView view;
    private readonly DataGrid grid = new() { AutoGenerateColumns = false, CanUserAddRows = false, IsReadOnly = false, SelectionUnit = DataGridSelectionUnit.FullRow, SelectionMode = DataGridSelectionMode.Extended, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, HorizontalGridLinesBrush = new SolidColorBrush(Color.FromRgb(224,230,236)), VerticalGridLinesBrush = Brushes.Transparent, RowHeight = 26, HeadersVisibility = DataGridHeadersVisibility.All, EnableRowVirtualization = true, EnableColumnVirtualization = true };
    private readonly TextBlock editStatus = Ui.Text("");
    private readonly TextBlock selectionStatus = Ui.Text("");
    private readonly StackPanel ribbonActions = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button deleteAction;
    private bool dirty;
    private bool updatingSelection;
    private bool selectedOnly;
    private const string SelectionColumn="_DendroSelected";
    internal bool HasUnsavedChanges => dirty;
    public bool UseRibbonActions => true;
    public string RibbonTabHeader => "Tabela";

    internal static (DbfTable Dbf,DataTable Table) Prepare(string shapefile)
    {
        var dbf=DbfTable.Read(Path.ChangeExtension(shapefile,".dbf"));
        var table=new DataTable("Atributos");
        foreach(var field in dbf.Fields)table.Columns.Add(field.Name,typeof(string));
        foreach(var row in dbf.Rows)
        {
            var values=table.NewRow();
            for(int c=0;c<dbf.Fields.Count;c++)values[c]=dbf.ReadValue(row,c);
            table.Rows.Add(values);
        }
        table.Columns.Add(SelectionColumn,typeof(bool));
        return(dbf,table);
    }

    internal VectorAttributeTable(MainWindow owner, DbfTable dbf,DataTable table)
    {
        this.owner=owner;this.dbf=dbf;this.table=table;
        Background = Brushes.White;
        VirtualizingPanel.SetIsVirtualizing(grid,true);VirtualizingPanel.SetVirtualizationMode(grid,VirtualizationMode.Recycling);
        foreach (var field in dbf.Fields)
        {
            grid.Columns.Add(new DataGridTextColumn { Header = field.Name, SortMemberPath = field.Name, Binding = new Binding("[" + field.Name + "]") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, IsReadOnly = !field.Editable, MinWidth = 100, Width = DataGridLength.SizeToHeader });
        }
        view=table.DefaultView;grid.ItemsSource = view;
        DataGridClipboard.Attach(grid);
        grid.CellEditEnding += (_, e) => { if (e.EditAction == DataGridEditAction.Commit) MarkDirty(); };
        grid.SelectionChanged += (_, e) => { if(!updatingSelection)UpdateSelectionStatus(e); };
        grid.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) { grid.CommitEdit(); } };
        editStatus.Margin = new Thickness(8, 0, 12, 0); editStatus.VerticalAlignment = VerticalAlignment.Center; editStatus.HorizontalAlignment = HorizontalAlignment.Right;
        DockPanel.SetDock(editStatus, Dock.Right);
        var addAction=ContextRibbonActions.Action(owner,"Adicionar campo",CommandIconKind.Add,AddColumn);
        var calculateAction=ContextRibbonActions.Action(owner,"Calcular coluna",CommandIconKind.CalculateColumn,Calculate);
        var selectAction=ContextRibbonActions.Action(owner,"Selecionar por atributos",CommandIconKind.Filter,()=>SelectByAttributes());
        var invertAction=ContextRibbonActions.Action(owner,"Inverter seleção",CommandIconKind.SelectRows,InvertSelection);
        var clearAction=ContextRibbonActions.Action(owner,"Limpar seleção",CommandIconKind.ClearSelection,()=>grid.SelectedItems.Clear());
        deleteAction=ContextRibbonActions.Action(owner,"Excluir ▾",CommandIconKind.Remove,ShowDeleteMenu);
        var saveAction=ContextRibbonActions.Action(owner,"Salvar edições",CommandIconKind.Save,Save);
        var exportAction=ContextRibbonActions.Action(owner,"Exportar para Excel",CommandIconKind.Export,()=>_=owner.Execute(ExportExcel));
        ribbonActions.Children.Add(ContextRibbonActions.Group(owner,"Campo",addAction,calculateAction));
        ribbonActions.Children.Add(ContextRibbonActions.Separator());
        ribbonActions.Children.Add(ContextRibbonActions.Group(owner,"Seleção",selectAction,invertAction,clearAction));
        ribbonActions.Children.Add(ContextRibbonActions.Separator());
        ribbonActions.Children.Add(ContextRibbonActions.Group(owner,"Registros",deleteAction));
        ribbonActions.Children.Add(ContextRibbonActions.Separator());
        ribbonActions.Children.Add(ContextRibbonActions.Group(owner,"Edição",saveAction));
        ribbonActions.Children.Add(ContextRibbonActions.Separator());
        ribbonActions.Children.Add(ContextRibbonActions.Group(owner,"Exportação",exportAction));
        var footer = new DockPanel { Background = new SolidColorBrush(Color.FromRgb(247, 249, 251)), MinHeight = 30 };
        Button? selectedOnlyButton=null;
        selectedOnlyButton=Ui.IconButton("Mostrar somente os selecionados",CommandIconKind.SelectRows,()=>
        {
            selectedOnly=!selectedOnly;updatingSelection=true;
            try{view.RowFilter=selectedOnly?$"[{SelectionColumn}] = true":"";selectedOnlyButton!.ToolTip=selectedOnly?"Mostrar todos os registros":"Mostrar somente os selecionados";}
            finally{updatingSelection=false;}
        });
        selectedOnlyButton.Width=selectedOnlyButton.MinWidth=30;selectedOnlyButton.Height=selectedOnlyButton.MinHeight=28;selectedOnlyButton.Margin=new Thickness(5,1,8,1);
        selectedOnlyButton.ToolTip="Mostrar somente os selecionados";DockPanel.SetDock(selectedOnlyButton,Dock.Left);footer.Children.Add(selectedOnlyButton);
        selectionStatus.Margin = new Thickness(10, 4, 10, 4); selectionStatus.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(selectionStatus, Dock.Left); footer.Children.Add(selectionStatus);
        editStatus.Margin = new Thickness(8, 4, 10, 4); editStatus.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(editStatus, Dock.Left); footer.Children.Add(editStatus);
        var count = Ui.Text($"{dbf.Rows.Count:N0} registros · {dbf.Fields.Count} campos"); count.Margin = new Thickness(10, 4, 10, 4); count.VerticalAlignment = VerticalAlignment.Center; count.HorizontalAlignment = HorizontalAlignment.Right;
        DockPanel.SetDock(count, Dock.Right); footer.Children.Add(count);
        SetDock(footer, Dock.Bottom); Children.Add(footer); Children.Add(grid);
        UpdateSelectionStatus(); editStatus.Text = "Edição do DBF";
    }

    public void AttachRibbonActions(Panel target) => ContextRibbonActions.Attach(ribbonActions,target);
    public void DetachRibbonActions() => ContextRibbonActions.Detach(ribbonActions);

    private void UpdateSelectionStatus(SelectionChangedEventArgs? e=null)
    {
        if(e!=null)
        {
            foreach(DataRowView row in e.RemovedItems.OfType<DataRowView>())row[SelectionColumn]=false;
            foreach(DataRowView row in e.AddedItems.OfType<DataRowView>())row[SelectionColumn]=true;
        }
        selectionStatus.Text = $"{grid.SelectedItems.Count:N0} de {dbf.Rows.Count:N0} selecionados";
    }
    private void InvertSelection()
    {
        var selected=grid.SelectedItems.OfType<DataRowView>().Select(row=>row.Row).ToHashSet();
        updatingSelection=true;
        try
        {
            foreach(DataRow row in table.Rows)row[SelectionColumn]=!selected.Contains(row);
            if(selectedOnly)view.RowFilter=$"[{SelectionColumn}] = true";
            grid.SelectedItems.Clear();foreach(DataRowView row in view)if(row[SelectionColumn] is true)grid.SelectedItems.Add(row);
        }
        finally{updatingSelection=false;}
        UpdateSelectionStatus();
    }
    private void MarkDirty() { dirty = true; editStatus.Text = "Alterações não salvas"; }

    private void Save()
    {
        try { SaveChanges(); }
        catch (Exception ex) { Ui.Alert("Não foi possível salvar a tabela de atributos", ex.Message, Ui.MessageTone.Error); }
    }

    private void SaveChanges()
    {
        grid.CommitEdit(DataGridEditingUnit.Cell, true);
        grid.CommitEdit(DataGridEditingUnit.Row, true);
        dbf.Write(table);
        dirty = false;
        owner.Session.Touch();
        editStatus.Text = "Edições salvas no arquivo DBF";
        owner.Log("Tabela de atributos salva no shapefile.");
    }

    private async Task ExportExcel()
    {
        grid.CommitEdit(DataGridEditingUnit.Cell,true);
        grid.CommitEdit(DataGridEditingUnit.Row,true);
        await ExportAttributesToExcel(owner,dbf,table,Path.GetFileNameWithoutExtension(dbf.FilePath)+"_atributos.xlsx");
    }

    internal static async Task ExportShapefileAttributes(MainWindow owner,string shapefile)
    {
        string resolved=owner.Session.Resolve(shapefile);
        var prepared=await Task.Run(()=>Prepare(resolved));
        await ExportAttributesToExcel(owner,prepared.Dbf,prepared.Table,Path.GetFileNameWithoutExtension(shapefile)+"_atributos.xlsx");
    }

    private static async Task ExportAttributesToExcel(MainWindow owner,DbfTable dbf,DataTable table,string fileName)
    {
        string? output=Ui.SaveFile("Planilha Excel|*.xlsx",fileName);
        if(output==null)return;
        string[] headers=dbf.Fields.Select(field=>field.Name).ToArray();
        object?[] ConvertRow(DataRow row)
        {
            var values=new object?[dbf.Fields.Count];
            for(int index=0;index<dbf.Fields.Count;index++)
            {
                var field=dbf.Fields[index];string value=Convert.ToString(row[field.Name],CultureInfo.InvariantCulture)??"";
                values[index]=field.Type is 'N' or 'F' or 'I'
                    &&double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out double number)
                    ?number:value;
            }
            return values;
        }
        object?[][] rows=table.Rows.Cast<DataRow>().Select(ConvertRow).ToArray();
        var cancellation=owner.OperationCancellation;
        owner.StartTableOperation("Exportando tabela de atributos para Excel…");
        await Task.Run(()=>ProjectStore.AtomicWrite(output,temporary=>StreamingExcelWriter.Write(temporary,headers,rows,cancellation),true),cancellation);
        owner.Log($"Tabela de atributos exportada para Excel: {output}");
    }

    private void ShowDeleteMenu()
    {
        var menu=new ContextMenu();
        var selected=new MenuItem{Header="Excluir selecionados…",IsEnabled=grid.SelectedItems.Count>0};
        selected.Click+=(_,_)=>_ = owner.Execute(()=>DeleteSelectedToNewShapefile());
        var filtered=new MenuItem{Header="Filtrar registros para excluir…"};
        filtered.Click+=(_,_)=>SelectByAttributes(deleteMatches:true);
        menu.Items.Add(selected);menu.Items.Add(filtered);menu.IsOpen=true;
    }

    private async Task DeleteSelectedToNewShapefile(bool fromFilter=false)
    {
        if(dirty)throw new InvalidOperationException("Salve as edições do DBF antes de criar um novo shapefile.");
        var excluded=table.Rows.Cast<DataRow>().Select((row,index)=>(row,index)).Where(pair=>pair.row[SelectionColumn] is true).Select(pair=>pair.index).ToHashSet();
        if(excluded.Count==0)throw new InvalidOperationException("Selecione as linhas que deseja excluir do novo shapefile.");
        if(excluded.Count>=dbf.Rows.Count)throw new InvalidOperationException("A seleção excluiria todas as feições. Mantenha ao menos uma linha.");
        string criteria=fromFilter?"que correspondem ao filtro":"selecionadas";
        if(!Ui.Confirm(fromFilter?"Excluir registros filtrados em uma cópia":"Excluir selecionadas em uma cópia",$"Será criado um novo shapefile sem as feições {criteria}. O original será preservado.","Criar shapefile",destructive:true))return;
        string original=Path.ChangeExtension(dbf.FilePath,".shp");
        string folder=owner.Session.FilePath.Length>0
            ?Path.Combine(Path.GetDirectoryName(owner.Session.FilePath)!,Path.GetFileNameWithoutExtension(owner.Session.FilePath)+"_camadas")
            :Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DENDRO","camadas");
        string stem=Path.GetFileNameWithoutExtension(original)+(fromFilter?"_sem_filtro":"_sem_selecionados");
        Directory.CreateDirectory(folder);string target=Path.Combine(folder,stem+".shp");
        for(int suffix=2;File.Exists(target);suffix++)target=Path.Combine(folder,stem+"_"+suffix+".shp");
        try{await Task.Run(()=>WriteSubset(original,target,excluded));}
        catch{foreach(string extension in new[]{".shp",".shx",".dbf",".prj",".cpg"}){string partial=Path.ChangeExtension(target,extension);if(File.Exists(partial))File.Delete(partial);}throw;}
        await owner.RegisterVectorOutput(target,original);
    }

    private void WriteSubset(string source,string target,HashSet<int> excluded)
    {
        string sourceShx=Path.ChangeExtension(source,".shx");if(!File.Exists(sourceShx))throw new FileNotFoundException("O shapefile precisa do arquivo .shx para criar a cópia.",sourceShx);
        using var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read);using var reader=new BinaryReader(input);
        byte[] header=reader.ReadBytes(100);if(header.Length!=100||BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(0,4))!=9994)throw new InvalidDataException("Cabeçalho SHP inválido.");
        string shx=Path.ChangeExtension(target,".shx");string dbfPath=Path.ChangeExtension(target,".dbf");
        using var shpOut=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None);using var shpWriter=new BinaryWriter(shpOut);shpWriter.Write(header);
        using var shxOut=new FileStream(shx,FileMode.CreateNew,FileAccess.Write,FileShare.None);using var shxWriter=new BinaryWriter(shxOut);shxWriter.Write(header);
        int record=0,kept=0;var indexEntries=new List<(int Offset,int Length)>();
        long declared=BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(24,4))*2L;
        while(input.Position+8<=Math.Min(input.Length,declared))
        {
            int recordNumber=BinaryPrimitives.ReadInt32BigEndian(reader.ReadBytes(4));int words=BinaryPrimitives.ReadInt32BigEndian(reader.ReadBytes(4));int bytes=checked(words*2);
            if(bytes<4||input.Position+bytes>input.Length)throw new InvalidDataException("Registro SHP truncado.");
            byte[] shape=reader.ReadBytes(bytes);if(recordNumber<=0)throw new InvalidDataException("Índice de registro SHP inválido.");
            int row=recordNumber-1;if(row>=dbf.Rows.Count)throw new InvalidDataException("O SHP e o DBF têm quantidades de registros incompatíveis.");
            if(!excluded.Contains(row))
            {
                int offset=checked((int)(shpOut.Position/2));shpWriter.Write(BinaryPrimitives.ReverseEndianness(kept+1));shpWriter.Write(BinaryPrimitives.ReverseEndianness(words));shpWriter.Write(shape);indexEntries.Add((offset,words));kept++;
            }
            record++;
        }
        if(kept==0)throw new InvalidDataException("Nenhuma feição permaneceu no shapefile.");
        long fileBytes=shpOut.Position;shpWriter.Seek(24,SeekOrigin.Begin);shpWriter.Write(BinaryPrimitives.ReverseEndianness(checked((int)(fileBytes/2))));
        shxWriter.Seek(24,SeekOrigin.Begin);shxWriter.Write(BinaryPrimitives.ReverseEndianness(50+indexEntries.Count*4));
        foreach(var entry in indexEntries){shxWriter.Write(BinaryPrimitives.ReverseEndianness(entry.Offset));shxWriter.Write(BinaryPrimitives.ReverseEndianness(entry.Length));}
        shpWriter.Flush();shxWriter.Flush();
        dbf.WriteSubset(dbfPath,excluded);
        foreach(string extension in new[]{".prj",".cpg"}){string sidecar=Path.ChangeExtension(source,extension);if(File.Exists(sidecar))File.Copy(sidecar,Path.ChangeExtension(target,extension));}
    }

    private void AddColumn()
    {
        var name = new TextBox { Text = "NovoCampo", MinWidth = 220 };
        var type = new ComboBox { ItemsSource = new[] { "Texto", "Número", "Data" }, SelectedIndex = 0, MinWidth = 220 };
        var form = new StackPanel { Margin = new Thickness(14) };
        form.Children.Add(Ui.Text("Nome (até 10 caracteres)")); form.Children.Add(name);
        form.Children.Add(Ui.Text("Tipo")); form.Children.Add(type);
        var accept = Ui.Button("Adicionar", () => { });
        var dialog = Ui.Dialog("Adicionar campo", Ui.WithToolbar(form, accept), 440, 300);
        accept.Click += (_, _) =>
        {
            try { char fieldType = type.SelectedIndex switch { 1 => 'N', 2 => 'D', _ => 'C' }; dbf.AddField(name.Text.Trim(), fieldType);
                table.Columns.Add(name.Text.Trim(), typeof(string));
                foreach (DataRow row in table.Rows) row[name.Text.Trim()] = "";
                grid.Columns.Add(new DataGridTextColumn { Header = name.Text.Trim(), SortMemberPath = name.Text.Trim(), Binding = new Binding("[" + name.Text.Trim() + "]") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, MinWidth = 100, Width = DataGridLength.SizeToHeader });
                MarkDirty(); dialog.DialogResult = true;
            } catch (Exception ex) { Ui.Alert("Não foi possível adicionar o campo", ex.Message, Ui.MessageTone.Error); }
        };
        dialog.ShowDialog();
    }

    private void Calculate()
    {
        string[] existingFields = dbf.Fields.Where(field => field.Editable).Select(field => field.Name).ToArray();
        var destination = new ComboBox
        {
            ItemsSource = new[] { "Criar nova coluna" }.Concat(existingFields).ToArray(),
            SelectedIndex = 0,
            MinWidth = 340,
        };
        var name = new TextBox { Text = "Calculado", MinWidth = 340 };
        var expression = new TextBox { MinWidth = 440, MinHeight = 70, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
        var type = new ComboBox { ItemsSource = new[] { "Texto", "Número", "Data" }, SelectedIndex = 0, MinWidth = 340 };
        var form = new StackPanel { Margin = new Thickness(14) };
        Ui.Field(form, "Destino do resultado", destination);
        FrameworkElement nameField = Ui.Field(form, "Nome da nova coluna", name);
        FrameworkElement typeField = Ui.Field(form, "Tipo do resultado", type);
        void UpdateDestinationFields()
        {
            bool createNew = destination.SelectedIndex == 0;
            nameField.Visibility = typeField.Visibility = createNew ? Visibility.Visible : Visibility.Collapsed;
        }
        destination.SelectionChanged += (_, _) => UpdateDestinationFields();
        UpdateDestinationFields();
        form.Children.Add(Ui.Text("Expressão · use [Nome da coluna], +, -, *, /, & e DIAS/MESES/ANOS(data inicial; data final)")); form.Children.Add(expression);
        form.Children.Add(Ui.Text("Exemplos: [Altura] * [DAP] / 100 · DIAS([Plantio]; [Colheita]) · MESES([Plantio]; [Colheita]) · ANOS([Plantio]; [Colheita])"));
        var accept = Ui.Button("Calcular", () => { });
        var dialog = Ui.Dialog("Calcular nova coluna", Ui.WithToolbar(Ui.Scroll(form), accept), 650, 430);
        accept.Click += async (_, _) =>
        {
            accept.IsEnabled=false;string caption=accept.Content?.ToString()??"Calcular";accept.Content="Calculando…";
            bool resultApplied = false;
            try
            {
                bool createNew = destination.SelectedIndex == 0;
                string key = createNew ? name.Text.Trim() : destination.SelectedItem?.ToString() ?? "";
                int existingIndex = createNew ? -1 : dbf.Fields.FindIndex(field => field.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
                if (createNew)
                {
                    if (key.Length == 0 || key.Length > 10 || key.Any(ch => !(char.IsLetterOrDigit(ch) || ch == '_'))) throw new InvalidDataException("O nome deve ter até 10 letras, números ou sublinhados.");
                    if (table.Columns.Contains(key)) throw new InvalidDataException("Já existe uma coluna com esse nome. Informe outro nome.");
                }
                else if (existingIndex < 0 || !dbf.Fields[existingIndex].Editable)
                    throw new InvalidDataException("Selecione uma coluna DBF editável para receber os resultados.");
                var calc = new ColumnExpression(expression.Text, table.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToArray());
                char fieldType = createNew ? type.SelectedIndex switch { 1 => 'N', 2 => 'D', _ => 'C' } : dbf.Fields[existingIndex].Type;
                var output = await Task.Run(() =>
                {
                    var values=new string[table.Rows.Count];
                    for (int i = 0; i < table.Rows.Count; i++)
                    {
                        try
                        {
                            object? value = calc.Evaluate(table.Rows[i].ItemArray);
                            values[i] = value switch { null => "", bool b => b ? "1" : "0", double n when double.IsFinite(n) => n.ToString("G17", CultureInfo.InvariantCulture), _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "" };
                            if(fieldType=='D'&&values[i].Length>0)values[i]=DbfTable.DisplayDate(values[i]);
                        }
                        catch (Exception ex) { throw new InvalidDataException($"Erro na linha {i + 1}: {ex.Message}", ex); }
                    }
                    return values;
                });
                if (createNew)
                {
                    int width = fieldType == 'D' ? 8 : fieldType == 'N' ? 20 : output.Select(v => dbf.EncodedLength(v)).DefaultIfEmpty(1).Max();
                    if (width > 254) throw new InvalidDataException("Há resultados com mais de 254 bytes; divida o cálculo em colunas menores.");
                    width = Math.Max(1, width);
                    dbf.AddField(key, fieldType, width); table.Columns.Add(key, typeof(string));
                    grid.Columns.Add(new DataGridTextColumn { Header = key, SortMemberPath = key, Binding = new Binding("[" + key + "]") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, MinWidth = 100, Width = DataGridLength.SizeToHeader });
                }
                table.BeginLoadData();try{for (int i = 0; i < output.Length; i++) table.Rows[i][key] = (fieldType is 'N' or 'F') && double.TryParse(output[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n.ToString("G17", CultureInfo.InvariantCulture) : output[i];}finally{table.EndLoadData();}
                MarkDirty(); resultApplied = true;
                SaveChanges();
                dialog.DialogResult = true;
            }
            catch (Exception ex) { Ui.Alert(resultApplied ? "A coluna foi calculada, mas não foi possível salvá-la" : "Não foi possível calcular a coluna", ex.Message, Ui.MessageTone.Error); }
            finally{accept.Content=caption;accept.IsEnabled=true;}
        };
        dialog.ShowDialog();
    }

    private void SelectByAttributes(bool deleteMatches = false)
    {
        var columns=table.Columns.Cast<DataColumn>().Select(column=>column.ColumnName).ToArray();
        var column=Ui.Combo(columns);if(columns.Length>0)column.SelectedIndex=0;
        var function=Ui.Combo(["Valor da coluna","TAMANHO","MAIUSCULA","MINUSCULA","APARAR","CONTEM"]);function.SelectedIndex=0;
        var comparison=Ui.Combo(["=", "!=", ">", ">=", "<", "<="]);comparison.SelectedIndex=0;
        var value=Ui.Input("valor");
        var expression = new TextBox { MinHeight = 58, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility=ScrollBarVisibility.Auto, IsEnabled=false };
        var manual=new System.Windows.Controls.Primitives.ToggleButton{Width=42,Height=24,IsChecked=false,Focusable=true,Cursor=System.Windows.Input.Cursors.Hand,Template=SwitchTemplate()};
        var mode=new DockPanel{Margin=new Thickness(0,5,0,10)};
        mode.Children.Add(new TextBlock{Text="Escrever expressão manualmente",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0)});
        DockPanel.SetDock(manual,Dock.Right);mode.Children.Add(manual);
        var builder=new StackPanel();
        Ui.Field(builder,"Coluna",column);Ui.Field(builder,"Função",function);
        var compareRow=new Grid();compareRow.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(110)});compareRow.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        var opPanel=new StackPanel{Margin=new Thickness(0,0,8,0)};Ui.Field(opPanel,"Operador",comparison);compareRow.Children.Add(opPanel);
        var valuePanel=new StackPanel();Ui.Field(valuePanel,"Valor",value);Grid.SetColumn(valuePanel,1);compareRow.Children.Add(valuePanel);
        builder.Children.Add(compareRow);
        var form=new StackPanel{Margin=new Thickness(14)};
        form.Children.Add(Ui.Text("Monte a condição selecionando uma coluna, função e comparação."));form.Children.Add(builder);form.Children.Add(mode);
        form.Children.Add(Ui.Text("Expressão de seleção"));form.Children.Add(expression);
        void UpdateExpression()
        {
            if(manual.IsChecked==true||column.SelectedItem is not string selected)return;
            string field="["+selected+"]";
            string fn=function.SelectedItem?.ToString()??"Valor da coluna";
            int index=Array.IndexOf(columns,selected);bool numeric=index>=0&&(dbf.Fields[index].Type is 'N' or 'F' or 'I');
            string literal=numeric?value.Text.Trim().Replace(',','.'):"\""+value.Text.Replace("\"","\"\"",StringComparison.Ordinal)+"\"";
            string lhs=fn switch{"TAMANHO"=>$"TAMANHO({field})","MAIUSCULA"=>$"MAIUSCULA({field})","MINUSCULA"=>$"MINUSCULA({field})","APARAR"=>$"APARAR({field})",_=>field};
            expression.Text=fn=="CONTEM"?$"CONTEM({field};\"{value.Text.Replace("\"","\"\"",StringComparison.Ordinal)}\")":$"{lhs} {comparison.SelectedItem} {literal}";
        }
        column.SelectionChanged+=(_,_)=>UpdateExpression();function.SelectionChanged+=(_,_)=>{comparison.IsEnabled=function.SelectedItem?.ToString()!="CONTEM";UpdateExpression();};comparison.SelectionChanged+=(_,_)=>UpdateExpression();value.TextChanged+=(_,_)=>UpdateExpression();
        manual.Checked+=(_,_)=>{expression.IsEnabled=true;builder.IsEnabled=false;expression.Focus();};
        manual.Unchecked+=(_,_)=>{expression.IsEnabled=false;builder.IsEnabled=true;UpdateExpression();};
        comparison.IsEnabled=true;UpdateExpression();
        var accept = Ui.Button(deleteMatches ? "Filtrar e excluir" : "Selecionar", () => { });
        accept.HorizontalAlignment=HorizontalAlignment.Right;accept.MinWidth=120;
        var footer=new DockPanel{LastChildFill=false,Margin=new Thickness(12,8,12,10)};DockPanel.SetDock(accept,Dock.Right);footer.Children.Add(accept);
        var content=new DockPanel{Background=Brushes.White};DockPanel.SetDock(footer,Dock.Bottom);content.Children.Add(footer);content.Children.Add(Ui.Scroll(form));
        var dialog = Ui.Dialog(deleteMatches ? "Filtrar registros para excluir" : "Selecionar por atributos", content, 620, 440);
        accept.Click += async (_, _) =>
        {
            accept.IsEnabled=false;string caption=accept.Content?.ToString()??"Selecionar";accept.Content="Selecionando…";
            try
            {
                var calc = new ColumnExpression(expression.Text, columns);
                var selected = await Task.Run(() =>
                {
                    var matches=new List<int>();
                    for(int i=0;i<table.Rows.Count;i++)
                    {
                        object? result;
                        try{result=calc.Evaluate(table.Rows[i].ItemArray);}
                        catch(Exception ex){throw new InvalidDataException($"Erro na linha {i+1}: {ex.Message}",ex);}
                        bool match=result is bool b?b:result is double number?number!=0:string.Equals(Convert.ToString(result,CultureInfo.InvariantCulture),"verdadeiro",StringComparison.OrdinalIgnoreCase);
                        if(match)matches.Add(i);
                    }
                    return matches.ToArray();
                });
                var selectedRows=selected.ToHashSet();
                updatingSelection=true;
                try
                {
                    grid.SelectedItems.Clear();
                    for(int row=0;row<table.Rows.Count;row++)table.Rows[row][SelectionColumn]=selectedRows.Contains(row);
                    foreach(var row in grid.Items.OfType<DataRowView>().Where(row=>row[SelectionColumn] is true).ToArray())grid.SelectedItems.Add(row);
                }
                finally{updatingSelection=false;}
                UpdateSelectionStatus();
                dialog.DialogResult = true;
            }
            catch (Exception ex) { Ui.Alert("Não foi possível selecionar registros", ex.Message, Ui.MessageTone.Error); }
            finally{accept.Content=caption;accept.IsEnabled=true;}
        };
        bool? result=dialog.ShowDialog();
        if(deleteMatches&&result==true)_ = owner.Execute(()=>DeleteSelectedToNewShapefile(fromFilter:true));
    }

    private static ControlTemplate SwitchTemplate()
    {
        var root=new FrameworkElementFactory(typeof(Border));root.Name="Track";root.SetValue(Border.CornerRadiusProperty,new CornerRadius(12));root.SetValue(Border.BackgroundProperty,new SolidColorBrush(Color.FromRgb(190,199,208)));
        var thumb=new FrameworkElementFactory(typeof(System.Windows.Shapes.Ellipse));thumb.Name="Thumb";thumb.SetValue(FrameworkElement.WidthProperty,18d);thumb.SetValue(FrameworkElement.HeightProperty,18d);thumb.SetValue(FrameworkElement.MarginProperty,new Thickness(3));thumb.SetValue(System.Windows.Shapes.Shape.FillProperty,Brushes.White);thumb.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Left);root.AppendChild(thumb);
        var template=new ControlTemplate(typeof(System.Windows.Controls.Primitives.ToggleButton)){VisualTree=root};
        var on=new Trigger{Property=System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,Value=true};on.Setters.Add(new Setter(Border.BackgroundProperty,new SolidColorBrush(Color.FromRgb(38,106,154)),"Track"));on.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Right,"Thumb"));template.Triggers.Add(on);return template;
    }
}

/// <summary>Small DBF editor that retains untouched field bytes and deleted records.</summary>
internal sealed class DbfTable
{
    internal sealed record Field(string Name, char Type, byte Width, byte Decimals) { internal bool Editable => Type is 'C' or 'N' or 'F' or 'D' or 'L'; }
    private readonly string path;
    private readonly Encoding encoding;
    private readonly byte[] original;
    private int initialFieldCount;
    private int[] originalWidths = [];
    private byte[][] originalDescriptors = [];
    internal List<Field> Fields { get; } = [];
    internal string FilePath=>path;
    internal List<byte[]> Rows { get; } = [];

    private DbfTable(string path, byte[] data, Encoding encoding, int headerLength, int recordLength)
    { this.path = path; original = data; this.encoding = encoding; _ = headerLength; _ = recordLength; }

    internal static DbfTable Read(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("O shapefile não possui um arquivo DBF ao lado do SHP.", path);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var data = File.ReadAllBytes(path);
        if (data.Length < 33) throw new InvalidDataException("Arquivo DBF incompleto.");
        int count = BitConverter.ToInt32(data, 4), header = BitConverter.ToUInt16(data, 8), recordLength = BitConverter.ToUInt16(data, 10);
        if (count < 0 || header < 33 || recordLength < 1 || header + (long)count * recordLength > data.Length) throw new InvalidDataException("Cabeçalho DBF inválido ou truncado.");
        Encoding enc = Encoding.GetEncoding(1252);
        string cpg = Path.ChangeExtension(path, ".cpg");
        if (File.Exists(cpg)) { string label = File.ReadAllText(cpg).Trim(); try { enc = int.TryParse(label, out int cp) ? Encoding.GetEncoding(cp) : Encoding.GetEncoding(label); } catch { } }
        var dbf = new DbfTable(path, data, enc, header, recordLength);
        int offset = 32, fieldOffset = 1;
        while (offset < header && data[offset] != 0x0D)
        {
            if (offset + 32 > header) throw new InvalidDataException("Descritor de campo DBF inválido.");
            string name = Encoding.ASCII.GetString(data, offset, 11).TrimEnd('\0', ' ');
            char type = (char)data[offset + 11]; byte width = data[offset + 16], decimals = data[offset + 17];
            if (string.IsNullOrWhiteSpace(name) || fieldOffset + width > recordLength) throw new InvalidDataException("Campo DBF inválido.");
            dbf.Fields.Add(new Field(name, type, width, decimals)); offset += 32; fieldOffset += width;
        }
        if (offset >= header || data[offset] != 0x0D || fieldOffset != recordLength) throw new InvalidDataException("Estrutura de campos DBF inconsistente.");
        dbf.initialFieldCount = dbf.Fields.Count;
        dbf.originalWidths = dbf.Fields.Select(f => (int)f.Width).ToArray();
        dbf.originalDescriptors = Enumerable.Range(0, dbf.initialFieldCount).Select(i => data.AsSpan(32 + i * 32, 32).ToArray()).ToArray();
        for (int i = 0; i < count; i++) dbf.Rows.Add(data.AsSpan(header + i * recordLength, recordLength).ToArray());
        return dbf;
    }

    internal static (Field[] Fields, string[] Values) ReadRecord(string path, int recordIndex, int maxFields)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.RandomAccess);
        Span<byte> header = stackalloc byte[32];
        stream.ReadExactly(header);
        int rowCount = BinaryPrimitives.ReadInt32LittleEndian(header[4..8]);
        int headerLength = BinaryPrimitives.ReadUInt16LittleEndian(header[8..10]);
        int recordLength = BinaryPrimitives.ReadUInt16LittleEndian(header[10..12]);
        if (rowCount < 0 || headerLength < 33 || recordLength < 1 || headerLength + (long)rowCount * recordLength > stream.Length)
            throw new InvalidDataException("Cabeçalho DBF inválido ou truncado.");
        if (recordIndex < 0 || recordIndex >= rowCount) throw new InvalidDataException("Registro DBF correspondente não encontrado.");

        Encoding enc = Encoding.GetEncoding(1252);
        string cpg = Path.ChangeExtension(path, ".cpg");
        if (File.Exists(cpg))
        {
            string label = File.ReadAllText(cpg).Trim();
            try { enc = int.TryParse(label, out int cp) ? Encoding.GetEncoding(cp) : Encoding.GetEncoding(label); } catch { }
        }

        stream.Position = 32;
        byte[] descriptors = new byte[headerLength - 32];
        stream.ReadExactly(descriptors);
        var fields = new List<Field>();
        int fieldOffset = 1;
        for (int offset = 0; offset + 32 <= descriptors.Length && descriptors[offset] != 0x0D; offset += 32)
        {
            string name = Encoding.ASCII.GetString(descriptors, offset, 11).TrimEnd('\0', ' ');
            char type = (char)descriptors[offset + 11];
            byte width = descriptors[offset + 16], decimals = descriptors[offset + 17];
            if (string.IsNullOrWhiteSpace(name) || fieldOffset + width > recordLength)
                throw new InvalidDataException("Campo DBF inválido.");
            fields.Add(new Field(name, type, width, decimals));
            fieldOffset += width;
        }
        if (fields.Count == 0 || fieldOffset != recordLength)
            throw new InvalidDataException("Estrutura de campos DBF inconsistente.");

        stream.Position = headerLength + (long)recordIndex * recordLength;
        byte[] row = new byte[recordLength];
        stream.ReadExactly(row);
        int limit = Math.Min(fields.Count, Math.Max(0, maxFields));
        var selectedFields = fields.Take(limit).ToArray();
        var values = new string[limit];
        int valueOffset = 1;
        for (int column = 0; column < limit; column++)
        {
            Field field = fields[column];
            string value = enc.GetString(row, valueOffset, field.Width).Trim();
            values[column] = field.Type == 'D' && value.Length == 8 ? DisplayDate(value) : value;
            valueOffset += field.Width;
        }
        return (selectedFields, values);
    }

    internal string ReadValue(byte[] row, int column)
    {
        var f = Fields[column]; int offset = FieldOffset(column);
        string value = encoding.GetString(row, offset, f.Width).Trim();
        return f.Type == 'D' && value.Length == 8 ? DisplayDate(value) : value;
    }
    internal static string DisplayDate(string value)
    {
        if (DateTime.TryParseExact(value, ["yyyyMMdd", "yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy"], CultureInfo.GetCultureInfo("pt-BR"), DateTimeStyles.None, out var date)) return date.ToString("dd/MM/yyyy", CultureInfo.GetCultureInfo("pt-BR"));
        throw new InvalidDataException($"Data inválida: {value}.");
    }
    internal int EncodedLength(string value) => encoding.GetByteCount(value);
    internal void AddField(string name, char type, int? requestedWidth = null)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 10 || name.Any(ch => !(ch <= 127 && (char.IsLetterOrDigit(ch) || ch == '_')))) throw new InvalidDataException("Nome de campo DBF inválido: use até 10 letras, números ou sublinhados ASCII.");
        if (Fields.Count >= 255 || Fields.Any(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException("O campo já existe ou o limite de campos foi atingido.");
        int width = requestedWidth ?? (type switch { 'N' => 20, 'D' => 8, _ => 80 });
        if (width < 1 || width > 254) throw new InvalidDataException("O campo calculado ultrapassa o limite de 254 bytes do formato DBF.");
        int newLength = Fields.Sum(f => f.Width) + width + 1;
        if (newLength > ushort.MaxValue || Fields.Count * 32 + 33 > ushort.MaxValue) throw new InvalidDataException("O DBF não pode armazenar outro campo: limite de estrutura atingido.");
        Fields.Add(new Field(name, type, (byte)width, (byte)(type == 'N' ? 6 : 0)));
    }
    private int FieldOffset(int column) => 1 + Fields.Take(column).Sum(f => f.Width);

    internal void Write(DataTable table)
    {
        if (table.Rows.Count != Rows.Count || Fields.Any(field => !table.Columns.Contains(field.Name))) throw new InvalidDataException("A estrutura da tabela mudou durante a edição.");
        int headerLength = 33 + Fields.Count * 32, recordLength = 1 + Fields.Sum(f => f.Width);
        using var stream = new MemoryStream(headerLength + recordLength * Rows.Count + 1);
        byte[] header = original.AsSpan(0, 32).ToArray();
        header[1] = (byte)(DateTime.Now.Year - 1900); header[2] = (byte)DateTime.Now.Month; header[3] = (byte)DateTime.Now.Day;
        BitConverter.GetBytes(Rows.Count).CopyTo(header, 4); BitConverter.GetBytes((ushort)headerLength).CopyTo(header, 8); BitConverter.GetBytes((ushort)recordLength).CopyTo(header, 10);
        stream.Write(header);
        for (int i = 0; i < Fields.Count; i++)
        {
            var field = Fields[i];
            if (i < initialFieldCount) { stream.Write(originalDescriptors[i]); continue; }
            byte[] descriptor = new byte[32]; Encoding.ASCII.GetBytes(field.Name).CopyTo(descriptor, 0); descriptor[11] = (byte)field.Type; descriptor[16] = field.Width; descriptor[17] = field.Decimals; stream.Write(descriptor);
        }
        stream.WriteByte(0x0D);
        for (int r = 0; r < Rows.Count; r++)
        {
            byte[] record = new byte[recordLength]; record[0] = Rows[r][0]; int dst = 1;
            for (int c = 0; c < Fields.Count; c++)
            {
                Field f = Fields[c]; byte[] cell;
                string value = Convert.ToString(table.Rows[r][f.Name], CultureInfo.CurrentCulture) ?? "";
                bool existed = c < initialFieldCount;
                string old = existed ? ReadOriginalValue(Rows[r], c) : "";
                if (existed && value == old) cell = Rows[r].AsSpan(FieldOffsetOriginal(c), originalWidths[c]).ToArray();
                else cell = Format(value, f);
                cell.CopyTo(record, dst); dst += f.Width;
            }
            stream.Write(record);
        }
        stream.WriteByte(0x1A);
        string temp = path + ".tmp";
        File.WriteAllBytes(temp, stream.ToArray()); File.Move(temp, path, true);
    }
    internal void WriteSubset(string target,HashSet<int> excluded)
    {
        int count=Rows.Count-excluded.Count;byte[] header=original.AsSpan(0,BitConverter.ToUInt16(original,8)).ToArray();
        BitConverter.GetBytes(count).CopyTo(header,4);using var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None);output.Write(header);
        for(int i=0;i<Rows.Count;i++)if(!excluded.Contains(i))output.Write(Rows[i]);output.WriteByte(0x1A);
    }
    private int FieldOffsetOriginal(int column) => 1 + originalWidths.Take(column).Sum();
    private string ReadOriginalValue(byte[] row, int col) => encoding.GetString(row, FieldOffsetOriginal(col), originalWidths[col]).Trim();
    private byte[] Format(string value, Field f)
    {
        value = value.Trim();
        if (f.Type == 'C')
        {
            byte[] raw = encoding.GetBytes(value); if (raw.Length > f.Width) throw new InvalidDataException($"O texto '{value}' excede {f.Width} bytes no campo {f.Name}.");
            return raw.Concat(Enumerable.Repeat((byte)' ', f.Width - raw.Length)).ToArray();
        }
        if (f.Type is 'N' or 'F')
        {
            if (value.Length == 0) return Enumerable.Repeat((byte)' ', f.Width).ToArray();
            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.CurrentCulture, out double n) && !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out n)) throw new InvalidDataException($"Valor numérico inválido em {f.Name}: {value}.");
            string formatted = n.ToString(f.Decimals > 0 ? "F" + f.Decimals : "0", CultureInfo.InvariantCulture);
            if (formatted.Length > f.Width) throw new InvalidDataException($"Valor excede a largura do campo {f.Name}.");
            return encoding.GetBytes(formatted.PadLeft(f.Width));
        }
        if (f.Type == 'D')
        {
            string date = value.Length == 0 ? "        " : TryParseDbfDate(value, out var parsed) ? parsed.ToString("yyyyMMdd", CultureInfo.InvariantCulture) : throw new InvalidDataException($"Data inválida em {f.Name}: '{value}'. Use DD/MM/AAAA.");
            return Encoding.ASCII.GetBytes(date);
        }
        if (f.Type == 'L') return Encoding.ASCII.GetBytes(value.Length == 0 ? "?" : value.Equals("1") || value.Equals("true", StringComparison.OrdinalIgnoreCase) || value.Equals("T", StringComparison.OrdinalIgnoreCase) ? "T" : "F");
        throw new InvalidDataException($"O tipo de campo {f.Name} não permite edição.");
    }

    private static bool TryParseDbfDate(string value, out DateTime parsed) =>
        DateTime.TryParseExact(
            value,
            ["dd/MM/yyyy", "d/M/yyyy", "dd/M/yyyy", "d/MM/yyyy", "yyyy-MM-dd", "yyyyMMdd"],
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out parsed);
}

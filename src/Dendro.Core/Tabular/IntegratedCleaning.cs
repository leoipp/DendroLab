using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Dendro.Core.Configuration;
using Dendro.Core.Regression;

namespace Dendro.Core.Tabular;

/// <summary>An immutable table snapshot with reversible exclusions shared across linked levels.</summary>
public sealed class IntegratedCleaning : IDisposable
{
    public sealed record LevelLink(TableSource Source, string[] Keys);
    private sealed class LinkedTable(string name)
    {
        public string Name { get; } = name;
        public int RowCount { get; set; }
        public HashSet<int> Removed { get; } = [];
        public Dictionary<string, int[]> RowsByKey { get; } = [];
    }
    private sealed record RemovalBatch(int[] Rows, int[][] LinkedRows);
    public TableSource Original { get; }
    public TableSource Snapshot { get; }
    public JsonObject[] Charts { get; }
    public int RowCount { get; }
    public int RemovedCount => removed.Count;
    public int IntegratedRemovedCount => linkedTables.Sum(table => table.Removed.Count);
    public int IntegratedLevelCount => linkedTables.Count;
    public bool CanUndo => history.Count > 0;
    private readonly HashSet<int> removed = [];
    private readonly Stack<RemovalBatch> history = new();
    private readonly List<LinkedTable> linkedTables = [];
    private readonly Dictionary<int,string?>[] rowKeys;
    private bool disposed;

    private IntegratedCleaning(TableSource original, string snapshot, JsonObject[] charts, int rows, IEnumerable<LinkedTable> links, Dictionary<int,string?>[] keys)
    { Original = original; Snapshot = new(snapshot,"Dados"); Charts = charts; RowCount = rows; linkedTables.AddRange(links); rowKeys=keys; }

    public static IntegratedCleaning Create(TableSource source, IReadOnlyList<JsonObject> templates, string snapshot,
        CancellationToken cancellation = default, IProgress<TableProgress>? progress = null,
        IReadOnlyList<LevelLink>? levelLinks = null)
    {
        if (templates.Count < 2) throw new InvalidDataException("Selecione pelo menos dois gráficos da mesma tabela.");
        if (File.Exists(snapshot)) throw new IOException("A cópia de trabalho já existe.");
        using var cursor = new TableCursor(source);
        int Column(string name) => Array.IndexOf(cursor.Columns,name) is int i && i >= 0 ? i : throw new InvalidDataException("Coluna ausente: "+name);
        var configs = templates.Select(t=>t.DeepClone().AsObject()).ToArray();
        var fields = configs.Select(c=>(X:Column(c.S("x")),Y:Column(c.S("y")),Group:c.S("stratum").Length>0?Column(c.S("stratum")):-1)).ToArray();
        var links = (levelLinks ?? []).Select(link =>
        {
            if (link.Keys.Length == 0) throw new InvalidDataException("Cada nível integrado precisa de uma chave de vínculo.");
            var primaryColumns = link.Keys.Select(Column).ToArray();
            var linkedColumns = new int[link.Keys.Length];
            using var linkedCursor = new TableCursor(link.Source);
            for (int i = 0; i < link.Keys.Length; i++)
            {
                linkedColumns[i] = Array.IndexOf(linkedCursor.Columns, link.Keys[i]);
                if (linkedColumns[i] < 0) throw new InvalidDataException("Chave ausente no nível integrado: " + link.Keys[i]);
            }
            return (link, primaryColumns, linkedColumns);
        }).ToArray();
        var rowKeys = links.Select(_ => new Dictionary<int,string?>()).ToArray();
        foreach(var c in configs)
        {
            foreach(string key in new[]{"excluded","fits","fit_signature","selected_fit","selected_fits","frontier_points","frontier"})c.Remove(key);
            c["show_removed"] = false;
        }
        var points = configs.Select(_=>new JsonArray()).ToArray();var invalid = new int[configs.Length];
        var updates = new TableProgressReporter(progress);int line = 0;
        double Number(object? value) => double.TryParse(TableCursor.Text(value).Trim().Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out double n)?n:double.NaN;
        var linkedTables = new List<LinkedTable>();
        try
        {
            using(var writer = new CompactBankWriter(snapshot))
            {
                string table = writer.AddTable(cursor.Columns,"Dados");
                foreach(var row in cursor.Rows())
                {
                    cancellation.ThrowIfCancellationRequested();line=checked(line+1);writer.AddOwned(table,row);
                    bool hasChartPoint = false;
                    for(int i=0;i<configs.Length;i++)
                    {
                        var c=configs[i];var f=fields[i];string group=f.Group<0?"Global":TableCursor.Text(row[f.Group]);
                        if((c.B("group_selected")||c.S("group").Length>0)&&c.S("group")!=group)continue;
                        double x=Number(row[f.X]),y=Number(row[f.Y]);
                        if(!double.IsFinite(x)||!double.IsFinite(y)||(c.B("log_x")&&x<=0)||(c.B("log_y")&&y<=0)){invalid[i]++;continue;}
                        points[i].Add(new JsonObject{["x"]=x,["y"]=y,["row"]=line,["group"]=group,["excluded"]=false});hasChartPoint=true;
                    }
                    if (hasChartPoint)
                        for (int i=0;i<links.Length;i++) rowKeys[i][line]=Key(links[i].primaryColumns.Select(index=>row[index]));
                    if((line&2047)==0)updates.Report(cursor.TotalRows>0?95d*line/cursor.TotalRows:null,$"Preparando gráficos vinculados: {line:N0} linhas",line);
                }
                for (int i=0;i<links.Length;i++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var link = links[i].link;var keyColumns=links[i].linkedColumns;
                    using var linkedCursor = new TableCursor(link.Source);
                    string name = link.Source.Table.Length > 0 ? link.Source.Table : "Nível " + (i + 1);
                    string tableId = writer.AddTable(linkedCursor.Columns, name);
                    var byKey = new Dictionary<string,List<int>>(StringComparer.Ordinal);
                    int linkedRow = 0;
                    foreach (var row in linkedCursor.Rows())
                    {
                        cancellation.ThrowIfCancellationRequested();linkedRow=checked(linkedRow+1);writer.AddOwned(tableId,row);
                        string? key = Key(keyColumns.Select(index=>row[index]));
                        if(key!=null){if(!byKey.TryGetValue(key,out var matches))byKey[key]=matches=[];matches.Add(linkedRow);}
                    }
                    var state = new LinkedTable(name);
                    state.RowCount=linkedRow;
                    foreach(var (key, matches) in byKey)state.RowsByKey[key]=matches.ToArray();
                    linkedTables.Add(state);
                }
                writer.Complete();
            }
            var charts=new JsonObject[configs.Length];
            for(int i=0;i<configs.Length;i++)
            {
                if(points[i].Count==0)throw new InvalidDataException("Gráfico sem pares numéricos válidos: "+configs[i].S("title"));
                var bounds=ChartBounds.Calculate(points[i].Select(p=>(p.N("x"),p.N("y"))),configs[i]);
                _=ChartTicks.Create(bounds.XMin,bounds.XMax,configs[i].N("x_tick_step"),configs[i].B("log_x"));
                _=ChartTicks.Create(bounds.YMin,bounds.YMax,configs[i].N("y_tick_step"),configs[i].B("log_y"));
                if(configs[i].S("stratum").Length>0)
                {
                    var colors=configs[i]["group_colors"]?.DeepClone().AsObject()??new JsonObject();int color=0;
                    foreach(string group in points[i].Select(p=>p.S("group")).Distinct().Order(StringComparer.Ordinal))
                        if(colors[group]==null)colors[group]=ChartPalette.At(color++);
                    configs[i]["group_colors"]=colors;
                }
                charts[i]=new JsonObject{["chart"]=configs[i],["points"]=points[i],["curves"]=new JsonArray(),["invalid"]=invalid[i]};
            }
            updates.Report(100,$"Limpeza integrada: {line:N0} linhas e {charts.Length} gráficos",line,true);
            return new(source,snapshot,charts,line,linkedTables,rowKeys);
        }
        catch { if(File.Exists(snapshot))File.Delete(snapshot);throw; }
    }

    public int Remove(IEnumerable<int> rows)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        var requested=rows.Distinct().ToArray();
        if(requested.Any(r=>r<1||r>RowCount))throw new InvalidDataException("Linha fora da cópia de trabalho.");
        int[] added=requested.Where(r=>!removed.Contains(r)).ToArray();
        if(added.Length==0)return 0;
        var linkedAdded = new int[linkedTables.Count][];
        for(int i=0;i<linkedTables.Count;i++)
        {
            var linked=linkedTables[i];var matches=new HashSet<int>();
            foreach(int row in added)
                if(rowKeys[i].TryGetValue(row,out var key) && key!=null && linked.RowsByKey.TryGetValue(key,out var linkedRowsForKey))
                    foreach(int linkedRow in linkedRowsForKey)if(!linked.Removed.Contains(linkedRow))matches.Add(linkedRow);
            linkedAdded[i]=matches.ToArray();
        }
        foreach(int row in added)removed.Add(row);
        for(int i=0;i<linkedTables.Count;i++)foreach(int row in linkedAdded[i])linkedTables[i].Removed.Add(row);
        history.Push(new(added,linkedAdded));Mark(added,true);return added.Length;
    }

    public int Undo()
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(!history.TryPop(out var batch))return 0;
        foreach(int row in batch.Rows)removed.Remove(row);
        for(int i=0;i<linkedTables.Count;i++)foreach(int row in batch.LinkedRows[i])linkedTables[i].Removed.Remove(row);
        Mark(batch.Rows,false);return batch.Rows.Length;
    }

    private static string? Key(IEnumerable<object?> values)
    {
        var parts=values.Select(TableCursor.Text).ToArray();
        return parts.Any(string.IsNullOrWhiteSpace)?null:string.Join('\u001f',parts);
    }

    private void Mark(int[] rows,bool excluded)
    {
        foreach(var chart in Charts)
        {
            var points=chart["points"]!.AsArray();
            foreach(int row in rows)
            {
                int lo=0,hi=points.Count-1;
                while(lo<=hi){int mid=lo+(hi-lo)/2;int id=(int)points[mid].N("row");if(id==row){points[mid]!["excluded"]=excluded;break;}if(id<row)lo=mid+1;else hi=mid-1;}
            }
        }
    }

    public void Export(string output,CancellationToken cancellation=default,IProgress<TableProgress>? progress=null)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        string absolute=Path.GetFullPath(output);
        if(new[]{Original.Path,Snapshot.Path,CompactBankFile.Location(Original.Path).File}.Any(p=>string.Equals(Path.GetFullPath(p),absolute,StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Escolha outro arquivo para preservar a tabela original e a cópia de trabalho.");
        string extension=Path.GetExtension(output).ToLowerInvariant();
        if(extension is not(".xlsx" or ".csv" or ".dlb"))throw new InvalidDataException("Exporte em Excel, CSV ou DLB.");
        if(linkedTables.Count>0&&extension!=".dlb")throw new InvalidOperationException("A integração entre níveis precisa ser exportada em DLB para manter todas as tabelas vinculadas.");
        var exclusions=removed.ToHashSet();var updates=new TableProgressReporter(progress);
        ProjectStore.AtomicWrite(output,temporary=>
        {
            using var cursor=new TableCursor(Snapshot);
            IEnumerable<object?[]> Rows()
            {
                int line=0;
                foreach(var row in cursor.Rows())
                {
                    cancellation.ThrowIfCancellationRequested();line++;
                    if((line&2047)==0)updates.Report(99d*line/Math.Max(1,RowCount),$"Exportando tabela limpa: {line:N0} linhas",line);
                    if(!exclusions.Contains(line))yield return row;
                }
            }
            if(extension==".dlb")
            {
                using var writer=new CompactBankWriter(temporary);
                string id=writer.AddTable(cursor.Columns,"Dados");foreach(var row in Rows())writer.Add(id,row);
                for(int i=0;i<linkedTables.Count;i++)
                {
                    cancellation.ThrowIfCancellationRequested();var linked=linkedTables[i];using var linkedCursor=new TableCursor(new(Snapshot.Path,linked.Name));
                    string linkedId=writer.AddTable(linkedCursor.Columns,linked.Name);int linkedLine=0;
                    foreach(var linkedRow in linkedCursor.Rows()){cancellation.ThrowIfCancellationRequested();linkedLine++;if(!linked.Removed.Contains(linkedLine))writer.Add(linkedId,linkedRow);}
                }
                cancellation.ThrowIfCancellationRequested();writer.Complete();
            }
            else if(extension==".csv")
            { using var writer=new StreamWriter(temporary,false,new UTF8Encoding(true));string Cell(object? value)=>"\""+TableCursor.Text(value).Replace("\"","\"\"")+"\"";writer.WriteLine(string.Join(";",cursor.Columns.Select(c=>Cell(c))));foreach(var row in Rows())writer.WriteLine(string.Join(";",row.Select(Cell))); }
            else
            { if(!TableTools.FitsExcel(RowCount-exclusions.Count,cursor.Columns.Length))throw new InvalidOperationException("A tabela ultrapassa o limite do Excel. Exporte em CSV ou DLB.");StreamingExcelWriter.Write(temporary,cursor.Columns,Rows(),cancellation); }
            cancellation.ThrowIfCancellationRequested();
        },true);
        updates.Report(100,$"Tabela limpa exportada: {RowCount-exclusions.Count:N0} linhas e {linkedTables.Count} níveis integrados",RowCount,true);
    }

    public TableResult[] ExportSeparateTables(string folder,string baseName,CancellationToken cancellation=default,
        IProgress<TableProgress>? progress=null)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        Directory.CreateDirectory(folder);
        var sources=new List<(string Name,string SnapshotName,HashSet<int> Removed,long Rows)>
        {
            (Original.Table.Length>0?Original.Table:"Dados","Dados",removed,RowCount)
        };
        sources.AddRange(linkedTables.Select(table=>(table.Name,table.Name,table.Removed,(long)table.RowCount)));
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var outputs=new List<string>();var results=new List<TableResult>();
        long total=sources.Sum(source=>source.Rows);long written=0;var updates=new TableProgressReporter(progress);
        try
        {
            foreach(var source in sources)
            {
                cancellation.ThrowIfCancellationRequested();
                string stem=sources.Count==1?TableTools.SuggestedName(baseName):TableTools.SuggestedName(baseName+"_"+TableTools.SuggestedName(source.Name));
                for(int suffix=2;!names.Add(stem);suffix++)stem=TableTools.SuggestedName(baseName+"_"+TableTools.SuggestedName(source.Name)+"_"+suffix);
                string path=Path.Combine(folder,stem+CompactBankReader.Extension);
                if(File.Exists(path))throw new IOException("Já existe uma cópia temporária da tabela limpa: "+Path.GetFileName(path));
                ProjectStore.AtomicWrite(path,temporary=>
                {
                    using var cursor=new TableCursor(new(Snapshot.Path,source.SnapshotName));
                    using var writer=new CompactBankWriter(temporary);string id=writer.AddTable(cursor.Columns,source.Name);long line=0;
                    foreach(var row in cursor.Rows())
                    {
                        cancellation.ThrowIfCancellationRequested();line++;
                        if(!source.Removed.Contains(checked((int)line)))writer.AddOwned(id,row);
                        written++;
                        if((written&2047)==0)updates.Report(total>0?99d*written/total:null,$"Preparando {source.Name}: {written:N0} de {total:N0} linhas",written);
                    }
                    writer.Complete();
                });
                outputs.Add(path);results.Add(new(path,source.Name,source.Rows-source.Removed.Count));
            }
            updates.Report(100,$"{results.Count:N0} tabelas limpas preparadas para o projeto",written,true);
            return results.ToArray();
        }
        catch
        {
            foreach(string path in outputs)if(File.Exists(path))File.Delete(path);
            throw;
        }
    }

    public void Dispose(){if(disposed)return;disposed=true;if(File.Exists(Snapshot.Path))File.Delete(Snapshot.Path);}
}

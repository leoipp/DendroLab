using System.IO;
using System.Data;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Dendro.Core.Configuration;
using Dendro.Core.Tabular;

namespace Dendro.Desktop;

internal sealed class BiologicalAssetView : ToolFormView
{
    private readonly MainWindow owner;private readonly ProjectSession session;private string[] paths=[];private bool loading;
    private readonly ComboBox basis=Ui.Combo([]),processed=Ui.Combo([]),baseSheet=Ui.Combo([]),processedSheet=Ui.Combo([]),baseKey=Ui.Combo([]),curveId=Ui.Combo([]),plantingDate=Ui.Combo([]),siteIndex=Ui.Combo([]),processingKey=Ui.Combo([]),date=Ui.Combo([]),volume=Ui.Combo([]),inventory=Ui.Combo(["Todos","IFC","IFPC"]),vector=Ui.Combo([]),vectorKey=Ui.Combo([]);
    private readonly StackPanel baseTables=new(){Visibility=Visibility.Collapsed},processedTables=new(){Visibility=Visibility.Collapsed};
    private string[] vectorPaths=[];
    private readonly ListBox columns=new(){SelectionMode=SelectionMode.Multiple,MinHeight=150,MaxHeight=300};
    private readonly TextBox prefix=Ui.Input("INV_"),name=Ui.Input("Ativo_biologico");
    private readonly TextBox throughYear=Ui.Input((DateTime.Now.Year+5).ToString(CultureInfo.InvariantCulture));
    private readonly ComboBox projectionReference=Ui.Combo(["Meio do ano (30/06)","Final do ano (31/12)","Dia e mês personalizados"]);
    private readonly TextBox projectionDay=Ui.Input("30"),projectionMonth=Ui.Input("6");
    private readonly List<BiologicalAssetFallback> fallbacks = new();
    private readonly ListBox fallbackList = new() { MinHeight=60, MaxHeight=160 };
    private readonly CheckBox useModelWhenMissing = new() { Content="Se nenhuma fonte tiver medição válida, usar a curva diretamente" };
    internal BiologicalAssetView(MainWindow owner,ProjectSession session)
    {
        this.owner=owner;this.session=session;var form=Ui.Form();SetForm(form);
        form.Children.Add(owner.ToolHeader("Ativo biológico"));
        Ui.Section(form,"Tabelas de origem");
        Ui.Field(form,"Tabela base que receberá os resultados",basis);Ui.Field(baseTables,"Tabela ou aba no arquivo base",baseSheet);form.Children.Add(baseTables);
        Ui.Field(form,"Arquivo / conjunto do processamento",processed);Ui.Field(processedTables,"Tabela ou aba do processamento",processedSheet);form.Children.Add(processedTables);
        Ui.Section(form,"Vetor para receber os valores de IMA");
        Ui.Field(form,"Vetor do Conteúdo",vector);
        Ui.Field(form,"Coluna de vínculo no vetor",vectorKey);
        Ui.AddHelp(form,"Opcional. Ao gerar o ativo, cria uma cópia do shapefile no Conteúdo, cria IMA7 e IMA7_CURVA e copia os valores prontos do resultado por PROCV. A coluna do vetor é pré-selecionada com o mesmo nome da chave da base, mas pode ser escolhida aqui. O original é preservado.");
        Ui.Section(form,"Vínculo entre a base e o processamento");
        Ui.Field(form,"Coluna de vínculo na base que receberá os resultados",baseKey);
        Ui.Field(form,"Coluna correspondente na tabela do processamento",processingKey);
        Ui.AddHelp(form,"Escolha uma coluna de cada tabela cujos valores identifiquem o mesmo talhão ou unidade. Exemplo: Código do talhão na base = Talhão no processamento. Os nomes das colunas podem ser diferentes; seus valores precisam corresponder. Para cada valor da base, será trazida a medição mais recente do processamento.");
        Ui.Field(form,"Data de medição na tabela do processamento",date);Ui.Field(form,"Volume observado no processamento (m³/ha)",volume);
        Ui.Field(form,"Índice de sítio (IS) no processamento",siteIndex);
        Ui.AddHelp(form,"Para curvas que usam IS, selecione a coluna da mesma tabela de processamento que fornece o volume observado. O IS vem da mesma medição vinculada do VTCC e é usado em F(I1, IS), F(I2, IS) e no cálculo do IMA. Com o modelo direto marcado, unidades sem medição válida usam a referência fixa salva na curva.");
        Ui.Field(form,"Tipo de inventário para buscar",inventory);inventory.SelectedIndex=0;
        Ui.Field(form,"Colunas do processamento a trazer (selecione várias)",columns);
        Ui.Section(form,"Fontes alternativas por ordem de prioridade");
        Ui.AddHelp(form,"Busca primeiro na fonte principal. Sem medição válida, tenta as alternativas abaixo na ordem indicada. Cada fonte usa a sua medição mais recente. Configure as duas chaves, data, volume, ID opcional e campos correspondentes em cada alternativa.");
        form.Children.Add(fallbackList);
        void RefreshFallbacks(int index=-1)
        {
            fallbackList.ItemsSource=fallbacks.Select((item,i)=>$"{i+1}. {item.Label}").ToArray();
            fallbackList.SelectedIndex=index;
        }
        async Task EditFallback(bool edit)
        {
            var source=Source(false);
            string[] baseColumns=await Task.Run(()=>{using var cursor=new TableCursor(source);return cursor.Columns;});
            int index=edit?fallbackList.SelectedIndex:-1;
            if(edit&&index<0)throw new InvalidOperationException("Selecione a fonte alternativa para editar.");
            string[] fields=columns.SelectedItems.Cast<string>().Concat(siteIndex.SelectedItem is string isColumn?[isColumn]:[]).Distinct(StringComparer.Ordinal).ToArray();
            await BiologicalAssetFallbackEditor.Show(owner,session,baseColumns,fields,item=>
            {
                if(index<0)fallbacks.Add(item);else fallbacks[index]=item;
                RefreshFallbacks(index<0?fallbacks.Count-1:index);
            },index<0?null:fallbacks[index]);
        }
        var fallbackActions=new WrapPanel();
        fallbackActions.Children.Add(Ui.AsyncButton("Adicionar fonte…",()=>owner.Execute(()=>EditFallback(false))));
        fallbackActions.Children.Add(Ui.AsyncButton("Editar…",()=>owner.Execute(()=>EditFallback(true))));
        fallbackActions.Children.Add(Ui.Button("Subir",()=>{int i=fallbackList.SelectedIndex;if(i<=0)return;(fallbacks[i-1],fallbacks[i])=(fallbacks[i],fallbacks[i-1]);RefreshFallbacks(i-1);}));
        fallbackActions.Children.Add(Ui.Button("Descer",()=>{int i=fallbackList.SelectedIndex;if(i<0||i>=fallbacks.Count-1)return;(fallbacks[i+1],fallbacks[i])=(fallbacks[i],fallbacks[i+1]);RefreshFallbacks(i+1);}));
        fallbackActions.Children.Add(Ui.Button("Remover fonte",()=>{int i=fallbackList.SelectedIndex;if(i<0)return;fallbacks.RemoveAt(i);RefreshFallbacks();}));
        form.Children.Add(fallbackActions);
        Ui.Section(form,"Projeção e IMA");
        Ui.Field(form,"Coluna com o ID da curva de crescimento e produção na base",curveId);
        Ui.AddHelp(form,"Selecione, na base que receberá os resultados, a coluna que contém o ID cadastrado em Crescimento e produção. O valor de cada linha será usado para localizar a curva vigente com esse mesmo ID e projetar o volume dessa unidade. Se a curva usar IS, o índice será lido da mesma medição de processamento que forneceu o volume observado.");
        Ui.Field(form,"Data de plantio na base que receberá os resultados",plantingDate);
        Ui.Field(form,"Projetar até o ano",throughYear);
        form.Children.Add(useModelWhenMissing);
        var modelSettings=new StackPanel { Visibility=Visibility.Collapsed };
        Ui.AddHelp(modelSettings,"Sem medição em nenhuma fonte, começa no primeiro aniversário do plantio com V = f(1). O ano desse aniversário recebe o valor inicial, e os anos seguintes usam a referência anual escolhida, até o ano final. Usa o ID da curva e o plantio da base receptora. A tabela identifica Modelo direto em AB_Metodo; AB_Data_Medicao fica vazia.");
        form.Children.Add(modelSettings);
        useModelWhenMissing.Checked+=(_,_)=>modelSettings.Visibility=Visibility.Visible;
        useModelWhenMissing.Unchecked+=(_,_)=>modelSettings.Visibility=Visibility.Collapsed;
        Ui.Field(form,"Referência anual das projeções",projectionReference);
        var referenceFields=new StackPanel { Visibility=Visibility.Collapsed };
        Ui.Field(referenceFields,"Dia da projeção anual",projectionDay);
        Ui.Field(referenceFields,"Mês da projeção anual",projectionMonth);
        form.Children.Add(referenceFields);
        projectionReference.SelectionChanged+=(_,_)=>referenceFields.Visibility=projectionReference.SelectedIndex==2?Visibility.Visible:Visibility.Collapsed;
        projectionReference.SelectedIndex=0;
        Ui.Section(form,"Nome e gravação do resultado");
        Ui.Field(form,"Prefixo para as colunas trazidas",prefix);Ui.Field(form,"Nome da tabela de ativo biológico",name);
        Ui.AddHelp(form,"Gera uma única tabela com os dados da base, a última medição e uma coluna de volume por ano, em ordem crescente. O ano da medição recebe o volume observado; os anos seguintes usam a referência escolhida. A projeção parte da data real da medição e usa Y₂ = Y₁ × F(I₂)/F(I₁) na referência anual escolhida. Todas as projeções usam a última medição real como referência fixa, sem acumular projeções. O IMA(n) = [Y₁ × F(n)/F(I₁)] / n é calculado desde a idade 1, inclusive antes da medição, até a referência do ano final. A data de cada idade é o aniversário do plantio; cada idade tem seu valor e data na mesma linha.");
        Ui.AddHelp(form,"Quando houver curva válida e volume observado, IcV = volume observado / valor estimado pela curva na idade da medição. Sem volume observado ou sem curva aplicável, IcV vale 1.");
        SetPrimaryAction(Ui.AsyncButton("Gerar ativo biológico",()=>owner.Execute(Run)));
        basis.SelectionChanged+=async(_,_)=>{if(!loading)await owner.Execute(()=>LoadTables(false));};
        processed.SelectionChanged+=async(_,_)=>{if(!loading)await owner.Execute(()=>LoadTables(true));};
        baseSheet.SelectionChanged+=async(_,_)=>{if(!loading)await owner.Execute(()=>LoadColumns(false));};
        processedSheet.SelectionChanged+=async(_,_)=>{if(!loading)await owner.Execute(()=>LoadColumns(true));};
        vector.SelectionChanged+=async(_,_)=>{if(!loading)await owner.Execute(LoadVectorColumns);};
        baseKey.SelectionChanged+=(_,_)=>
        {
            if(baseKey.SelectedItem is string key&&vectorKey.Items.Contains(key))vectorKey.SelectedItem=key;
        };
        foreach(var (control,id) in new[]{(basis,"Base"),(processed,"Processing"),(baseKey,"BaseKey"),(curveId,"CurveId"),(plantingDate,"PlantingDate"),(siteIndex,"SiteIndex"),(processingKey,"ProcessingKey"),(date,"Date"),(volume,"Volume")})System.Windows.Automation.AutomationProperties.SetAutomationId(control,"BiologicalAsset."+id);
        System.Windows.Automation.AutomationProperties.SetAutomationId(vector,"BiologicalAsset.Vector");
        System.Windows.Automation.AutomationProperties.SetAutomationId(vectorKey,"BiologicalAsset.VectorKey");
        System.Windows.Automation.AutomationProperties.SetAutomationId(throughYear,"BiologicalAsset.ThroughYear");
    }
    internal async Task Initialize()
    {
        loading=true;paths=session.Files.Where(session.IsTabular).ToArray();basis.ItemsSource=processed.ItemsSource=paths.Select(p=>session.ContentName(p)).ToArray();
        vectorPaths=session.Files.Where(path=>Path.GetExtension(path).Equals(".shp",StringComparison.OrdinalIgnoreCase)).ToArray();
        vector.ItemsSource=vectorPaths.Select(path=>session.ContentName(path)).ToArray();
        int preferredBase=Array.FindIndex(paths,path=>string.Equals(Path.GetFileNameWithoutExtension(path),"BASE_ATIVO",StringComparison.OrdinalIgnoreCase));
        basis.SelectedIndex=preferredBase>=0?preferredBase:paths.Length>0?0:-1;
        var latest=session.Meta.Arr("processing_results").OrderByDescending(r=>r.S("created")).FirstOrDefault();
        processed.SelectedIndex=Array.IndexOf(paths,latest.S("path"));loading=false;
        if(basis.SelectedIndex>=0)await LoadTables(false);
        if(processed.SelectedIndex>=0)await LoadTables(true);
        if(vector.Items.Count>0)vector.SelectedIndex=-1;
    }
    private async Task LoadVectorColumns()
    {
        if(vector.SelectedIndex<0||vector.SelectedIndex>=vectorPaths.Length){vectorKey.ItemsSource=Array.Empty<string>();return;}
        string path=session.Resolve(vectorPaths[vector.SelectedIndex]);
        string[] fields=await Task.Run(()=>DbfTable.Read(Path.ChangeExtension(path,".dbf")).Fields.Select(field=>field.Name).ToArray());
        vectorKey.ItemsSource=fields;
        string? baseColumn=baseKey.SelectedItem as string;
        vectorKey.SelectedItem=fields.FirstOrDefault(field=>field.Equals(baseColumn,StringComparison.OrdinalIgnoreCase))
            ??fields.FirstOrDefault(field=>field.Equals("Talhão",StringComparison.OrdinalIgnoreCase)||field.Equals("Talhao",StringComparison.OrdinalIgnoreCase)||field.Equals("Chave",StringComparison.OrdinalIgnoreCase));
        if(vectorKey.SelectedIndex<0&&fields.Length>0)vectorKey.SelectedIndex=0;
    }
    private async Task LoadTables(bool processing)
    {
        var selector=processing?processed:basis;var sheet=processing?processedSheet:baseSheet;if(selector.SelectedIndex<0)return;
        string selectedPath=paths[selector.SelectedIndex];
        var names=await Task.Run(()=>TableStore.Tables(session.Resolve(selectedPath)));
        names=names.Where(n=>!n.StartsWith(Dendro.Core.Processing.ProcessingHistory.InternalPrefix,StringComparison.Ordinal)).ToArray();
        loading=true;sheet.ItemsSource=names;string previous=session.ExcelOptions(paths[selector.SelectedIndex]).S("sheet");sheet.SelectedItem=names.Contains(previous)?previous:names.FirstOrDefault();
        (processing?processedTables:baseTables).Visibility=Visibility.Visible;loading=false;
        if(names.Length>0)await LoadColumns(processing);
    }
    private async Task LoadColumns(bool processing)
    {
        var selected=Source(processing);var names=await Task.Run(()=>{using var cursor=new TableCursor(selected);return cursor.Columns;});
        var key=processing?processingKey:baseKey;key.ItemsSource=names;key.SelectedItem=names.FirstOrDefault(c=>c is "Talhão" or "Chave");if(key.SelectedIndex<0&&names.Length>0)key.SelectedIndex=0;
        if(!processing)
        {
            curveId.ItemsSource=names;curveId.SelectedItem=names.FirstOrDefault(c=>c is "ID_Curva" or "ID Curva" or "Codigo_Curva" or "Código da curva");
            string configuredPlanting=session.Data!.At("cadastro.colunas").S("data_plantio","Data de Plantio");
            plantingDate.ItemsSource=names;plantingDate.SelectedItem=names.FirstOrDefault(c=>c==configuredPlanting)
                ??names.FirstOrDefault(c=>c is "Data_Plantio" or "Data de Plantio" or "Data Plantio");
        }
        if(processing)
        {
            date.ItemsSource=names;date.SelectedItem=names.FirstOrDefault(c=>c is "Data_Medicao" or "Data" or "Data de medição");
            volume.ItemsSource=names;volume.SelectedItem=names.FirstOrDefault(c=>c is "VTCC_m3_ha" or "Volume_m3_ha" or "VTCC_ha" or "VCCC_ha");
            siteIndex.ItemsSource=names;siteIndex.SelectedItem=names.FirstOrDefault(c=>c.Equals("IS",StringComparison.OrdinalIgnoreCase)||c.Equals("Indice_Sitio",StringComparison.OrdinalIgnoreCase)||c.Equals("Índice de sítio",StringComparison.OrdinalIgnoreCase));
            columns.ItemsSource=names;foreach(string c in names.Where(c=>c is "VTCC_m3_ha" or "Volume_m3_ha" or "VTCC_ha" or "Fustes_ha" or "VMI_m3_fuste" or "VMI" or "Idade_anos"))columns.SelectedItems.Add(c);
            inventory.IsEnabled=names.Contains("Tipo_Inventario");inventory.SelectedIndex=inventory.IsEnabled?session.Data!.At("processador").S("inventory_type") switch{"IFC"=>1,"IFPC"=>2,_=>0}:0;
        }
    }
    private TableSource Source(bool processing)
    {
        var choice=processing?processed:basis;var sheet=processing?processedSheet:baseSheet;
        if(choice.SelectedIndex<0||sheet.SelectedItem is not string table)throw new InvalidOperationException("Selecione a tabela base e o resultado do processamento.");
        string path=paths[choice.SelectedIndex];return new(session.Resolve(path),table,session.IsSpreadsheet(path)?(int)session.ExcelOptions(path).N("header_row",1):1);
    }
    internal async Task Run()
    {
        var source=Source(false);var processing=Source(true);
        if(baseKey.SelectedItem is not string b||processingKey.SelectedItem is not string p||date.SelectedItem is not string d
            )throw new InvalidOperationException("Selecione a coluna de vínculo na base que receberá os resultados, a coluna correspondente no processamento e a data de medição do processamento. Resultados antigos sem Data_Medicao precisam ser reprocessados.");
        bool projectionRequested=curveId.SelectedItem is string||plantingDate.SelectedItem is string;
        string curveColumn=curveId.SelectedItem as string??"",plantedColumn=plantingDate.SelectedItem as string??"",volumeColumn=volume.SelectedItem as string??"";
        int finalYear=0;
        int referenceMonth=projectionReference.SelectedIndex==1?12:6;
        int referenceDay=projectionReference.SelectedIndex==1?31:30;
        if(projectionRequested&&projectionReference.SelectedIndex==2
            &&(!int.TryParse(projectionMonth.Text,out referenceMonth)||!int.TryParse(projectionDay.Text,out referenceDay)))
            throw new InvalidOperationException("Informe o dia e o mês da referência anual.");
        if(projectionRequested&&(curveColumn.Length==0||plantedColumn.Length==0||volumeColumn.Length==0))
            throw new InvalidOperationException("Para projetar, selecione na base a coluna com o ID da curva de Crescimento e produção e a data de plantio; no processamento, selecione o volume observado.");
        if(projectionRequested&&(!int.TryParse(throughYear.Text.Trim(),NumberStyles.Integer,CultureInfo.CurrentCulture,out finalYear)
            ||finalYear<1800||finalYear>9999))throw new InvalidOperationException("Informe um ano final entre 1800 e 9999.");
        if(useModelWhenMissing.IsChecked==true&&!projectionRequested)
            throw new InvalidOperationException("Para usar o modelo direto, selecione o ID da curva e a data de plantio na base.");
        if(vector.SelectedIndex>=0&&(!projectionRequested||vectorKey.SelectedItem is not string))
            throw new InvalidOperationException("Para gravar IMA7 no shapefile, selecione uma curva de projeção e a coluna de vínculo do vetor.");
        string outputName=TableTools.SuggestedName(name.Text);if(string.IsNullOrWhiteSpace(outputName))throw new InvalidOperationException("Informe o nome do resultado.");
        string path=Path.Combine(session.ProjectWorkFolder(),outputName+".dlb");
        if(CompactBankFile.Exists(session.Resolve(Path.Combine(session.Meta.S("database_path"),outputName+".dlb"))))throw new InvalidOperationException("Já existe uma tabela com esse nome no arquivo do projeto. Escolha outro nome.");
        bool useDirectModel=useModelWhenMissing.IsChecked==true;
        var curves=projectionRequested?ActiveCurves(!useDirectModel):[];
        if(projectionRequested&&curves.Length==0)throw new InvalidOperationException("Cadastre e marque como vigente ao menos uma curva de crescimento com ID correspondente aos talhões.");
        if(projectionRequested&&!useDirectModel&&curves.Any(curve=>curve.SiteIndexSymbol.Length>0)&&siteIndex.SelectedItem is not string)
            throw new InvalidOperationException("Para projetar uma curva que usa IS a partir do volume observado, selecione na base a coluna com o índice de sítio de cada unidade.");
        var selectedColumns=columns.SelectedItems.Cast<string>().Concat(volumeColumn.Length>0?[volumeColumn]:[]).Distinct(StringComparer.Ordinal).ToArray();
        var options=new BiologicalAssetOptions(b,p,d,selectedColumns,prefix.Text,inventory.SelectedIndex==1?"IFC":inventory.SelectedIndex==2?"IFPC":"",
            true,plantedColumn,curveColumn,volumeColumn,finalYear,curves,referenceMonth,referenceDay,
            fallbacks.ToArray(),useDirectModel,siteIndex.SelectedItem as string??"");
        var progress=owner.StartTableOperation("Buscando as medições mais recentes para o ativo biológico…");var cancellation=owner.OperationCancellation;
        try
        {
            var result=await Task.Run(()=>BiologicalAsset.Join(source,processing,options,path,cancellation,progress));
            string[] resultTables=await Task.Run(()=>TableStore.Tables(path));
            var previousFiles=session.Files.ToHashSet(StringComparer.OrdinalIgnoreCase);
            await session.AddTableResults([new(path,"Ativo biológico",result.BaseRows)],paths[basis.SelectedIndex],source.Table);
            string reference=session.Files.Single(file=>!previousFiles.Contains(file));
            var entry=session.Meta.Arr("derived_tables").OfType<JsonObject>().Last(item=>item.S("path")==reference);
            if(resultTables.Length>1)
                entry["sheets"]=new JsonArray(resultTables.Select(table=>(JsonNode?)JsonValue.Create(table)).ToArray());
            else entry.Remove("sheets");
            session.Touch();
            owner.Log($"Fontes alternativas: {result.FallbackLinked:N0} vinculados; modelo direto: {result.ModelOnly:N0} unidades calculadas.");
            owner.Log(projectionRequested?$"Ativo biológico: {result.Linked:N0} vinculados; {result.ProjectedRows:N0} projeções anuais; {result.ImaRows:N0} idades de IMA."
                :$"Ativo biológico: {result.Linked:N0} vinculados; {result.Missing:N0} sem medição válida; {result.Ambiguous:N0} conflitos na data mais recente.");
            if(projectionRequested)
            {
                owner.Log($"Diagnóstico da projeção: {result.Missing:N0} sem medição; {result.Ambiguous:N0} chaves ambíguas; {result.MissingPlantingDates:N0} datas de plantio/idades inválidas; {result.MissingCurves:N0} IDs sem curva vigente; {result.InvalidVolumes:N0} volumes ou avaliações de curva inválidos; {result.InvalidSiteIndexes:N0} IS ausentes ou inválidos.");
                if(result.ProjectedRows==0)
                    throw new InvalidOperationException("O vínculo foi salvo, mas nenhuma projeção anual foi calculada. Confira o Histórico e a coluna AB_Projecao_Status. A referência do ano final precisa ser posterior à medição. Chaves que reúnem parcelas distintas precisam de um resumo por talhão ou de uma chave que identifique cada parcela.");
            }
            if(vector.SelectedIndex>=0)
            {
                if(vector.SelectedIndex>=vectorPaths.Length||vectorKey.SelectedItem is not string shapeKey)
                    throw new InvalidOperationException("Selecione o shapefile e a coluna de vínculo que receberão IMA7.");
                string shapePath=session.Resolve(vectorPaths[vector.SelectedIndex]);
                string generatedAssetPath=session.Resolve(reference);
                string resultTable=TableStore.Tables(generatedAssetPath).FirstOrDefault()??throw new InvalidDataException("A tabela completa do ativo biológico não foi encontrada no projeto.");
                var vectorResult=await Task.Run(()=>CreateImaVectorCopy(shapePath,generatedAssetPath,resultTable,b,shapeKey));
                session.AddFile(vectorResult.Path);
                owner.Log($"Merge concluído: coluna {b} do Ativo com {shapeKey} do shapefile; campos de origem {vectorResult.ImaSource} e {vectorResult.CurveSource}. Correspondências {vectorResult.Matched:N0}/{vectorResult.Total:N0}; IMA7 preenchido em {vectorResult.ImaFilled:N0} e IMA7-Curva em {vectorResult.CurveFilled:N0}. Cópia adicionada ao Conteúdo: {Path.GetFileName(vectorResult.Path)}.");
            }
            await owner.OpenTable(reference,"Ativo biológico");
        }
        finally{if(File.Exists(path))File.Delete(path);}
    }

    private static (string Path,int Total,int Matched,int ImaFilled,int CurveFilled,string ImaSource,string CurveSource) CreateImaVectorCopy(string sourceShape,string assetPath,string tableName,string baseKey,string shapeKey)
    {
        if(!File.Exists(sourceShape))throw new FileNotFoundException("O shapefile selecionado não existe mais.",sourceShape);
        string directory=Path.GetDirectoryName(sourceShape)!,stem=Path.GetFileNameWithoutExtension(sourceShape);
        string outputStem=Path.Combine(directory,stem+"_IMA7");
        for(int suffix=2;File.Exists(outputStem+".shp")||File.Exists(outputStem+".dbf");suffix++)outputStem=Path.Combine(directory,stem+"_IMA7_"+suffix.ToString(CultureInfo.InvariantCulture));
        string[] sidecars=[".shp",".shx",".dbf",".prj",".cpg",".qix",".sbn",".sbx",".shp.xml"];
        string shapefile=outputStem+".shp";
        try
        {
        foreach(string extension in sidecars)
        {
            string source=extension==".shp.xml"?sourceShape+".xml":Path.ChangeExtension(sourceShape,extension);
            if(File.Exists(source))File.Copy(source,outputStem+extension,false);
        }
        var (dbf,attributes)=VectorAttributeTable.Prepare(shapefile);
        int vectorKeyIndex=attributes.Columns.Cast<DataColumn>().Select((column,index)=>(column,index))
            .FirstOrDefault(item=>item.column.ColumnName.Equals(shapeKey,StringComparison.OrdinalIgnoreCase)).index;
        if(vectorKeyIndex<0||!attributes.Columns[vectorKeyIndex].ColumnName.Equals(shapeKey,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"A coluna de vínculo '{shapeKey}' não existe no DBF do shapefile.");
        bool numericKey=dbf.Fields[vectorKeyIndex].Type is 'N' or 'F' or 'I';
        string NormalizeKey(string value)
        {
            value=value.Trim();
            return numericKey&&double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out double number)
                ?number.ToString("G17",CultureInfo.InvariantCulture):value;
        }
        int matched=0,imaFilled=0,curveFilled=0;string imaSource="",curveSource="";
        using(var asset=new TableCursor(new TableSource(assetPath,tableName)))
        {
            int keyIndex=Array.FindIndex(asset.Columns,column=>column.Equals(baseKey,StringComparison.OrdinalIgnoreCase));
            int imaIndex=Array.FindLastIndex(asset.Columns,column=>column.Equals("IMA7",StringComparison.OrdinalIgnoreCase)||column.StartsWith("IMA7_",StringComparison.OrdinalIgnoreCase));
            int curveIndex=Array.FindLastIndex(asset.Columns,column=>column.Equals("IMA7-Curva",StringComparison.OrdinalIgnoreCase)||column.StartsWith("IMA7-Curva_",StringComparison.OrdinalIgnoreCase));
            if(keyIndex<0)throw new InvalidDataException($"A coluna de vínculo '{baseKey}' não existe no resultado do ativo biológico.");
            if(imaIndex<0||curveIndex<0||imaIndex>=curveIndex)
                throw new InvalidOperationException("As colunas IMA7 e IMA7-Curva não existem no resultado completo do Ativo biológico.");
            imaSource=asset.Columns[imaIndex];curveSource=asset.Columns[curveIndex];
            var values=new Dictionary<string,(string Ima,string Curve)>(StringComparer.Ordinal);
            foreach(var row in asset.Rows())
            {
                string key=NormalizeKey(TableCursor.Text(row[keyIndex]));if(key.Length==0)continue;
                var pair=(TableCursor.Text(row[imaIndex]),TableCursor.Text(row[curveIndex]));
                if(!values.ContainsKey(key))values[key]=pair;
            }
            if(!attributes.Columns.Contains("IMA7")){dbf.AddField("IMA7",'N',20);attributes.Columns.Add("IMA7",typeof(string));}
            const string shapeCurveField="IMA7_CURVA";
            if(!attributes.Columns.Contains(shapeCurveField)){dbf.AddField(shapeCurveField,'N',20);attributes.Columns.Add(shapeCurveField,typeof(string));}
            foreach(DataRow row in attributes.Rows){row["IMA7"]="";row[shapeCurveField]="";}
            for(int row=0;row<attributes.Rows.Count;row++)
            {
                string key=NormalizeKey(Convert.ToString(attributes.Rows[row][vectorKeyIndex],CultureInfo.InvariantCulture)??"");
                if(key.Length==0||!values.TryGetValue(key,out var pair))continue;
                matched++;
                attributes.Rows[row]["IMA7"]=pair.Ima;
                attributes.Rows[row][shapeCurveField]=pair.Curve;
                if(!string.IsNullOrWhiteSpace(pair.Ima))imaFilled++;
                if(!string.IsNullOrWhiteSpace(pair.Curve))curveFilled++;
            }

        }
        if(matched==0)throw new InvalidDataException($"Nenhuma chave do shapefile ({shapeKey}) correspondeu à chave do Ativo ({baseKey}); a cópia não foi gerada.");
        if(imaFilled==0||curveFilled==0)throw new InvalidDataException($"O resultado completo do Ativo não tem valores para {imaSource} e/ou {curveSource}; a cópia do shapefile não foi gerada.");
        dbf.Write(attributes);
        return(shapefile,attributes.Rows.Count,matched,imaFilled,curveFilled,imaSource,curveSource);
        }
        catch
        {
            foreach(string extension in sidecars){string copied=outputStem+extension;if(File.Exists(copied))File.Delete(copied);}
            throw;
        }
    }

    private BiologicalAssetCurve[] ActiveCurves(bool allowMappedSiteIndex)
    {
        var result=new List<BiologicalAssetCurve>();
        foreach(var model in session.Data!.Obj("curvas_crescimento").Arr("equacoes").OfType<JsonObject>().Where(m=>m.B("vigente",true)))
        {
            var inputs=ModelDefinition.Inputs(model,true).OfType<JsonObject>().ToArray();
            var age=inputs.SingleOrDefault(i=>i.S("simbolo")=="t");
            if(age==null)throw new InvalidOperationException($"A curva {model.S("codigo")} precisa ter exatamente uma entrada de idade (t).");
            var fixedInputs=new Dictionary<string,double>(StringComparer.Ordinal);
            var savedFixed=model["fixed_inputs"] as JsonObject;
            var savedReferences=model["fixed_input_references"] as JsonObject;
            var isInput=inputs.SingleOrDefault(i=>i.S("simbolo")!="t"&&i.S("coluna").Equals("IS",StringComparison.OrdinalIgnoreCase));
            foreach(var input in inputs.Where(i=>i.S("simbolo")!="t"))
            {
                string symbol=input.S("simbolo");
                if(!TrySavedValue(savedFixed,symbol,out double value)
                    && !TrySavedReference(savedReferences,symbol,out value))
                {
                    if(allowMappedSiteIndex&&isInput==input)continue;
                    throw new InvalidOperationException($"A curva {model.S("codigo")} usa a entrada não etária {symbol} ({input.S("coluna")}), mas não tem IS de referência salvo. Abra Inventário > Crescimento e produção, edite essa curva e preencha ‘IS de referência para projeção’.");
                }
                fixedInputs[symbol]=value;
            }
            string unit=age.S("coluna") switch{"idade_anos"=>"anos","idade_meses"=>"meses",_=>age.S("unidade",model.S("unidade_idade","meses"))};
            if(unit is not("anos" or "meses"))throw new InvalidOperationException($"Unidade de idade inválida na curva {model.S("codigo")}.");
            var coefficients=Enumerable.Range(0,Dendro.Core.Regression.RegressionEngine.MaximumParameters).Where(i=>model[$"b{i}"]!=null).Select(i=>model.N($"b{i}")).ToArray();
            result.Add(new(model.S("codigo"),ModelDefinition.FormulaText(model,true),coefficients,unit,age.N("fator",1),fixedInputs,isInput?.S("simbolo")??""));
        }
        return result.ToArray();

        static bool TrySavedValue(JsonObject? values,string symbol,out double value)
        {
            value=double.NaN;
            if(values is null)return false;
            var pair=values.FirstOrDefault(item=>string.Equals(item.Key,symbol,StringComparison.OrdinalIgnoreCase));
            return pair.Value is not null&&double.TryParse(pair.Value.ToString(),NumberStyles.Float,CultureInfo.InvariantCulture,out value)&&double.IsFinite(value);
        }

        static bool TrySavedReference(JsonObject? references,string symbol,out double value)
        {
            value=double.NaN;
            if(references is null)return false;
            var pair=references.FirstOrDefault(item=>string.Equals(item.Key,symbol,StringComparison.OrdinalIgnoreCase));
            return pair.Value is JsonObject reference
                &&double.TryParse(reference["value"]?.ToString(),NumberStyles.Float,CultureInfo.InvariantCulture,out value)
                &&double.IsFinite(value);
        }
    }
}

using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Dendro.Core;
using Dendro.Core.Configuration;

namespace Dendro.Desktop;

internal static class SettingsView
{
    public static Task Show(MainWindow owner, ProjectSession session)
    {
        var copy = session.Data!.DeepClone().AsObject();
        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = "Atalhos", Content = BuildShortcuts() });
        var editors = new Dictionary<string, StructuredEditor>();
        foreach (
            var entry in copy.Where(k =>
                    k.Key != "_dendro"
                    && k.Key != "volume"
                    && k.Key != "curvas_crescimento"
                    && k.Key != "regressoes"
                    && k.Key != "taper"
                    && k.Key != "identificacao"
                )
                .ToArray()
        )
        {
            var editor = new StructuredEditor(
                entry.Value!,
                entry.Key,
                spreadsheetPicker: entry.Key == "cadastro"
                    ? async () =>
                    {
                        var path = Ui.PickFile();
                        if (path == null)
                            return null;
                        var temporary = new ProjectSession();
                        temporary.Replace(copy.DeepClone().AsObject());
                        if (!await ExcelSelectionDialog.Configure(owner, temporary, path))
                            return null;
                        copy["_dendro"] = temporary.Meta.DeepClone();
                        return (path, temporary.ExcelOptions(path).S("sheet"));
                    }
                    : null
            );
            editors[entry.Key] = editor;
            tabs.Items.Add(
                new TabItem { Header = StructuredEditor.Label(entry.Key), Content = editor }
            );
        }
        var identification = new IdentitySettingsView(copy, session);
        var directColumns=new DirectColumnsView(copy);
        tabs.Items.Add(new TabItem {Header="Colunas do resumo direto",Content=directColumns});
        tabs.Items.Add(new TabItem { Header = "Identificação", Content = identification });
        var volumeOptions = new JsonObject();
        foreach (
            var entry in copy.Obj("volume").Where(k => k.Key != "equacoes" && k.Key != "fator")
        )
            volumeOptions[entry.Key] = entry.Value?.DeepClone();
        var volumeEditor = new StructuredEditor(volumeOptions, "volume");
        var volumeForm = (Panel)volumeEditor.Content;
        Ui.Section(volumeForm, "Prévia do código aplicado");
        Ui.AddHelp(volumeForm, "Informe um Lote e uma idade de exemplo para conferir o ID que será procurado no catálogo. A prévia também mostra quais tipos de volume têm modelos vigentes para esse ID.");
        var lotSample = Ui.Input();
        var ageSample = Ui.Input("10");
        Ui.Field(volumeForm, "Lote de exemplo", lotSample);
        Ui.Field(volumeForm, "Idade da árvore (anos)", ageSample);
        var previewResult = Ui.Text("Informe um Lote e clique em Simular.", 12);
        volumeForm.Children.Add(Ui.Button("Simular código", () =>
        {
            try
            {
                double age = Ui.Number(ageSample.Text);
                if (!double.IsFinite(age) || age < 0) throw new InvalidOperationException("Informe uma idade não negativa.");
                var rules = volumeEditor.Read().AsObject();
                string code = VolumeCodeRules.Resolve(lotSample.Text, age, rules);
                var equations = copy.Obj("volume").Arr("equacoes").OfType<JsonObject>()
                    .Where(model => model.S("codigo") == code && model.B("vigente", true))
                    .Select(model => model.S("tipo_volume", "VTCC"))
                    .Distinct(StringComparer.Ordinal).OrderBy(type => Array.IndexOf(ModelDefinition.VolumeTypes, type)).ToArray();
                string missing = string.Join(", ", ModelDefinition.VolumeTypes.Except(equations, StringComparer.Ordinal));
                previewResult.Text = $"EQ_COD = {code} · vigentes: {(equations.Length == 0 ? "nenhum" : string.Join(", ", equations))} · sem modelo: {(missing.Length == 0 ? "nenhum" : missing)}";
            }
            catch (Exception ex) { Ui.Error(ex); }
        }));
        volumeForm.Children.Add(previewResult);
        tabs.Items.Add(new TabItem { Header = "Regras de volumetria", Content = volumeEditor });
        var regressions = new RegressionCatalogView(copy);
        tabs.Items.Add(new TabItem { Header = "Modelos de regressão", Content = regressions });
        var taperEquations = new TaperEquationCatalogEditor(copy);
        tabs.Items.Add(new TabItem { Header = "Equações de taper", Content = taperEquations });
        var satelliteSettings = new StackPanel { Margin = new Thickness(18) };
        satelliteSettings.Children.Add(Ui.SectionTitle("Acesso a imagens NOAA"));
        Ui.AddHelp(satelliteSettings, "Os serviços públicos de NDVI usados pelo DendroLab não exigem chave. Se você recebeu um token específico para o ImageServer NOAA, ele fica criptografado pelo Windows neste usuário e não é salvo no arquivo do projeto. Tokens de outros produtos NOAA, como Climate Data Online, não autenticam esse serviço de imagens.");
        var noaaKey = new PasswordBox { Password = WindowsCredentialStore.ReadNoaaToken(), Margin = new Thickness(0, 8, 0, 8), MaxLength = 4096 };
        Ui.Field(satelliteSettings, "Token do ImageServer NOAA (opcional)", noaaKey);
        var saveNoaaKey = Ui.Button("Salvar token neste computador", () =>
        {
            WindowsCredentialStore.SaveNoaaToken(noaaKey.Password);
            owner.Log("Token NOAA protegido e salvo para este usuário do Windows.");
        });
        var removeNoaaKey = Ui.Button("Remover token", () =>
        {
            WindowsCredentialStore.RemoveNoaaToken();
            noaaKey.Clear();
            owner.Log("Token NOAA removido deste computador.");
        });
        var keyActions = new WrapPanel { Margin = new Thickness(0, 4, 0, 10) };
        keyActions.Children.Add(saveNoaaKey);
        keyActions.Children.Add(removeNoaaKey);
        satelliteSettings.Children.Add(keyActions);
        satelliteSettings.Children.Add(Ui.SectionTitle("Copernicus Data Space · Sentinel‑2"));
        Ui.AddHelp(satelliteSettings, "Crie um OAuth Client no painel Sentinel Hub da sua conta Copernicus Data Space e informe Client ID e Client Secret. As credenciais são protegidas pelo Windows para este usuário e não entram no arquivo do projeto. O token OAuth é obtido automaticamente e renovado quando necessário.");
        var copernicusCredentials = WindowsCredentialStore.ReadCopernicusCredentials();
        var copernicusClientId = Ui.Input(copernicusCredentials?.ClientId ?? "");
        var copernicusClientSecret = new PasswordBox { Password = copernicusCredentials?.ClientSecret ?? "", MaxLength = 4096 };
        Ui.Field(satelliteSettings, "Client ID", copernicusClientId);
        Ui.Field(satelliteSettings, "Client Secret", copernicusClientSecret);
        var saveCopernicus = Ui.Button("Salvar credenciais Copernicus", () =>
        {
            WindowsCredentialStore.SaveCopernicusCredentials(copernicusClientId.Text, copernicusClientSecret.Password);
            owner.Log("Credenciais Copernicus protegidas e salvas para este usuário do Windows.");
        });
        var removeCopernicus = Ui.Button("Remover credenciais", () =>
        {
            WindowsCredentialStore.RemoveCopernicusCredentials();
            copernicusClientId.Clear();
            copernicusClientSecret.Clear();
            owner.Log("Credenciais Copernicus removidas deste computador.");
        });
        var testCopernicus = Ui.AsyncButton("Testar conexão", async () =>
        {
            await CopernicusDataSpaceClient.TestCredentialsAsync(copernicusClientId.Text, copernicusClientSecret.Password);
            owner.Log("Autenticação Copernicus validada com sucesso.");
        });
        var copernicusActions = new WrapPanel { Margin = new Thickness(0, 4, 0, 10) };
        copernicusActions.Children.Add(saveCopernicus);
        copernicusActions.Children.Add(testCopernicus);
        copernicusActions.Children.Add(removeCopernicus);
        satelliteSettings.Children.Add(copernicusActions);
        tabs.Items.Add(new TabItem { Header = "Imagens de satélite", Content = Ui.Scroll(satelliteSettings) });
        var lidarTools = new LidarToolPreferences.Editor();
        tabs.Items.Add(new TabItem { Header = "Ferramentas LiDAR", Content = Ui.Scroll(lidarTools) });
        var apply = Ui.Button("Aplicar configurações", () => { });
        var cursorSnap = new CursorSnapPreferences.Editor();
        tabs.Items.Add(new TabItem { Header = "Cursor dos gráficos", Content = Ui.Scroll(cursorSnap) });
        var layout = new DockPanel { Background = System.Windows.Media.Brushes.White };
        var footer = Ui.ActionFooter(apply);
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        layout.Children.Add(tabs);
        var window = Ui.Dialog("Configurações do projeto", layout, 1100, 780);
        apply.Click += async (_, _) =>
        {
            apply.IsEnabled = false;
            try
            {
                var cursorSettings = cursorSnap.Read();
                foreach (var pair in editors)
                    copy[pair.Key] = pair.Value.Read();
                copy["identificacao"] = identification.Read();
                copy.Obj("processador")["colunas_direto"]=directColumns.Read();
                foreach (var pair in volumeEditor.Read().AsObject())
                    copy.Obj("volume")[pair.Key] = pair.Value?.DeepClone();
                copy["regressoes"] = regressions.Read();
                copy.Obj("taper")["equations"] = taperEquations.Read();
                copy.Obj("_dendro").Remove("registry");
                var cadastro = copy.Obj("cadastro");
                if (!string.IsNullOrWhiteSpace(cadastro.S("caminho")))
                {
                    var temporary = new ProjectSession();
                    temporary.Replace(copy);
                    var path = cadastro.S("caminho");
                    temporary.SetExcel(
                        path,
                        cadastro.S("worksheet", "Data"),
                        (int)temporary.ExcelOptions(path).N("header_row", 1)
                    );
                }
                var valid = await WorkspaceOperations.Run(
                    new() { ["op"] = "validate", ["project"] = copy.DeepClone() }
                );
                CursorSnapPreferences.Save(cursorSettings);
                LidarToolPreferences.Save(lidarTools.Read());
                session.Replace(valid["project"]!.AsObject());
                owner.Log("Configurações atualizadas. Salve o projeto para reutilizá-las.");
                window.Close();
            }
            catch (Exception ex)
            {
                Ui.Error(ex);
            }
            finally
            {
                apply.IsEnabled = true;
            }
        };
        window.ShowDialog();
        return Task.CompletedTask;
    }

    private static UIElement BuildShortcuts()
    {
        var form = Ui.Form();
        Ui.Section(form, "Atalhos de teclado");
        Ui.AddHelp(form, "Os atalhos abaixo ficam ativos no aplicativo. Para abrir a tabela de atributos, selecione primeiro um shapefile em Conteúdos.");
        var table = new System.Data.DataTable();
        table.Columns.Add("Área", typeof(string));
        table.Columns.Add("Atalho", typeof(string));
        table.Columns.Add("Ação", typeof(string));
        table.Rows.Add("Conteúdos", "Ctrl+Alt+↑", "Expandir todas as pastas");
        table.Rows.Add("Conteúdos", "Ctrl+Alt+↓", "Recolher todas as pastas");
        table.Rows.Add("GIS", "Ctrl+T", "Abrir a tabela de atributos do shapefile selecionado");
        table.Rows.Add("Tabela de atributos", "Ctrl+A", "Selecionar todas as linhas visíveis");
        table.Rows.Add("Tabela de atributos", "Ctrl+C", "Copiar linhas e cabeçalhos para colar no Excel");
        table.Rows.Add("Projeto", "Ctrl+S", "Salvar o projeto");
        table.Rows.Add("Painéis", "Ctrl+Shift+K", "Mostrar Ferramentas e focar a busca");
        table.Rows.Add("Painéis", "Ctrl+Shift+L", "Mostrar Conteúdos e focar a busca");
        table.Rows.Add("Conteúdos", "F2", "Renomear o item selecionado");
        table.Rows.Add("Conteúdos", "Delete", "Remover o item selecionado");
        table.Rows.Add("Ajuda", "F1", "Abrir o manual");
        table.Rows.Add("Faixa de opções", "Ctrl+F1", "Fixar ou desafixar a faixa de opções");
        table.Rows.Add("Gráficos", "Ctrl+Alt+← / → ou Ctrl+Shift+← / →", "Navegar entre gráficos salvos");
        table.Rows.Add("Tabelas", "Ctrl+C / Ctrl+V", "Copiar e colar células nas grades compatíveis");
        var grid = new DataGrid
        {
            ItemsSource = table.DefaultView,
            IsReadOnly = true,
            CanUserAddRows = false,
            AutoGenerateColumns = true,
            MinColumnWidth = 110,
            MinHeight = 340,
        };
        form.Children.Add(grid);
        return Ui.Scroll(form);
    }
}

# Catálogo de ícones

O desenho vetorial de cada `CommandIconKind` está centralizado em `src/Dendro.Desktop/CommandIcon.cs`. As associações das ferramentas do catálogo ficam em `MainWindow.xaml.cs`; os comandos da faixa superior usam `Tag` em `MainWindow.xaml`.

## Tamanhos e cores

| Local | Tamanho |
| --- | ---: |
| Faixa superior (ribbon) | 32 px |
| Botões de ação | 18 px |
| Menus de contexto e cabeçalhos compactos | 16 px |
| Busca e controles compactos | 14 px |
| Árvore de Conteúdos | 16 px |

Os tamanhos C# são constantes de `CommandIcon`; XAML usa os mesmos valores com `x:Static`. O traço principal usa o texto do tema (`#304A60`) e o traço secundário usa o azul de ação (`#21669D`). Ações de risco e ferramentas especializadas mantêm cores de apoio próprias, dentro da paleta suave do aplicativo.

## Catálogo

| Ícone | Uso / significado |
| --- | --- |
| `New`, `Open`, `Save`, `SaveAs`, `SaveSettings` | Criar, abrir, salvar, salvar como e gravar preferências |
| `Settings`, `Updates`, `Layout` | Preferências, atualização e restauração do layout |
| `Contents`, `Tools`, `History` | Painéis de navegação da área de trabalho |
| `Table`, `Database`, `Shape`, `Map`, `Folder` | Tabela, banco, vetor, mapa e agrupamento |
| `Chart`, `Regression`, `ApplyRegression`, `CurveComparison`, `Frontier`, `Statistics`, `HypothesisTest`, `ModelValidation` | Gráficos, ajuste/aplicação de regressões, comparação, fronteira e validação estatística |
| `Volume`, `Growth`, `SiteIndex`, `Taper`, `TaperApplication`, `Increments`, `Identity`, `ForestSampling`, `BiologicalAsset` | Modelos e análises florestais |
| `NeuralNetwork`, `RandomForest`, `GradientBoosting`, `SupportVectorMachine`, `KMeans`, `Anomaly` | Métodos de aprendizado de máquina |
| `Processor`, `ProcessingReview`, `InventoryAudit`, `IntegratedCleaning`, `TemporalCatalog`, `PixelSeries`, `TimeSeriesExplorer` | Processamento, auditoria, limpeza e análise de séries |
| `Satellite`, `Multispectral`, `LidarPreprocessing`, `TreeDetection`, `RasterStdDev`, `RasterCubicMean`, `RasterMosaic`, `VolumePrediction`, `CoordinateSystem`, `Clip` | Ferramentas de imagem, LiDAR e raster |
| `Merge`, `Stratify`, `PairedMeasurements`, `CalculateColumn` | Operações tabulares |
| `Rename`, `Remove`, `Add`, `Execute`, `Copy`, `Export`, `Filter`, `SelectRows`, `ClearSelection`, `Ungroup` | Ações comuns de conteúdo |
| `Search`, `ArrowLeft`, `ArrowRight`, `Undo`, `Restore`, `Activate`, `FullScreen`, `ExitFullScreen`, `Broom` | Busca, navegação e controles de estado |

Ícones de ações comuns se repetem quando a ação é a mesma (por exemplo, remover ou exportar). Ícones de ferramentas diferentes têm desenhos próprios; o mosaico raster, o clip, a definição de coordenadas e a detecção de árvores agora se distinguem de juntar tabelas, salvar, abrir mapas e pré-processar LiDAR.

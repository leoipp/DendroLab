# Algoritmos para detecção de árvores individuais em LiDAR

## Síntese da revisão

Não há um método vencedor para todos os povoamentos. A escolha depende da densidade e distribuição dos retornos, da sobreposição das copas, da estrutura vertical e do tipo de floresta. Comparações recentes mostram mudanças de desempenho entre ALS de baixa densidade e levantamentos UAV mais densos; por isso, métricas publicadas não devem ser tratadas como garantia para outra área.

O script de origem implementa uma abordagem de superfície: cria uma superfície P85 da nuvem normalizada, suaviza, extrai máximos e aplica supressão não máxima. Mantivemos esse método como padrão para preservar os parâmetros escolhidos no GRID SEARCH e adicionamos dois métodos alternativos para comparação.

## Métodos disponíveis no DENDRO

### P85 + NMS (padrão)

Calcula o percentil 85 dos pontos acima da altura mínima em vizinhanças circulares da grade de 0,25 m; suaviza a superfície e detecta máximos locais. A supressão não máxima preserva primeiro os ápices mais altos. É a reprodução operacional do fluxo do script entregue.

### Janela variável — Popescu & Wynne

Detecta máximos na mesma superfície P85, mas adapta a separação entre ápices à altura. O raio deriva do modelo combinado de largura de copa publicado pelos autores, `largura = 2,51503 + 0,00901 × altura²`, dividido por dois. O diâmetro é limitado ao intervalo de 1,5–15,5 m usado na avaliação original. O artigo ressalta que a janela variável funciona melhor para copas com ápice bem definido, como coníferas, e que a calibração por grupo de espécies pode melhorar resultados. Portanto, esta alternativa precisa ser ajustada ao povoamento local.

### Picos 3D + espaçamento — inspirado em Li et al. (2012)

Opera diretamente nas coordenadas da nuvem normalizada, sem superfície raster. Seleciona máximos locais em raio de 2 m e aplica espaçamento adaptativo: 2 m para ápices acima de 15 m e 1,5 m para os demais. Essa opção implementa a etapa de detecção de topos e a regra de espaçamento descritas por Li et al.; não implementa a classificação iterativa completa de todos os pontos nem a análise de forma das copas do artigo.

## Evidência e implicações práticas

- Li et al. (2012) propuseram segmentação sequencial diretamente no ponto 3D normalizado. Nos 20 talhões de uma floresta mista de coníferas, reportaram recall de 0,86, precisão de 0,94 e F-score de 0,90. A avaliação observou omissões em talhões densos e maior risco de falsos positivos em áreas esparsas; o artigo também alerta que a execução é computacionalmente intensiva.
- Popescu & Wynne (2004) avaliaram máximos locais com janelas circulares e quadradas de tamanho variável. A largura de copa cresce com a altura no modelo combinado; os autores destacam que a seleção do tamanho da janela controla o equilíbrio entre omissão e comissão e é dependente do tipo de povoamento.
- Uma comparação de 2024 entre métodos e dados UAV/ALS de baixa densidade reportou, para ALS de baixa densidade, F1 médio de 89,51% para Li2012, 83,54% para Silva2016, 81,60% para Dalponte2016 e 75,66% para DFT. Nos dados UAV, Silva2016 chegou a 90,47%, enquanto Li2012 teve 86,99%. O estudo reforça que a melhor escolha mudou com a fonte e densidade dos dados.
- Em dados UAV de múltiplos tipos florestais, Wang et al. (2022) observaram que métodos baseados em nuvem normalizada superaram os baseados em CHM em seu conjunto de parcelas, mas também encontraram sensibilidade às características e aos parâmetros do povoamento; layer stacking foi sugerido como complemento em povoamentos multicamadas e heterogêneos.
- Xiao et al. (2019) compararam variantes de mean shift para delimitação de copas e observaram melhora de até 7% com kernel em forma de copa. Mean shift e clustering 3D são opções úteis quando há retornos suficientes e interesse em segmentar as copas, mas custam mais processamento e exigem calibração dos parâmetros.
- Li et al. (2023) combinaram watershed e agrupamento CCE após voxelização; avaliaram parcelas ALS/ULS de 11 a 3295 pontos/m² e reportaram correspondência de topos de até 0,92. É uma via promissora para densidades variadas, mas é significativamente mais complexa que detecção de ápices e depende de escolhas de voxelização e escala.

## Recomendação de uso

Use P85 + NMS como referência por ser o método calibrado no GRID SEARCH. Compare com janela variável quando o povoamento tiver árvores com portes e copas diferentes. Compare com picos 3D + espaçamento quando quiser evitar a rasterização, em especial em ALS de baixa densidade. Para escolher em produção, avalie precisão, recall e F1 em parcelas com árvores de referência do mesmo povoamento; compare também por classe de altura e estrutura (conífera, folhosa, mista, multicamada). Sem essas referências, não é possível concluir qual alternativa é superior para os dados locais.

## Referências primárias

1. Popescu, S. C.; Wynne, R. H. (2004). *Seeing the Trees in the Forest: Using Lidar and Multispectral Data Fusion with Local Filtering and Variable Window Size for Estimating Tree Height*. Photogrammetric Engineering & Remote Sensing, 70(5), 589–604. [Artigo](https://www.asprs.org/wp-content/uploads/pers/2004journal/may/2004_may_589-604.pdf).
2. Li, W.; Guo, Q.; Jakubowski, M. K.; Kelly, M. (2012). *A New Method for Segmenting Individual Trees from the Lidar Point Cloud*. Photogrammetric Engineering & Remote Sensing, 78(1), 75–84. [DOI](https://doi.org/10.14358/PERS.78.1.75).
3. Xiao, W.; Zaforemska, A.; Smigaj, M.; Wang, Y.; Gaulton, R. (2019). *Mean Shift Segmentation Assessment for Individual Forest Tree Delineation from Airborne Lidar Data*. Remote Sensing, 11(11), 1263. [DOI](https://doi.org/10.3390/rs11111263).
4. Wang, Y. et al. (2022). *Performance and Sensitivity of Individual Tree Segmentation Methods for UAV-LiDAR in Multiple Forest Types*. Remote Sensing, 14(2), 298. [DOI](https://doi.org/10.3390/rs14020298).
5. Li, Y. et al. (2023). *Individual tree segmentation of airborne and UAV LiDAR point clouds based on the watershed and optimized connection center evolution clustering*. Ecology and Evolution, 13(7), e10297. [DOI](https://doi.org/10.1002/ece3.10297).
6. *Benchmarking of Individual Tree Segmentation Methods in Mediterranean Forest Based on Point Clouds from Unmanned Aerial Vehicle Imagery and Low-Density Airborne Laser Scanning* (2024). Remote Sensing, 16(21), 3974. [DOI](https://doi.org/10.3390/rs16213974).

## Dependência de leitura LAZ

A ferramenta usa `LasZipNetStandard` 1.1.0, que disponibiliza a leitura ponto a ponto por meio do wrapper .NET e da biblioteca LASzip nativa incluída no pacote. O pacote declara licença Apache-2.0. [Pacote NuGet](https://www.nuget.org/packages/LasZipNetStandard/1.1.0) · [Repositório](https://github.com/Kuoste/LasZipNetStandard).

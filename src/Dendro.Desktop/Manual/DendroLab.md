# Primeiros passos
## Roteiro de trabalho
### Objetivo
O DendroLab organiza dados, processa inventários, ajusta modelos, faz diagnósticos e planeja parcelas. O projeto guarda as configurações e os resultados de trabalho; arquivos externos permanecem referenciados pelo caminho.
### Sequência recomendada
1. Crie e salve um projeto. Adicione o inventário e o cadastro florestal em Conteúdos. Confira a worksheet e a linha de cabeçalho de cada planilha.
2. Em Projeto → Configurações, mapeie colunas, unidades e chaves de identificação. Cadastre as equações necessárias em Volumetria e Crescimento e produção.
3. Revise dados em tabelas e gráficos. Execute o Processador no modo apropriado e consulte a Revisão de inventário quando houver fluxo versionado.
4. Compare resultados, investigue anomalias e documente as decisões. Exporte as tabelas ou a amostragem pelo menu correspondente.
### Exemplo
Ao juntar inventários anuais, a coluna Fonte identifica a origem. Incluí-la nas chaves de base pode impedir que parcelas de levantamentos diferentes sejam misturadas. Para pareamento temporal, escolha uma identidade permanente que continue válida entre anos.
### Navegação
Ferramentas abre os formulários no painel lateral. Tabelas, gráficos e mapas usam documentos no centro. O botão de voltar no título do formulário retorna à lista de ferramentas. Abra este manual no botão de Projeto ou com F1. Este manual funciona sem internet; Ctrl+F posiciona a busca e Esc fecha a janela.

## Projeto, banco e salvamento
### Como usar
Use Novo projeto, informe o nome e salve antes das operações que geram tabelas no banco. Abrir projeto recupera a estrutura guardada; Salvar registra mudanças e Salvar como permite outro destino.
### O que é guardado
As tabelas gerenciadas e os históricos de processamento usam o banco do projeto. As referências a planilhas, shapefiles e rasteres externos dependem dos arquivos originais. Não mova ou renomeie esses arquivos sem atualizar a referência.
### Cuidados
Salvar configurações não recalcula resultados anteriores. Reexecute a ferramenta quando quiser resultados com novos parâmetros. Uma revisão aprovada do inventário preserva seu histórico e exige o fluxo de revisão para alterações posteriores.
### Atualizações
Verificar atualizações consulta a versão publicada. O atualizador confere o arquivo baixado e oferece salvar o projeto antes de encerrar. A presença de uma versão nova no código-fonte não significa que um executável antigo já recebeu essa mudança.

## Conteúdos, grupos e camadas
### Organização
A árvore separa Planilhas, Bancos de dados, Dados vetoriais e Mapas base. Crie grupos de planilhas ou de vetores e mova itens para organizar projetos grandes. A pesquisa filtra os nomes e referências apresentadas.
### Como usar
Adicione arquivos pelo menu do grupo ou arraste-os para a aplicação. Uma inclusão revela o novo conteúdo, limpa a pesquisa e expande seu grupo. Duplo clique abre tabelas ou o mapa, conforme o tipo. O botão direito oferece abrir, renomear a referência, exportar quando aplicável e remover do projeto.
### Visibilidade no mapa
O checkbox antes de uma camada vetorial ou raster liga ou desliga sua exibição. Essa escolha é guardada no projeto; desmarcar não exclui o arquivo. A amostragem gerada é uma camada vetorial própria.
### Referências ausentes
O indicador de arquivo ausente significa que o caminho não foi encontrado. Use a opção de referenciar novamente e escolha o arquivo correto. Remover um item do projeto é diferente de editar seus dados; resultados com histórico protegido têm regras de remoção próprias.

## Tabelas: abrir, filtrar, ordenar e exportar
### Entrada e cabeçalho
No Excel, confirme a aba e a linha que contém os nomes das colunas. Uma linha de cabeçalho incorreta transforma títulos em dados ou altera os campos disponíveis nas ferramentas. A visualização trabalha em páginas para suportar bases extensas.
### Operações
Use filtros para localizar registros e ordenação para examinar valores extremos. Cópias e resultados gerenciados podem ser salvos no projeto; a exportação produz arquivos para uso externo. Confira se a operação escolhida altera a tabela gerenciada ou cria uma nova tabela.
### Interpretação
Ordenar a visualização não cria uma chave de identificação. Duplicatas devem ser avaliadas pelas colunas que representam a unidade observacional: duas árvores podem ter o mesmo DAP sem serem duplicatas.
### Exemplo
Para conferir uma parcela com volume alto, filtre pelo talhão, parcela e data. Compare a área da parcela e a quantidade de registros antes de concluir que existe erro de medição.

# Preparar e revisar dados
## Processador
### Finalidade e entradas
Transforma medições do inventário em resultados dendrométricos. Requer inventário, configuração de colunas e unidades, chaves de identificação e cadastro compatível. Quando o cálculo usa altura estimada ou volume, confira os modelos e as equações cadastrados.
### Como usar
Selecione as tabelas de entrada, o tipo IFC, IFPC ou MISTO, o modo de processamento e os níveis de resumo. No modo misto, a origem precisa permitir identificar o tipo de cada registro. Informe um prefixo reconhecível para os resultados e execute.
### Modos
Inventário com revisão e aprovação cria a versão original com fator 1. Revisões e aprovação seguem na ferramenta Revisão de inventário. Resumo direto produz os níveis habilitados e aceita o fator opcional informado nesse fluxo.
### Cálculos e unidades
A área seccional de um fuste, com DAP em centímetros, é `AS = π × DAP² / 40000`, em m². A soma por parcela dá a área basal amostrada; indicadores por hectare dependem da área efetiva da parcela. A equação volumétrica usa as entradas e unidades cadastradas, e não somente o rótulo da coluna.
### Resultados e conferência
As tabelas são guardadas no projeto, com saída por árvore, parcela ou níveis superiores conforme o modo. Verifique quantidades, áreas, alturas, modelo aplicado e alertas antes de usar os totais. Uma conversão errada de mm para cm afeta cálculos com DAP ao quadrado e pode produzir desvios muito grandes.

## Revisão de inventário
### Finalidade
Mantém versões rastreáveis do processamento completo. A V1 representa o cálculo original. A grade de fatores prepara uma nova versão, com motivo e identificação do usuário do Windows.
### Como usar
Selecione a versão, examine tabelas e relatórios e escolha o nível dos fatores, como talhão ou lote. Preencha os fatores e o motivo; publique a revisão e confira a versão criada antes de aprovar.
### Regra técnica
A revisão parte do VTCC original e aplica o fator adequado; não repete o ajuste de altura. Assim, uma segunda revisão não deve ser interpretada automaticamente como fator multiplicado sobre a revisão anterior.
### Aprovar e exportar
Aprovar atua sobre a versão selecionada, não sobre edições ainda não publicadas na grade. A exportação do inventário aprovado usa a versão vigente elegível e as abas marcadas. Versões aprovadas e cadeias com revisões posteriores possuem proteção contra remoção.
### Exemplo
Se o fator desejado passa de 0,95 para 0,92, registre 0,92 como novo fator de referência e publique a revisão correspondente. Confira no relatório qual versão está vigente antes de entregar o Excel.

## Auditoria pós-processamento
### Finalidade
Faz triagem de parcelas e confere coerência dos resultados com a origem. A auditoria não decide sozinha se uma parcela deve ser excluída.
### Entradas e parâmetros
Escolha o processamento ou a tabela de parcelas, a origem para conferência e as colunas do grupo de referência. Configure volume, DAP, altura, densidade, faixa de idade, mínimo de parcelas, multiplicador do IQR e limite de parcelas a conferir na origem.
### Como calcula
Dentro de grupos comparáveis, sinaliza valores extremos, inclusive acima de `Q3 + multiplicador × IQR`, densidades altas e inconsistências aritméticas. A parcela participa do próprio grupo. Grupos pequenos podem ficar sem limiar estatístico.
### Comparação temporal
As colunas da identidade permanente ligam medições. Configure a tolerância de queda de volume e confira datas e idades repetidas: uma sequência ambígua não deve ser tratada como evolução válida. Fonte pode mudar entre anos, portanto nem sempre pertence à chave temporal.
### Interpretação
Os limiares iniciais são parâmetros de triagem editáveis, sem significado de limite biológico universal. O relatório diferencia parcelas efetivamente conferidas na origem das que ficaram fora do limite de verificação. Investigue área, unidades, duplicatas, mortalidade e manejo antes de corrigir dados.

## Juntar tabelas
### Finalidade
Empilha linhas de várias tabelas em um resultado único. Não é um cruzamento relacional por código: os registros são acrescentados uns após os outros.
### Como usar
Selecione as origens, confira as colunas e escolha se usará somente os cabeçalhos comuns. Com essa opção marcada, campos exclusivos de uma origem ficam fora do resultado; desmarcada, as origens precisam cumprir a compatibilidade exigida pela ferramenta.
### Rastreabilidade
A coluna Fonte indica a tabela de origem de cada linha. Se já existir Fonte, os valores antigos são preservados como Fonte_anterior. Cabeçalhos vazios ou repetidos recebem nomes identificáveis, mantendo a ordem das colunas.
### Saída e exemplo
Informe o nome e grave a nova tabela no projeto. Ao unir IFC2025 e IFC2026, os registros permanecem separados por Fonte. Revise as chaves de identificação antes de processar a tabela unida para não somar medições de anos diferentes como uma única parcela.

## Parear medições
### Finalidade
Relaciona medições da mesma árvore, parcela, talhão, lote ou projeto ao longo do tempo. Requer uma coluna de ano ou data e os campos que serão comparados.
### Identificação
Árvore, parcela, talhão e lote usam as chaves de Configurações → Identificação. O pareamento retira a data e não acrescenta origem/contexto automaticamente, para encontrar a mesma unidade entre arquivos de anos diferentes. Se códigos se repetirem entre unidades distintas, inclua um campo estável como parte da chave correspondente nas Configurações. Projeto usa Contexto_ID ou Grupo quando houver. Selecione um ou mais níveis; cada nível gera uma tabela própria. Confira as chaves exibidas antes de executar.
### Como usar
Escolha a tabela, a coluna temporal, as variáveis e o nível de pareamento. Selecione o formato de saída e a regra para registros repetidos. A opção que exige valor único interrompe a operação ao detectar duplicatas; uma agregação deve representar uma decisão metodológica consciente. Nas agregações, campos de data (por exemplo, Data_Medicao) são agregados como datas e saem no formato aaaa-mm-dd; soma vira a data mais recente e média vira a data média. Campos de texto (por exemplo, tipo de inventário) não interrompem a operação: a célula recebe os valores distintos do ano separados por " | ".
### Conferência
Uma troca de numeração de árvores entre campanhas pode criar pares incorretos mesmo com datas válidas. Confira exemplos conhecidos e unidades desaparecidas ou novas antes de calcular crescimento. Pareamento não prova que duas observações são independentes nem corrige mudanças de protocolo.

## Gerar coluna
### Finalidade
Cria campos por expressão ou concatenação. É útil para preparar códigos, grupos e variáveis antes de filtrar, estratificar ou processar.
### Como usar
Escolha a tabela e as colunas de origem, dê nome à nova coluna e escreva a expressão usando `[Nome da coluna]`. Revise a prévia e as definições antes de gravar. Expressão vazia concatena as colunas escolhidas com o separador informado.
### Funções e exemplos
`ESQUERDA([Código]; 6)` extrai os seis primeiros caracteres. `MEIO([Código]; 12; 3)` começa na posição 12 e extrai três caracteres: a contagem começa em 1. `SE([DAP] > 20; "Maior"; "Menor")` cria uma classificação.
O editor também oferece DIREITA, ANTES, DEPOIS, CONTEM, SUBSTITUIR, MAIUSCULA, MINUSCULA, APARAR, TAMANHO e operadores aritméticos; `&` junta textos. Para duas colunas de data em `DD/MM/AAAA`, use `DIAS([Início]; [Fim])`, `MESES([Início]; [Fim])` ou `ANOS([Início]; [Fim])`. O resultado é a diferença de calendário de Fim menos Início: DIAS conta dias, MESES conta meses completos e ANOS conta anos completos; datas invertidas produzem resultado negativo. Use ponto nos decimais das expressões.
### Resultado
As colunas ficam disponíveis nas operações seguintes. Confira o comando de gravação: nas tabelas DLB selecionadas, a ferramenta permite gravar os campos na própria tabela, preservando as demais tabelas do banco. A prévia contém apenas uma pequena parte das linhas e não substitui a validação de toda a base.

## Estratificar
### Finalidade
Divide uma tabela em resultados pelos valores de uma ou mais colunas. Esta ferramenta organiza tabelas; a estratificação estatística da seleção GRTS é configurada na própria Amostragem.
### Como usar
Escolha a origem, selecione os campos de grupo com Ctrl ou Shift, aplique os filtros opcionais e liste os estratos. Marque os resultados desejados e confira suas contagens.
### Combinar estratos
Arraste a alça de um item sobre outro para combinar grupos. O destino fornece o nome do resultado, e as contagens são somadas. Essa união não torna populações diferentes homogêneas: é uma escolha de organização dos dados.
### Resultado e exemplo
Os resultados são salvos no banco do projeto. Uma separação por espécie e regime pode preparar análises mais comparáveis; uma separação por identificador de árvore tende a gerar tabelas pequenas e pouco úteis. Verifique espaços e grafias para evitar estratos duplicados como “Eucalipto” e “Eucalipto ”.

## Limpeza integrada
### Finalidade
Mostra os mesmos registros em dois ou mais gráficos vinculados. A seleção e a retirada de linhas se propagam entre os gráficos para ajudar a examinar relações entre DAP, altura, idade e outras variáveis.
### Como usar
Escolha a tabela e gráficos dessa mesma origem. Também é possível adicionar um gráfico pelos eixos X e Y. Clique ou desenhe um contorno para selecionar observações; confira sua posição nos outros gráficos antes de remover.
### Regra técnica
A sessão usa cópias dos gráficos e todas as linhas atuais da tabela. Exclusões anteriores dos gráficos não são importadas automaticamente. Remover seleção tira as mesmas linhas de todos os gráficos; Desfazer recupera a última remoção.
### Gravação
Salve ou exporte a tabela limpa antes de fechar a sessão temporária. Os gráficos originais e a tabela de origem não são a própria sessão de limpeza. Registre o critério adotado: remover pontos por aparência pode alterar a representatividade e os resultados do inventário.

## Ativo biológico

Ao final da tabela com projeção, IMA7 = [Y₁ × F(7)/F(I₁)] / 7 e IMA7-Curva = F(7)/7, em m³/ha/ano, independentemente do ano final escolhido. No modelo direto, ambos são F(7)/7. Sem medição e com o modelo direto desativado, apenas IMA7-Curva pode ser preenchido quando há curva válida.

Fontes alternativas podem ser adicionadas, editadas e ordenadas. A busca tenta a fonte principal e depois cada alternativa na ordem indicada; dentro de cada fonte, escolhe a medição válida mais recente. Cada alternativa tem sua tabela, coluna de vínculo na base, chave na fonte, data de medição, volume, filtro de inventário e correspondência dos campos trazidos. O ID da curva pode vir da fonte alternativa; quando não informado, usa o ID da base receptora. Campos sem correspondência ficam vazios.

Marque **Se nenhuma fonte tiver medição válida, usar a curva diretamente** para calcular V = f(idade) sem volume observado, começando automaticamente no primeiro aniversário do plantio de cada linha. O ano desse aniversário recebe f(1); os anos seguintes usam a referência anual escolhida, até o ano final. Nesse caso, usa o ID e o plantio da base. AB_Fonte e AB_Metodo identificam a origem e distinguem projeções pela última medição real de estimativas pelo modelo direto. O modo direto deixa AB_Data_Medicao vazia e calcula IMA(n) = f(n)/n.
### Entradas
Escolha a tabela base, sua chave, o ID de curva e a data de plantio. No processamento, indique a chave correspondente, a data da medição, o volume observado em m³/ha e as colunas que deseja trazer. O tipo de inventário restringe a busca quando aplicável.
### Como calcula
Mantém as linhas da base e procura a maior data de medição por chave. O ID da base seleciona a curva vigente correspondente. A projeção usa `Y₂ = Y₁ × F(I₂, IS) / F(I₁, IS)`. Para curvas com IS, selecione a coluna de índice de sítio da tabela de processamento que também fornece o volume observado; o IS vem da mesma medição vinculada e é usado nas duas avaliações da curva e no cálculo do IMA. Escolha a referência anual: meio do ano (30/06), final do ano (31/12) ou dia e mês personalizados, até o ano limite.
Quando **Se nenhuma fonte tiver medição válida, usar a curva diretamente** estiver marcado, unidades sem medição usam o IS fixo salvo na curva. Unidades com medição usam o IS mapeado quando essa coluna foi selecionada. Para configurar o modo direto, abra Inventário → Crescimento e produção → edite a curva e preencha **IS de referência para projeção**, ou cadastre a curva pela janela de registro do ajuste salvo para usar média geral ou média em intervalo.
### Saídas
Uma única tabela Ativo biológico reúne a base, os campos vinculados, os volumes por ano e o IMA. Há uma coluna de volume por ano, desde o menor ano de medição encontrado. O ano da medição recebe o volume observado, sem deslocar sua data real; os anos seguintes são projetados na referência anual escolhida. Anos anteriores à medição ficam vazios. O IMA é calculado desde a idade 1 até a referência do ano final, inclusive retroprojetando idades anteriores à medição. Para idade n, V(n) = Y₁ × F(n)/F(I₁) e IMA(n) = V(n)/n; Y₁ e I₁ são sempre os da última medição real. A data da idade n é o aniversário de n anos do plantio. Cada idade tem uma coluna de valor e outra com a data correspondente. O prefixo distingue os campos trazidos dos existentes.
### Conferência
Verifique chaves sem correspondência, empates na data mais recente, curvas ausentes, denominador nulo e idades fora do domínio do modelo. Projetar crescimento biológico não aplica automaticamente preço, custo, risco financeiro ou avaliação contábil.

# Gráficos e modelos
## Gráficos
### Configuração
Selecione tabela, eixos X/Y e, se necessário, um campo de estratos e filtros de grupo. Ajuste título, cor, tamanho e transparência dos pontos. Valores mínimos, máximos e intervalos de marcação dos eixos podem ser automáticos ou explícitos.
### Seleção de pontos
A seleção representa linhas da tabela. Um ponto sobreposto pode esconder outras observações; transparência e estratos ajudam a perceber a densidade. Confira a origem antes de remover linhas ou interpretar pontos ausentes por valores não numéricos.
### Recursos de interpretação
O violino resume a distribuição de Y em faixas de X. Quantidade de faixas, resolução, suavização e regra de outlier alteram a aparência da distribuição. Essas opções não equivalem a mudar os dados de origem. Para configurar curvas de índice de sítio, clique com o botão direito sobre o gráfico ou sobre ele em Conteúdos e escolha **Índice de sítio**; as curvas aplicadas podem ser removidas pelo menu do gráfico.
### Saídas
Gráficos salvos registram a origem e a configuração no projeto. A geração em lote identifica a fonte no título. Para comparar figuras, use as mesmas unidades, limites e escalas; eixos automáticos diferentes podem exagerar diferenças visuais.

## Ajuste de regressão
### Entradas e execução
Parta de um gráfico, escolha a família da equação e mapeie Y e os preditores. Ajustes podem usar mais de um preditor conforme a família. No **Ajuste em lote**, selecione vários gráficos e modelos; marque **Salvar automaticamente os ajustes convergidos em Regressões salvas** para incluir os resultados diretamente no catálogo, com IDs distintos gerados pelo aplicativo. Confira o número de coeficientes, as condições de domínio e as observações selecionadas.
### Como ocorre o ajuste
O DendroLab usa os pontos mantidos no gráfico e tenta encontrar os até oito coeficientes (`b0` a `b7`) que minimizam a soma dos quadrados dos resíduos, isto é, das diferenças entre Y observado e Y previsto pela equação. Linhas excluídas no gráfico não entram no ajuste. Linhas sem valores numéricos válidos nos eixos ou preditores necessários, e avaliações que geram valores indefinidos, não podem contribuir para aquele modelo. **N** informa quantos pares foram usados; confira esse número ao comparar modelos.

Modelos polinomiais são calculados por decomposição QR. Os demais modelos não lineares usam Levenberg–Marquardt, um método iterativo: calcula como pequenas mudanças em cada coeficiente alteram as previsões, propõe uma atualização e a mantém quando reduz o erro. O amortecimento e o reescalonamento dos coeficientes ajudam quando os parâmetros têm escalas diferentes. O motor testa diferentes valores iniciais e, quando reconhece que um modelo mais simples está contido em outro, também tenta iniciar pelo ajuste simples. Cada tentativa tem um limite de iterações; portanto, convergir significa que uma condição numérica de parada foi atingida, não que se provou encontrar o melhor ajuste possível.

Transformações logarítmicas e expressões não lineares têm restrições: logaritmo de número não positivo, divisão por zero ou potência fora do domínio impedem avaliações válidas. Confira unidades e faixas dos preditores, sobretudo quando há mais de um. A linha de um modelo com múltiplos preditores é desenhada fixando os demais preditores nas médias usadas no ajuste; ela não mostra todas as curvas possíveis para esses preditores.
### Diagnósticos
- **CONVERGENTE**: o otimizador chegou a um critério de parada numérico e há uma solução utilizável. Isso não garante bom ajuste, ausência de viés ou validade biológica.
- **SOLUÇÃO ANINHADA PRESERVADA**: o modelo mais complexo contém um modelo mais simples como caso particular. O ajuste simples foi mantido porque as tentativas não encontraram um resultado melhor. Os coeficientes extras podem ficar em zero; o rótulo não significa que o modelo complexo tenha melhorado.
- **SOLUÇÃO DEGENERADA**: as previsões ficaram praticamente constantes apesar da variação observada em Y. Trate o ajuste como suspeito, mesmo que exista uma solução numérica; examine coeficientes, fórmula, escala e variação dos preditores.
- **NÃO CONVERGENTE**: as tentativas não chegaram a um critério de parada com uma solução utilizável. Consulte o motivo de término e verifique dados, fórmula, unidades, valores iniciais e quantidade de observações.
- **OBSERVAÇÕES INSUFICIENTES**: o número de observações não é suficiente para estimar a quantidade de coeficientes do modelo (o ajuste requer `N > número de coeficientes`).
- **PREDITOR SEM VARIAÇÃO**: o preditor principal X1 tem o mesmo valor em todas as observações usadas, então não é possível estimar sua relação com Y.

### Métricas da tabela
- **R²** compara a soma dos quadrados dos resíduos com a variação de Y em torno da média. Mais perto de 1 indica maior aderência dentro dos dados ajustados; pode ser negativo quando o modelo é pior que prever a média.
- **RMSE** é a raiz do erro quadrático médio, na mesma unidade de Y. Menor é melhor ao comparar modelos na mesma resposta e nas mesmas observações; grandes erros pesam mais.
- **AIC** e **BIC** combinam erro e penalização pela quantidade de coeficientes. Em geral, menor é preferível ao comparar modelos para a mesma resposta e a mesma amostra. Não são prova de validade externa.
- **N** é o número de observações usadas; `b0` a `b7`, quando usados, são os coeficientes estimados. Seu significado depende da fórmula e das unidades de cada preditor.
- **EP bᵢ** é o erro padrão assintótico do coeficiente: quanto ele poderia variar se a amostra fosse outra, sob as hipóteses do ajuste. Está na mesma unidade do coeficiente.
- **CV% bᵢ** é o erro padrão relativo, `100 × EP / |bᵢ|`. Coeficientes com CV acima de 20% são pouco determinados pelos dados; o valor estimado pode mudar bastante com pequenas alterações da base.
- **|r| máx** é a maior correlação, em valor absoluto, entre dois coeficientes do mesmo ajuste. Valores acima de 0,99 indicam que os dados não separam bem o efeito desses parâmetros: combinações diferentes produzem curvas quase iguais. É comum em modelos de três parâmetros, como Chapman–Richards, quando faltam observações nas idades jovens.

Um R² elevado ou o rótulo **CONVERGENTE** não prova independência dos erros, ausência de viés ou capacidade de extrapolar. Examine o gráfico de dispersão e os resíduos por idade, tamanho e grupo; observe se o erro aumenta com a idade ou muda de padrão. Quando possível, avalie a predição em dados que não participaram do ajuste. Não escolha um modelo apenas pela aparência da curva ou por uma métrica isolada.
### Janela de diagnóstico do ajuste
Dê duplo clique em uma linha da tabela de ajustes para abrir o diagnóstico. A janela mostra objetivo, N, R², RMSE, MAE, bias, o status do otimizador e os alertas do ajuste.

O quadro **Parâmetros** lista, para cada coeficiente, a estimativa, o erro padrão, o CV (%) e o valor t (`bᵢ / EP`). Abaixo, a **Correlação entre os parâmetros** apresenta a matriz de correlação (triângulo inferior). A linha **Inferência** informa o status (**OK** ou **ALERTA**), os graus de liberdade do resíduo (`N − número de coeficientes`), o maior CV e a maior correlação. Alertas aparecem quando algum CV passa de 20% ou alguma correlação passa de 0,99 em valor absoluto. Os limites são referências práticas, não testes formais.

Os erros padrão são assintóticos, calculados por linearização no ponto ótimo. Eles supõem observações independentes; remedições da mesma parcela tratadas como pontos separados tornam os erros otimistas. Em ajustes de fronteira, a inferência não se aplica. Ajustes salvos antes desta versão não têm esses campos; ajuste novamente para calculá-los.

Os gráficos são:
- **Resíduos × X1**: resíduo (estimado − observado) contra o primeiro preditor do ajuste, normalmente a idade em curvas de crescimento. Use para ver viés por faixa de idade e aumento da dispersão com a idade. No objetivo de projeção, X1 é a idade inicial do par.
- **Observado × estimado**, com a diagonal de concordância perfeita.
- **Distribuição dos resíduos** em percentual do observado, entre −100% e 100%.

### Salvar e reutilizar
Salve a regressão identificando origem, unidades e significado dos preditores. O cadastro em Volumetria, Crescimento e produção ou Índice de sítio exige mapear cada entrada para o contexto correto. Trocar a unidade de X sem transformar o modelo altera sua interpretação.

## Aplicar regressões
### Como usar
Selecione a origem do modelo: regressões salvas, equações vigentes por código de Crescimento e produção ou modelos vigentes por código de Índice de sítio. Escolha a tabela de entrada, marque uma ou mais equações e mapeie X1, X2 e X3 para as colunas correspondentes. Para curvas de crescimento e modelos de sítio, a idade pode ser convertida entre anos e meses quando o nome da coluna deixa a unidade explícita; confira a unidade quando o nome não indica isso.
### Aplicação por estrato
Cada equação pode ser limitada a um estrato próprio. Na linha do modelo, escolha **Estrato · coluna** e informe em **Estrato · valor** o número ou texto a comparar. Só as linhas correspondentes recebem previsão nessa equação; as demais permanecem na tabela com a saída vazia. Deixe a coluna de estrato vazia para aplicar a equação à base toda.
### Predição direta
Para regressões salvas e Crescimento e produção, calcula `Y previsto = f(X)`. Em Índice de sítio, calcula `IS = Y observado × f(idade-base) / f(idade atual)`; selecione a coluna observada indicada pelo modelo (DAPd ou Hd). Coluna ausente ou valor não numérico produz resultado vazio naquela linha.
### Projeção entre ocasiões
No modo de projeção, calcula `Y₂ = Y₁ × f(i₂) / f(i₁)`. Y₁ é obrigatório e todos os preditores precisam ser mapeados nas ocasiões i1 e i2. Para Índice de sítio, o resultado é o DAPd ou Hd projetado pela curva selecionada. O denominador precisa ser válido e diferente de zero.
### Resultado
A tabela original é preservada e as previsões vão para uma nova tabela. Antes de aplicar em toda a base, confira algumas linhas por cálculo independente, sobretudo se o modelo usa meses e a tabela está em anos.

## Ajustar rede neural
### Entradas e ambiente
Selecione a tabela, Y numérico, as variáveis explicativas e a validação. O treinamento executa localmente em C#, dentro do DendroLab, sem Python, IFPC ou exportação dos dados para CSV. Todas as linhas da tabela são consideradas; linhas incompletas nas colunas selecionadas são descartadas. O pacote do modelo registra o total lido e a quantidade válida usada no ajuste. O consumo de memória e o tempo crescem com a quantidade de dados e dependem dos recursos disponíveis no computador.
### Parâmetros
Camadas ocultas definem quantos neurônios existem em cada camada. Ativação determina a transformação não linear. Épocas limitam passagens pelos dados; lote define quantas observações participam de cada atualização. Taxa de aprendizado controla o passo de ajuste e paciência define a parada antecipada.
### Validação e dados
Preditoras categóricas são codificadas, e o encoder é guardado para aplicação futura. O fluxo de treinamento descarta valores ausentes. Estratificar treina modelos por grupo quando selecionado; grupos pequenos ou muito diferentes exigem avaliação própria.
### Saída e interpretação
O ZIP final guarda o modelo e seus metadados para aplicação no Processador. Mais camadas não garantem melhor previsão. Confira desempenho de validação, domínio das entradas e grupos não representados no treinamento. Uma divisão aleatória de linhas pode compartilhar a mesma parcela entre treino e validação; considere essa dependência ao interpretar as métricas.

## Ajustar Random Forest
### Finalidade
Treina um conjunto de árvores de regressão que combina previsões para reduzir a instabilidade de uma árvore individual, usando a implementação C# do DendroLab, com seleção de Y, preditoras e validação da ferramenta.
### Parâmetros
Número de árvores controla a quantidade de estimadores. Profundidade máxima limita a complexidade de cada árvore. Mínimo de amostras para divisão impede partições apoiadas em poucos registros. max_features controla as variáveis consideradas no crescimento das árvores.
### Como usar
Prepare os dados, escolha as preditoras que estarão disponíveis na aplicação e configure a validação. Compare combinações de parâmetros com a mesma separação de dados. Guarde o ZIP e confira seu desempenho em observações independentes.
### Limites
Árvores não descrevem necessariamente uma curva biológica suave. Bom desempenho dentro da base não garante extrapolação para idades ou materiais não observados. Identificadores podem memorizar grupos em vez de explicar a resposta; evite usá-los como preditores sem justificativa.

## Ajustar Gradient Boosting
### Finalidade
Combina árvores sequenciais: cada etapa busca corrigir parte dos erros das etapas anteriores. Requer o ambiente de treinamento integrado, Y, preditoras e configuração de validação.
### Parâmetros
O número de estimadores e a taxa de aprendizado atuam juntos. Uma taxa pequena costuma exigir mais etapas; profundidade e mínimo de amostras controlam a complexidade. Subsample usa uma fração dos dados em cada etapa, quando aplicável ao algoritmo configurado.
### Como usar e interpretar
Compare erro de treinamento e validação; melhoria somente no treinamento pode indicar sobreajuste. Repetir tentativas e escolher a melhor no mesmo conjunto de validação também adapta a decisão àqueles dados.
### Saída
O modelo é entregue no ZIP com informações para aplicação futura. A compatibilidade entre colunas, codificação de categorias e unidades precisa ser mantida. Não interprete a soma de árvores como uma equação volumétrica de poucos coeficientes.

## Ajustar SVR
### Finalidade
Treina uma regressão por vetores de suporte, com função de kernel. Usa o ambiente local de treinamento integrado e os mesmos cuidados de preparo e validação das outras ferramentas de aprendizado.
### Parâmetros
Kernel define a forma da relação: linear, polinomial ou outra opção disponível. C regula a penalização dos desvios. Épsilon define a faixa de erro tolerada sem penalização. Grau atua no kernel polinomial; parâmetros sem efeito no kernel escolhido devem ser interpretados nessa condição.
### Como usar
Mapeie Y e preditoras, configure validação e compare escolhas de C, épsilon e kernel com os mesmos dados. A escala das variáveis influencia métodos de distância; use o fluxo de preparo guardado junto ao modelo para aplicação.
### Limites
Um C muito alto pode adaptar demais o modelo ao treinamento. O valor de épsilon está ligado à escala da resposta e não deve ser interpretado como percentual automaticamente. Confira o modelo fora da amostra antes de escolher pela aparência da curva.

## Fronteira de eficiência
### Objetivo
Extrai uma borda superior ou inferior dos dados de um gráfico, por faixas de X. Representa uma tendência extrema do conjunto escolhido; não estima automaticamente eficiência causal ou potencial biológico verdadeiro.
### Parâmetros
Escolha lado da fronteira, método de cálculo, divisão das faixas, número de faixas e mínimo de observações. Os métodos podem usar máximos/mínimos, percentis ou médias das caudas. O percentil superior determina o correspondente inferior; a porcentagem da cauda controla quantas observações extremas entram na média.
### Regra de cálculo
Máximos e mínimos mantêm o X observado. Percentis usam o X médio da faixa; médias de cauda usam o X médio dos pontos selecionados. Faixas com observações insuficientes são omitidas.
### Conferência
A fronteira respeita X, Y, estratos, filtro e exclusões do gráfico de origem. Muitas faixas podem tornar a curva instável; poucas faixas escondem variação. Compare parametrizações e confirme que os extremos não são erros de área, unidade ou identificação.

# Comparar e validar
## Comparar curvas de produção
### Entradas
Escolha uma curva base e as candidatas, confirme a unidade de idade de cada ajuste e a unidade comum da produção. Defina idade mínima, máxima, idade de referência e tolerâncias práticas relativa e absoluta.
### Comparação das curvas
A ferramenta avalia as funções numa faixa comum e descreve diferenças entre as previsões. Uma tolerância prática responde se a diferença tem importância operacional; não equivale ao nível de significância de um teste.
### Com dados observados
Opcionalmente indique uma base comum, suas colunas de idade, produção, ano e as unidades independentes. O corte da base histórica ajuda a distinguir observações antigas de novas. Sem unidades identificadas, o relatório é descritivo.
### Cuidados
Talhão e parcela podem formar uma unidade, mas observações da mesma parcela ao longo do tempo não são réplicas independentes. Dados que participaram do ajuste recente não são validação externa desse ajuste. Diferenças também podem refletir sítio, manejo, idade ou composição da amostra.

## ICA e IMA
### Finalidade e entradas
Compara modelos cadastrados em Crescimento e produção. Selecione até 12 modelos; o intervalo de análise é informado em anos.
### Fórmulas
`IMA(t) = V(t) / t`. O ICA instantâneo usa derivada numérica em relação à idade em anos. O ICA anual usa `V(t) − V(t − 1 ano)`, quando as avaliações existem. As unidades originais dos coeficientes são respeitadas na avaliação da equação.
### Resultados
O gráfico mostra IMA e ICA e marca cruzamentos. O relatório registra faixa, extremos e cruzamentos encontrados. Uma idade de cruzamento do ICA por diferença anual pode não coincidir com o máximo exato do IMA contínuo.
### Curvas com índice de sítio (IS)
Quando uma equação de crescimento usa IS como entrada, escolha **Usar IS fixo salvo na equação** ou uma curva-guia de sítio salva. Ao escolher a curva-guia, o aplicativo cria uma variante para cada valor de IS definido no gráfico. Marque as variantes que deseja analisar; as opções do mesmo modelo começam agrupadas e podem ser reorganizadas arrastando-as. Confirme que a entrada IS da equação corresponde à variável usada pelo modelo-guia, à idade-base e à unidade da curva-guia. A seleção vale só para essa análise e não altera o IS fixo registrado na equação. Gráficos de sítio antigos precisam ser reaplicados e salvos para guardar a fórmula, os coeficientes e os valores de IS exatos da curva-guia.
### Interpretação
Um cruzamento pode representar máximo ou mínimo; confirme a forma da curva. Ausência de cruzamento significa ausência detectada no intervalo analisado. Curvas coincidentes não fornecem uma idade única de culminação, e valores negativos ou não finitos precisam ser investigados.

## Testes estatísticos
### Escolha da pergunta
Use t de Welch para comparar médias de amostras independentes sem impor variâncias iguais. Use t pareado para diferenças de pares correspondentes, que a ferramenta organiza pela mesma linha das duas colunas. ANOVA compara médias de vários grupos sob seus pressupostos.
O teste F de variâncias compara dispersões e é sensível à normalidade. Brown–Forsythe fornece outra abordagem de comparação das variâncias, baseada nos desvios em relação ao centro dos grupos.
### Como usar
Escolha a tabela, o teste, a organização das amostras, a coluna de valores e os grupos. Liste e marque os grupos e informe α entre 0 e 1. Confira o número de pares ou observações válidas.
### Identidade de regressões
Seleciona uma família 1P, X, Y e grupos. Compara um ajuste comum com os ajustes separados. A estatística usa a diferença entre somas de quadrados e os graus de liberdade. Exige ajustes válidos, identificáveis e convergentes; nas famílias não lineares gerais, a inferência F é uma aproximação.
### Interpretação
Um p-valor pequeno indica incompatibilidade dos dados com a hipótese nula sob os pressupostos. Não mede tamanho do efeito e não prova causalidade. Não rejeitar a hipótese não demonstra equivalência. Confira independência, pareamento e distribuição dos resíduos; remedições não são automaticamente independentes.

## Validação de modelos
### Entradas
Escolha uma coluna observada e uma ou mais colunas de estimativas da mesma tabela. Cada modelo usa seus próprios pares numéricos válidos; diferenças de quantidade podem afetar a comparação.
### Métricas
Erro é `estimado − observado`. Bias é a média desse erro na unidade da resposta. MAE usa erros absolutos; RMSE penaliza mais os grandes desvios. MAPE usa erros percentuais absolutos e exige atenção a observados nulos ou muito pequenos.
`R² = 1 − SQ(resíduos) / SQ(total)` compara a estimativa com a média observada e pode ser negativo. R² negativo significa desempenho inferior a essa referência naquela base.
### Gráficos
A dispersão usa observado em X e estimado em Y; a diagonal representa concordância perfeita. Histograma e diagnósticos relativos ajudam a ver assimetria e viés; a faixa exibida no histograma não contém necessariamente todos os erros.
### Exemplo
Dois modelos com RMSE semelhante podem errar em idades diferentes. Examine resíduos por grupo e faixa de resposta. Se os mesmos dados foram usados no ajuste, o resultado descreve aderência e não desempenho externo garantido.

## Isolation Forest
### Finalidade
Detecta observações que são isoladas rapidamente por árvores aleatórias. O modelo usa todas as variáveis numéricas selecionadas; o gráfico mostra apenas uma projeção em dois eixos.
### Parâmetros
Configure quantidade de árvores, amostras por árvore, profundidade, número de variáveis sorteadas, limite de treinamento e semente. A contaminação define uma referência de quantil; um limiar manual de escore, quando informado, substitui essa escolha.
### Como usar
Selecione medidas como DAP, altura, idade e volume, evitando códigos usados apenas como identidade. Treine o modelo, confira os escores e, se necessário, aplique um modelo salvo a outra tabela com colunas compatíveis.
### Resultados
O relatório mantém as linhas e adiciona IF_Score e IF_Classificacao. Linhas incompletas ficam sem escore. O escore varia de 0 a 1 e não é probabilidade de erro de medição. Empates no limiar não são classificados como anomalia.
### Cuidados
Uma árvore rara pode ser biologicamente válida. Confirme a origem antes de retirar observações. O gráfico derivado de observações normais deve ser interpretado junto ao critério que produziu a classificação.

## K-means
### Finalidade
Agrupa observações numericamente semelhantes. Selecione duas ou mais variáveis quantitativas; o gráfico dos grupos usa as duas primeiras selecionadas. As curvas elbow e silhouette não dependem de eixos X/Y.
### Regra técnica
As variáveis são padronizadas por z-score antes das distâncias. A inicialização k-means++ e as repetições reduzem a dependência de um centro inicial. O agrupamento procura reduzir as distâncias quadráticas dos pontos aos seus centros.
### Escolha de K
Compare inertia, mostrada pela curva elbow, e silhouette. Inertia tende a cair com mais grupos; procure o ponto em que o ganho marginal diminui. Silhouette compara coesão com separação, mas não substitui conhecimento do domínio. É possível escolher K final em vez do automático.
### Limites e saída
O ajuste, a inertia e a silhouette usam todas as linhas completas. K mínimo começa em 2 e K máximo deve ser maior que o mínimo e caber no número de linhas completas; não há teto fixo de K. A silhouette exata compara distâncias entre todas as linhas e pode demorar em bases grandes. Identificadores numéricos ou variáveis redundantes podem dominar a separação. Os grupos são descrições estatísticas, não classes biológicas automaticamente validadas.

# Catálogos de equações
## Volumetria
### Cadastro
Cadastre ID, nome, coeficientes e tipo de volume: VTCC (total com casca), VCCC (comercial com casca), VTSC (total sem casca) ou VCSC (comercial sem casca). O editor mostra `b0`, `b1` e `b2`; betas adicionais aparecem quando são referenciados na fórmula, até `b31`. Cada beta precisa ter um valor numérico finito. Escreva os símbolos dos betas na fórmula em vez de repetir os valores numéricos. Confira também cada entrada: origem, coluna, unidade e fator. Em Modelos volumétricos, selecione uma equação e clique em Duplicar modelo para abrir uma cópia editável; informe o novo ID e ajuste os dados necessários antes de cadastrar.
### Regra técnica
Equações legadas usam a forma Schumacher–Hall quando essa é a definição registrada: `V = exp(b0) × DAP^b1 × H^b2`. Fórmulas personalizadas podem usar `exp`, `log`, potência `^` e funções como `max(a,b)`. As unidades são as entradas mapeadas no cadastro; por exemplo, `vtcc` pode receber o VTCC por árvore, `DAP` o DAP em centímetros e `Altura` a altura em metros. Um coeficiente ajustado com DAP em centímetros não deve receber milímetros diretamente.
### Como usar
Defina os modelos, confira os códigos que relacionam os dados às equações e avalie exemplos conhecidos. Em Configurações → Regras de volumetria, o padrão extrai o prefixo pelas posições definidas do lote e acrescenta `1R` ou `2R` conforme a posição configurada; exceções permitem converter um prefixo do lote para o prefixo do ID do modelo. A regra também define o ID usado quando a idade supera o limite. O Processador grava o código aplicado em `EQ_COD` e usa os modelos vigentes desse ID.
### Conferência
Nos modelos VCCC cadastrados com limite inferior, a fórmula usa `max(0, expressão)`. `max(a,b)` retorna o maior dos dois valores; assim, se a equação ajustada der volume comercial negativo para uma árvore pequena, o resultado gravado é zero. Isso não altera os betas nem recalibra a equação: apenas impede uma estimativa fisicamente impossível abaixo de zero. Confira o domínio dos dados, pois esse limite pode afetar previsões perto da faixa inferior de ajuste. Não misture volumes com e sem casca na mesma interpretação. Confira a unidade da saída, a escala de aplicação por árvore e as agregações por hectare.
Quando DAP e H são ambos exatamente zero, o Processador grava VTCC, VCCC, VTSC e VCSC como zero e não conta esse registro na auditoria de hierarquia dos volumes. Medidas parcialmente ausentes ou inválidas continuam exigindo revisão.

## Crescimento e produção
### Cadastro e vigência
Cadastre curvas com ID, família, fórmula, coeficientes, ano e versão vigente. A definição preservada por versão permite comparar curvas anteriores com as atuais e identificar qual formulação foi aplicada.
### Entradas
Mapeie idade e demais preditores, com origem, coluna, unidade, fator e agregação por parcela quando aplicável. Uma equação com várias entradas precisa de todas elas válidas; o nome do modelo não substitui o mapeamento.
### Aplicações
As curvas alimentam comparações, ICA/IMA e projeções do Ativo biológico. Nas projeções proporcionais, o denominador avaliado na condição inicial precisa ser válido e diferente de zero.
### Referências fixas em equações ajustadas
Ao registrar uma equação ajustada que usa IS como entrada fixa, escolha **Média geral do ajuste**, **Média de IS no intervalo de idade** ou **Valor informado**. A média geral é a média X2 do ajuste; para a média por intervalo, informe os limites de idade e recalcule após qualquer alteração. O resultado é salvo como entrada fixa do modelo junto ao método, valor, quantidade de observações, intervalo (quando aplicável), tabela/planilha de origem e informações do ajuste. Ao abrir uma equação salva para edição, esse resumo aparece com o valor e a proveniência; equações antigas sem esses metadados são identificadas como referência antiga sem critério registrado.
### Calibração inversa
No catálogo de Crescimento e produção, selecione uma equação e use **Calibração inversa**. Escolha qual variável independente resolver, informe os valores das demais entradas, a resposta Y desejada e os limites inferior e superior. A tabela mostra cada solução encontrada, Y calculado e resíduo. A busca amostra a faixa e aplica bisseção nos trechos com mudança de sinal; informe limites que façam sentido no domínio do modelo, pois a ferramenta não verifica extrapolação e tangências podem não ser encontradas. Y deve estar na unidade usada no ajuste original, e os valores das entradas devem respeitar as unidades da equação. A ferramenta não altera nem ativa o modelo. Se a variável resolvida for IS, pode comparar o resultado às nove classes de um gráfico-guia salvo; essa comparação é indicativa e requer confirmação da variável, idade-base e unidade compatíveis.
### Exemplo
Uma curva cuja idade é medida em meses exige conversão correta quando a análise é pedida em anos. Confira a vigência por ID e a faixa de calibração antes de projetar muitos anos além das medições disponíveis.

## Índice de sítio
### Objetivo
Organiza modelos para relacionar idade, altura e condição de sítio. Cadastre as famílias e entradas e confira a unidade de idade e altura antes de usar equações-guia em gráficos ou aplicações.
### Parâmetros de interpretação
A idade-base fornece a referência comum para comparar sítios. Nos gráficos que usam a equação-guia vigente, informe a idade-base em anos. Você pode manter o desvio percentual em torno da curva-guia ou definir a quantidade de sítios, a distância de IS entre eles e ancorar a série no IS mínimo ou máximo na idade-base.
### Como usar
Cadastre ou registre o modelo ajustado, confirme o ID e sua vigência e verifique algumas observações conhecidas. Compare classes somente depois de conferir a equivalência das unidades e do conceito de altura usado.
### Cuidados
Altura dominante e altura média são indicadores diferentes. O fato de uma coluna se chamar H não determina seu significado. Classificação de sítio depende do modelo, da idade-base e da qualidade das observações; não atribua equivalência entre classes de modelos diferentes sem verificar suas definições.
### Referência das curvas
Os valores de IS exibidos nas curvas são calculados pela equação-guia selecionada na idade-base, conforme o desvio percentual ou a série definida no gráfico. O gráfico salvo guarda os valores de IS, a equação e os coeficientes usados. Para disponibilizar essa referência em ICA/IMA ou na calibração inversa, aplique novamente e salve gráficos antigos na versão atual do aplicativo. Confira se a variável usada pelo modelo-guia, idade-base e unidade do IS são compatíveis com a equação de crescimento antes de comparar curvas.

## Regressões salvas e famílias de modelos
### Dois cadastros
Famílias descrevem a forma da equação e seus parâmetros. Regressões ajustadas salvas guardam coeficientes de uma execução concreta, com origem e configuração. Escolher uma família não equivale a selecionar um ajuste já calibrado.
### Como usar
Nas Configurações, revise as famílias disponíveis no editor de modelos de regressão. Após ajustar e conferir a convergência, salve a regressão e aplique-a pela ferramenta própria ou registre-a em um catálogo compatível.
### Cuidados técnicos
Coeficientes redundantes ou uma base sem variação suficiente podem tornar o ajuste não identificável. Mais coeficientes podem diminuir o erro de treinamento sem melhorar a previsão. Guarde unidades, domínio e significado de cada variável junto à equação.

# Planejamento de campo e GIS
## GIS: mapa e camadas
### Entradas
O mapa lê shapefiles, rasteres GeoTIFF e grades ASCII ESRI (`.asc`) do projeto. Ao adicionar uma grade ASCII, informe o EPSG porque esse formato não guarda o sistema de coordenadas. No menu de contexto do arquivo ASCII, use **Salvar como GeoTIFF…** para exportar os valores float32 e o georreferenciamento. A ferramenta **Clip** recorta rasters por cada polígono de um shapefile, ou filtra pontos e recorta polígonos de uma camada vetorial. Rasters geram um GeoTIFF por polígono com nomes vindos de um campo do DBF; vetores mantêm os atributos originais e geram outro shapefile. Camadas vetoriais precisam estar no mesmo sistema de coordenadas. O recorte raster aceita ASCII e GeoTIFF float32 ou RGB/RGBA de 8 bits; lê rasters GeoTIFF sem compressão, LZW, Deflate ou PackBits. Os GeoTIFFs de saída são gravados sem compressão.
**Mosaicar GeoTIFFs** combina arquivos de uma pasta pelo padrão informado ou cria mosaicos em lote, agrupando pelo sufixo após o último sublinhado; também pode agrupar pelo prefixo antes de um marcador (como `_max`). O método de sobreposição pode manter o primeiro/último pixel válido, escolher máximo/mínimo ou calcular média sucessiva. É possível definir resolução, reamostragem, NoData e atribuir um EPSG a rasters sem CRS; essa atribuição não reprojeta coordenadas. As entradas precisam ter o mesmo EPSG e número de bandas; a ferramenta não reprojeta. Aceita GeoTIFF clássico com amostras float32 ou RGB/RGBA uint8, e grava float32 sem compressão, com limite de 40 milhões de amostras por saída.
**Definir EPSG de GeoTIFF** cria cópias em uma pasta de saída com o EPSG informado nos metadados, sem alterar as coordenadas nem os arquivos originais. Pode substituir o código reconhecido se essa opção for marcada. A saída é float32 sem compressão; EPSGs aceitos: 4326, 3857, UTM WGS84 (32601–32660/32701–32760) e SIRGAS 2000 / UTM 18S–25S (31978–31985).
### Ferramentas LiDAR
O **Pré-processamento LiDAR** executa por projeto as etapas LAStools de catálogo, tiling com buffer, remoção de ruído, classificação do terreno e DTM, thinning, normalização, CHM, DSM e métricas de dossel/exportação XYZ. Selecione a pasta-base, subpasta dos arquivos LAS/LAZ originais e projetos; revise parâmetros e saídas opcionais antes de executar. Configure a pasta `bin` do LAStools em Configurações → Ferramentas LiDAR; esse caminho fica no computador local. O pipeline usa `lasinfo64`, `lastile64`, `lasnoise64`, `lasground_new64`, `las2dem64`, `lasthin64`, `lasgrid64`, `lascanopy64` e `las2txt64`. Se houver `.las` e `.laz` com o mesmo nome-base na pasta de entrada, o pipeline considera apenas o `.las` para evitar duplicar os pontos; quando os nomes-base forem diferentes, ambos são processados. Opcionalmente, ative **Detectar árvores individuais** para executar a detecção nas nuvens normalizadas e salvar o shapefile em `10trees`. O EPSG, algoritmo, grade, altura mínima, distância entre árvores e tamanho/buffer dos blocos são definidos na mesma ferramenta. Também é possível limpar os intermediários ao fim de cada projeto: as nuvens de entrada são preservadas, pastas geradas mantêm `.tif`/`.tiff` e, se a detecção estiver ativada, os arquivos do shapefile; LAZ intermediário, ASCII, TXT, CSV e GeoJSON gerados nessas pastas são removidos. Opcionalmente, mosaica GeoTIFFs ao final: informe um ou mais sufixos finais separados por vírgula ou ponto e vírgula; sem sufixo informado, usa todos os grupos encontrados. O agrupamento ocorre por sufixo dentro de cada pasta DTM, CHM, DSM ou métricas, exige dois ou mais TIFs, grava `*_mosaic.tif` na mesma pasta e mantém os tiles até a limpeza opcional. Se as entradas não tiverem EPSG reconhecido, informe o EPSG real para atribuí-lo às saídas; isso não reprojeta as coordenadas. Ao adicionar um GeoTIFF sem EPSG ao mapa, o aplicativo também permite atribuir o código no projeto.

**Detecção de árvores individuais (ITS)** processa LAS/LAZ normalizados com Z em metros de altura acima do terreno. A leitura LAS/LAZ é direta, sem conversão para TXT nem dependência de LAStools. Os pontos filtrados são distribuídos em arquivos temporários por blocos com buffer; um bloco é carregado por vez. O limite é 2 milhões de pontos filtrados por bloco; reduza o tamanho do bloco se esse limite for atingido. Escolha entre P85 + NMS (padrão do GRID SEARCH), janela variável de altura (Popescu & Wynne) e máximos 3D com espaçamento adaptativo inspirado em Li et al. (2012). Os artigos mostram que o desempenho depende do tipo e da densidade do povoamento; compare com árvores de referência antes de selecionar um método para inventário. Gera shapefile 3D adicionado ao mapa, GeoJSON 3D, CSV das árvores detectadas e resumo CSV por nuvem. A revisão bibliográfica e os detalhes de cada método estão em `docs/LIDAR_ITS_ALGORITMOS.md`.
As métricas cúbica e desvio padrão e a conversão ASCII→GeoTIFF são internas em C#. A conversão salva float32 sem compressão; informe EPSG quando os rasters tiverem sistema de referência conhecido.
**Desvio padrão da elevação** e **Média cúbica da elevação** agregam pontos XYZ por célula, com tamanho de célula, EPSG, NoData, mínimo de pontos e sufixo configuráveis. O desvio padrão é amostral (`n - 1`) e exige ao menos dois pontos; a média cúbica é `cbrt(média(z³))`. As saídas podem ser GeoTIFF, ASCII ESRI ou ambas. O processamento é interno em C# e não exige FUSION nem LAStools. Entradas tabulares aceitas: TXT, CSV, XYZ e PTS, com X/Y/Z em cabeçalho ou nas três primeiras colunas. Arquivos LAS sem compressão também são aceitos; LAZ comprimido não é suportado.
### Navegação e visibilidade
Adicione camadas em Conteúdos, arraste para mover e use a roda para aproximar ou afastar. O checkbox da camada controla sua exibição. Duplo clique em um vetor ou raster abre o mapa e enquadra sua extensão. No menu de contexto de um raster ASCII ou GeoTIFF, escolha **Simbologia raster** para selecionar a rampa de cores e informar os limites mínimo e máximo; vazios usam os extremos válidos dos dados. O zoom de raster preserva os pixels com vizinho mais próximo. Na aba **GIS** da faixa superior, clique em **Identificar pixel** e depois no mapa para ver o valor de cada raster numérico visível naquele ponto; sobreposições são listadas juntas. O mapa base usa OpenStreetMap e pode precisar de rede para carregar regiões ainda não disponíveis no cache.

Na **Predição de volume LiDAR**, selecione um campo do shapefile como chave para o resumo. O arquivo `*_resumo_volume.xlsx` agrupa os pixels estimados por valor dessa chave e apresenta quantidade de pixels, média, mediana e desvio padrão amostral.
### Projeções
O leitor tem suporte aos sistemas reconhecidos pelo aplicativo, incluindo geográfico, Web Mercator e Transversa de Mercator/UTM. Projeção desconhecida é informada; ausência de PRJ pode levar à interpretação como longitude/latitude. Para amostragem, use explicitamente coordenadas projetadas em metros.
### Interpretação
O mapa é uma visualização. Medidas de área e distância do planejamento são calculadas no sistema projetado da origem. A área aparente na tela do mapa base não deve substituir os cálculos em uma projeção adequada à região.

## Amostragem
### Entrada e identificação
Abra Ferramentas → Amostragem e escolha o shapefile de polígonos dos talhões. Campo identificador e Campo de projeto são seletores carregados da tabela de atributos desse arquivo. Procurar shapefile inclui uma origem externa no combo; trocar o arquivo atualiza os campos.
### Intensidade e borda
Hectares por parcela define a intensidade. As faixas de área e seus mínimos determinam a quantidade por talhão. Nos talhões da faixa maior, usa-se `teto(área_ha / hectares_por_parcela)`. Recuo negativo da borda restringe a área elegível; quando o buffer elimina o polígono, o fluxo conserva o original como fallback.
### Métodos
A sistemática atual usa centros ou vértices da malha em D1, a malha complementar em D2, fragmentos disponíveis em D3 e um ponto interno em D4 para talhões ainda vazios. D1 conserva os pontos válidos da malha e pode ultrapassar a quantidade teórica de um talhão. A sistemática com início aleatório desloca a origem da malha de forma reproduzível.
Distância máxima, ou maximin, começa por um candidato aleatório e escolhe candidatos afastados dos já selecionados. É uma heurística de cobertura espacial; sua saída não deve receber interpretação de probabilidades GRTS.
### Saída
Gerar no mapa salva uma nova camada em Conteúdos → Dados vetoriais. Os pontos usam azul, laranja, roxo e vermelho conforme a rodada; no GRTS, Base é azul e Reserva é laranja. O checkbox controla a camada. A exportação está no botão direito sobre a amostra e copia SHP, arquivos auxiliares, CSV, SVG e o registro de desenho `.design.json`.
### Numeração
A numeração por lote considera os primeiros 14 caracteres do identificador, com separação opcional por projeto. A ordem interna pode ser X/Y ou rodada. O número exibido no resultado é uma identidade operacional; a ordenação dos números não muda o sorteio que escolheu os pontos.

## GRTS: desenho e parâmetros
### Objetivo
Seleciona uma amostra espacialmente distribuída por endereços hierárquicos randomizados de quadrantes e amostragem sistemática na linha de probabilidades. Polígonos são aproximados por candidatos em grade hexagonal. A semente reproduz o resultado com a mesma origem e configuração.
### Estratos e quantidade
Escolha cada talhão, a área inteira ou um campo de atributos para formar estratos. Com campo ou área inteira, a quantidade é garantida por estrato, não por cada talhão que ele contém. A quantidade pode vir da intensidade, de um número fixo, da tabela por estrato ou do planejamento normal com confiança, erro relativo e CV.
O planejamento usa `n = teto((z × CV / erro)²)` e mínimo de duas parcelas por estrato. CV deve vir de informação anterior ou piloto; a precisão alcançada só pode ser avaliada com medições. Não se usa o número artificial de candidatos como tamanho finito da população para reduzir essa quantidade.
### Probabilidades
Igual por unidade de área dá a mesma intensidade à área elegível. Proporcional usa um campo numérico positivo como multiplicador por unidade de área. Por categoria usa o campo categórico e a quantidade esperada de parcelas em cada estrato e categoria; as quantidades devem ser positivas e somar o tamanho de base do estrato. São expectativas, não cotas fixas em cada realização.
### Candidatos, distância e reservas
Densidade controla candidatos por parcela e custo de execução. Distância mínima e tentativas procuram uma configuração com o espaçamento pedido no conjunto Base + Reserva dentro de cada estrato. Se o limite não for alcançado, o resultado conserva a quantidade e informa a distância obtida. Substitutas usam ordem hierárquica reversa e recebem ordem de uso própria.
### Pesos e limites
PI_APROX e PESO descrevem o quadro finito de candidatos; PESO_HA representa expansão em hectares da área elegível. Com ajuste de distância ou reservas, esses valores são nominais do desenho de base e PI_EXATA fica falso. Uma reserva não é uma observação adicional coletada: só entra na análise segundo o protocolo de substituição.
A ferramenta seleciona locais e registra o desenho. Ainda não calcula média de volume, intervalo de confiança do inventário, variância espacial ou ajuste por não resposta. Não inclui parcelas históricas obrigatórias. Confira `.design.json` para semente, parâmetros, tamanhos por estrato, tentativas, distância obtida e avisos.

# Configurações do projeto
## Configurações: aplicar e salvar
### Onde ficam
Abra Projeto → Configurações. As abas reúnem mapeamentos, cadastro, altura, processamento, estatística e saída, além dos editores de identificação, colunas do resumo direto, regras de volumetria e famílias de regressão.
### Como usar
Edite os parâmetros e use Aplicar configurações. A validação confere a estrutura e as regras; se aparecer um erro, revise o campo indicado. Salve o projeto para reutilizar as escolhas. Fechar o diálogo sem aplicar não publica as alterações da cópia em edição.
### Alcance
Configurações novas valem para operações futuras. Tabelas e versões já calculadas não são recalculadas apenas por mudar um mapeamento. O catálogo de Volumetria, o de Crescimento e produção e o de Índice de sítio têm telas próprias de cadastro.
### Roteiro de conferência
Confirme primeiro origem, worksheet e cabeçalho; depois colunas e unidades; em seguida identificação, cadastro, altura e modelos. Por fim revise estatística e saída. Esse roteiro ajuda a distinguir erro de dado de erro de configuração.

## Atalhos de teclado
### Onde consultar
Abra Projeto → Configurações → **Atalhos** para ver a lista de comandos ativos. Os atalhos são predefinidos. Para abrir atributos, selecione antes um shapefile em Conteúdos.
Ao renomear um conteúdo, grupo ou gráfico, o campo de nome aparece na própria árvore: Enter confirma, Esc cancela e sair do campo confirma a edição.
### Comandos
| Atalho | Ação |
|---|---|
| Ctrl+Alt+↑ / Ctrl+Alt+↓ | Expandir / recolher todas as pastas de Conteúdos |
| Ctrl+T | Abrir a tabela de atributos do shapefile selecionado |
| Ctrl+S | Salvar o projeto |
| Ctrl+Shift+K / Ctrl+Shift+L | Mostrar Ferramentas / Conteúdos e focar a busca |
| F2 / Delete | Renomear / remover o item selecionado em Conteúdos |
| F1 | Abrir o manual |
| Ctrl+F1 | Fixar ou desafixar a faixa de opções |
| Ctrl+Alt+← / → ou Ctrl+Shift+← / → | Navegar entre gráficos salvos |
| Ctrl+C / Ctrl+V | Copiar / colar células nas grades compatíveis |
| Tabela de atributos: Ctrl+A / Ctrl+C | Selecionar todas as linhas visíveis e copiar linhas com cabeçalhos para colar no Excel |

## Configurações: inventário, colunas e unidades
### Mapeamento
Relacione os conceitos usados no cálculo aos nomes reais de colunas: talhão, parcela, lote, DAP, altura, data, dimensões da parcela e declinações. O nome apresentado no arquivo pode ser diferente do conceito interno.
### Unidades
Defina explicitamente DAP e altura. Dados em mm e dm são frequentes, mas as colunas podem estar em cm e m. A conversão do inventário e o fator de entrada de uma equação são etapas diferentes: revisar ambos evita conversão repetida.
### Área da parcela
Comprimento, largura e declinações participam da validação e conversão da área conforme o formato admitido. Configure o tratamento de declinações vazias; assumir zero precisa corresponder ao protocolo de campo, pois altera a área horizontal e as expansões por hectare.
### Exemplo e diagnóstico
Um DAP registrado como 200 mm corresponde a 20 cm. Interpretá-lo como 200 cm multiplica a área seccional por 100. Se uma parcela inteira tem todos os indicadores muito altos, confira a área e as unidades antes de investigar árvores individualmente.

## Configurações: cadastro florestal
### Entradas
Selecione o arquivo do cadastro, a worksheet, sua chave e as colunas de data de plantio e área efetiva. A chave do cadastro pode ter nome diferente da chave do inventário, mas precisa representar a mesma unidade.
### Uso técnico
A data de plantio permite calcular idade em relação à medição. A área efetiva participa das consolidações territoriais. Um cadastro repetido para a mesma chave pode tornar a ligação ambígua; confira as duplicatas antes de processar.
### Idade por informação alternativa
Quando a configuração permitir fallback de idade a partir de um código ou padrão anual, revise o padrão e sua interpretação. Essa regra é uma alternativa controlada à data cadastral; não substitui a confirmação das datas reais de plantio.
### Exemplo
Se o inventário usa o código de talhão e o cadastro usa código de lote, o vínculo pode agregar áreas incorretamente. Compare algumas chaves e seus atributos manualmente, inclusive casos sem correspondência, antes da execução em lote.

## Configurações: identificação
### Objetivo
Define quais colunas distinguem árvore, parcela, talhão, lote e base. Identidade correta impede unir registros diferentes e fornece o vínculo para processos como pareamento temporal, revisão e auditoria.
### Como configurar
Escolha uma tabela para consultar seus campos e marque as colunas de cada chave de árvore, parcela, talhão e lote. As colunas da base e o tipo de inventário acompanham as identidades do processamento. No pareamento temporal, a origem não é adicionada à chave por padrão. Fonte é uma opção de origem criada na junção, mas outra combinação pode ser mais adequada.
### IFC, IFPC e MISTO
A coluna configurada para tipo tem prioridade. No automático, o sistema procura campos conhecidos e os nomes de Fonte; quando isso não identifica o tipo, usa a escolha do Processador. Em modo misto, a origem precisa distinguir o tipo de cada linha.
### Exemplo
Árvore 1 da Parcela 1 do Talhão A é diferente da Árvore 1 do Talhão B. Em remedições, a data distingue ocasiões de medição; no pareamento, ela sai da chave que busca a mesma unidade ao longo dos anos. Decida também se Fonte representa uma população diferente ou apenas uma campanha posterior.

## Configurações: altura e modelos
### Modos
KEEP_FILE conserva a altura do arquivo. MODEL_GENERAL usa o modelo geral selecionado. FINETUNE_MODEL ajusta o uso do modelo com dados locais segundo os parâmetros de calibração admitidos. O modo legado CALIBRATE é recusado pelo processamento atual; não deve ser tratado como equivalente ao finetune.
### Modelo e variáveis
Selecione o pacote do modelo e confira as entradas previstas nos metadados. Para um modelo pré-treinado, os nomes e a ordem efetivos das entradas precisam seguir o pacote. Não reordene livremente preditores esperando o mesmo resultado.
### Variáveis auxiliares
Variáveis customizadas podem derivar fórmulas, diferenças entre datas ou colunas do cadastro. Estatísticas por parcela têm nome, coluna, função, fórmula e filtro. Essas expressões usam o parser do aplicativo, não execução de scripts arbitrários.
### Finetune e diagnóstico
Os mínimos de amostras por etapa controlam quando aplicar correções de viés, ajuste linear ou calibração com regularização Ridge. Ridge alpha controla a penalização. Amostras pequenas não sustentam correções complexas. Debug habilita campos intermediários e saídas de conferência; não significa que todo valor intermediário seja resultado final de inventário.

## Configurações: processamento e duplicatas
### Regras
Confira o tipo de processamento, o tratamento de árvores duplicadas, parâmetros de consolidação e as opções específicas do modo escolhido. Identificação e remoção de duplicatas são decisões ligadas: duplicata é avaliada pela chave configurada.
### Ordem do cálculo
Quando habilitada, a remoção de árvores duplicadas ocorre antes do ajuste de altura e das somas. O arquivo de entrada não é reescrito por essa etapa. Uma chave incompleta pode retirar árvores distintas; uma chave detalhada demais pode deixar duplicatas passarem.
### Conferência
Compare contagens antes e depois e confira exemplos de chaves repetidas. No fluxo versionado, a revisão usa o processamento original e os fatores publicados. No resumo direto, o fator opcional é aplicado por árvore antes das somas, conforme esse modo.
### Exemplo
Se Cova identifica a posição e Fuste distingue brotações, omitir Fuste pode fazer dois indivíduos válidos parecerem repetidos. Verifique as colunas que efetivamente identificam a sua unidade de campo.

## Configurações: estatística do inventário
### Parâmetros
Nível de confiança controla o quantil usado nos intervalos admitidos pelo relatório. Mínimo de parcelas condiciona o cálculo de dispersão e erro. Erro máximo de alerta destaca resultados para revisão, sem mudar as medições.
### Idade e tempo
A chave temporal ativa separa remedições nos agrupamentos pertinentes. Sem separação adequada, medições de épocas diferentes podem aparecer na mesma consolidação. Confirme a unidade temporal e a coluna de data antes de comparar campanhas.
### Interpretação
Intervalos usam as unidades amostrais e as regras do relatório, não uma certificação automática de independência. Muitas árvores na mesma parcela não equivalem a muitas parcelas independentes. Não troque o nível de confiança por um limiar de aprovação de qualidade de campo.
### GRTS e relatórios
As opções estatísticas do processamento não implementam automaticamente a variância de um desenho GRTS. O dimensionamento por CV do planejamento e a estimação estatística após a coleta são etapas diferentes. Preserve o desenho amostral junto das medições para a análise adequada.

## Configurações: regras de volumetria e comparação IFC
### Volumetria
Regras de volumetria reúne o limite de idade e o mapeamento que gera o ID das equações a partir do Lote: posições do prefixo, posição de classe, sufixos, ID geral e exceções de prefixo. Os coeficientes, entradas, tipos de volume e vigência são cadastrados no catálogo próprio. Confira `EQ_COD` no resultado para confirmar a ligação aplicada antes de processar a base inteira.
### Comparação IFC
Quando habilitada e aplicável ao resultado, a comparação utiliza parâmetros e limiares para classificação e formatação. Os limiares verde e amarelo orientam destaque; não alteram a equação volumétrica por si só.
### Leitura dos resultados
Uma cor é um sinal de enquadramento na regra configurada, não uma prova de erro nem uma aprovação técnica automática. Verifique o referencial comparado, a definição do indicador e a unidade antes de mudar o limiar para reduzir alertas.
### Rastreabilidade
Registre a mudança de parâmetros e reexecute o fluxo apropriado quando precisar de novo resultado. Resultados antigos permanecem associados ao contexto em que foram calculados.

## Configurações: colunas do resumo direto
### Objetivo
Controla as colunas opcionais por nível: árvore, parcela, talhão, lote e projeto. No nível de lote, **Idade_meses** pode ser habilitada para incluir a média das idades dos talhões que compõem o lote. As caixas obrigatórias ficam protegidas porque sustentam identificação, rastreabilidade ou indicadores necessários à auditoria.
### Como usar
Abra a aba correspondente e marque os campos desejados ou use Habilitar opcionais e Desabilitar opcionais. Aplique, salve o projeto e habilite os níveis de saída no Processador.
### Efeito técnico
Desativar uma coluna reduz a apresentação daquele resultado. Não muda os cálculos internos, as variáveis usadas no modelo de altura nem a calibração. A seleção vale para novos processamentos; tabelas anteriores são preservadas.
### Exemplo
É possível omitir um indicador auxiliar da tabela por árvore e mantê-lo no resumo por parcela. Ao preparar um relatório para terceiros, preserve os campos essenciais para conferir unidade, área e origem do resultado.

## Configurações: saída e exportação
### Opções
O sufixo do arquivo e a seleção de abas controlam nomes e relatórios exportados. Abas auxiliares, informações, modelos aplicados e cálculos dependem das opções correspondentes; saídas de debug exigem esse modo habilitado.
### Fluxos diferentes
Tabelas de trabalho ficam no projeto e podem ser exportadas individualmente. O inventário versionado tem regras próprias para exportar a versão aprovada vigente. Na amostragem, a exportação está no botão direito da camada e inclui o registro do desenho.
### Conferência
Confirme qual versão, tabela e seleção de abas estão sendo entregues. Habilitar uma aba não cria retroativamente um resultado que não foi calculado. Excel e CSV são saídas para intercâmbio; o projeto preserva a organização de trabalho e os históricos pertinentes.

## Configurações: modelos de regressão
### Finalidade
O editor define as famílias matemáticas disponíveis para os ajustes. Uma família reúne fórmula, coeficientes e preditores; o ajuste posterior estima valores para esses coeficientes com uma base de dados.
### Como configurar
Escolha uma família compatível com a pergunta, confira quantidade e significado das variáveis e revise domínio e nomes dos coeficientes. Aplique e salve para reutilizar o catálogo no projeto.
### Cuidados técnicos
Evite expressões com coeficientes que fazem exatamente o mesmo papel: isso pode impedir identificação e testes de modelos. Fórmulas precisam produzir valores finitos para as entradas válidas da análise. Uma fórmula estatisticamente ajustável ainda pode ser biologicamente inadequada fora da faixa observada.
### Uso posterior
Regressões salvas após o ajuste são aplicações concretas dessas famílias. Antes de usá-las no processamento ou em projeções, confira o mapeamento das variáveis, as unidades e a origem dos dados de calibração.


## Imagens NOAA e Sentinel-2

Em Ferramentas > Mapa e satélite, abra Imagens NOAA ou Imagens Sentinel-2. Informe a área em coordenadas WGS84 ou carregue a caixa envolvente de um shapefile do projeto. As imagens geradas são georreferenciadas e abertas no GIS.

NOAA oferece RGB e NDVI com periodicidade semanal, mensal ou anual para o NDVI. Escolha a data de referência e a largura da imagem. A resolução regional serve como contexto amplo; não separa árvores nem talhões pequenos.

Sentinel-2 permite buscar cenas L2A por intervalo e cobertura de nuvens. Selecione a cena, o produto (RGB, falso colorido, NDVI, EVI, NDMI, NDWI ou SAVI) e a resolução. A geração mascara nuvens, sombras e neve e usa a conta Sentinel Hub/Copernicus configurada em Configurações. Credenciais ficam protegidas no perfil Windows, fora do projeto.

No menu do vetor em Conteúdos, Abrir tabela de atributos permite editar e salvar os atributos no DBF. Na tabela, use Ctrl+A para selecionar as linhas visíveis e Ctrl+C para copiar campos e cabeçalhos; cole no Excel. A ferramenta GIS pode exibir GeoTIFF e PNG georreferenciado acompanhado de seus arquivos de referência.

## Painéis e navegação

As setas de janela anterior/próxima ficam acima dos painéis, dentro da janela. Painéis desafixados preservam a moldura arredondada e possuem largura mínima para o conteúdo. No nó Resumo direto, use Remover processamento para excluir a execução preservando a base de origem. Remover a própria base também alcança seus resultados dependentes.

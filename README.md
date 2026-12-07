# LFS Mod Creator

Aplicação auxiliar WPF para preparar modelos de veículos antes de continuar o trabalho no LFS Editor oficial. Requer Windows e .NET 8 SDK.

## Recursos implementados

- Importação OBJ com materiais MTL, UVs e resolução de texturas externas.
- Importação FBX por AssimpNetter, integrada à mesma `SceneModel`, Viewport, Scene Explorer, Material Editor, Texture Manager, UV Inspector, Geometry Analyzer e ações de seleção/Undo/Redo.
- Scene Explorer com nós pai/filho e meshes separados; nomes FBX duplicados recebem rótulos únicos sem perder `OriginalName`.
- Transformações numéricas e por gizmo, seleção múltipla, pivôs, bake, Undo/Redo, enquadramento e vistas ortográficas/perspectiva.
- Material Editor, Texture Manager e Geometry Analyzer; UV Inspector e diagnóstico de geometria.

## Importar modelos

Escolha **IMPORT MODEL** e abra um `.obj` ou `.fbx`.

Para OBJ, mantenha o MTL e as texturas referenciadas acessíveis ao arquivo. O resolvedor procura primeiro caminhos associados e depois imagens nas pastas próximas.

Para FBX, revise a janela de opções: materiais, referências de textura, hierarquia, geração de normais ausentes, conversão Z-up para Y-up e escala uniforme. A geometria é triangulada e as transformações dos nós são aplicadas aos vértices para o renderer atual. O botão **CANCEL IMPORT** cancela o trabalho gerenciado; a leitura nativa do Assimp não pode ser interrompida e só responde ao cancelamento quando retorna. A cena aberta só é trocada após uma importação válida.

## FBX: estado e limites

**Implementado:** leitura via Assimp; meshes instanciadas sem fusão; nós e matrizes locais; posições transformadas; escala uniforme; triangulação; UV0 e canais adicionais disponíveis; normais e tangentes; propriedades básicas de materiais (nome, cores difusa/ambiente/especular, opacidade, brilho); referências externas de texturas difusas, normais e especulares. OBJ segue usando seu parser existente.

**Parcial:** a viewport exibe textura difusa, mas mapas normais/especulares são apenas preservados como referências. Texturas embutidas não são extraídas. A transformação de nós é baked nos vértices; a edição de um pai não transforma os filhos em tempo real. A opção de conversão vertical é uma rotação Z-up para Y-up adicional; confira o resultado conforme os eixos do arquivo. A etapa de leitura nativa não fornece progresso.

**Ainda não implementado:** importação de câmeras/luzes, animações, skinning, blend shapes, materiais PBR completos, preservação de polígonos originais após triangulação, edição de transforms da hierarquia ou exportação final para formatos proprietários do LFS.

## Dependência e distribuição

O projeto referencia o pacote NuGet **AssimpNetter 6.0.6** no projeto Importers. O pacote fornece assemblies gerenciados para .NET moderno e runtimes nativos Windows x86/x64/ARM64, Linux x64/ARM64 e macOS x64/ARM64. O teste automatizado importa a fixture ASCII em Windows x64. O perfil `win-x64` publica o aplicativo self-contained e inclui `assimp.dll` x64 e os runtimes .NET/Windows Desktop. Outros sistemas/arquiteturas não foram publicados nesta sessão.

## Validação

Testes automatizados cobrem OBJ e modelos Core, validação/cancelamento FBX e uma fixture ASCII criada para este projeto com dois meshes, materiais, normais, UVs, hierarquia e transforms com valores conhecidos. A fixture testa a importação real através do Assimp nativo. O pacote e o aplicativo são construídos para .NET 8.

**Teste manual com veículo real:** não executado nesta atualização. A validação v0.6.1 é automatizada e não inclui a abertura de um veículo real.

## Compilar, testar e executar

```powershell
dotnet restore .\LfsModCreator.slnx
dotnet build .\LfsModCreator.slnx
dotnet test .\LfsModCreator.slnx
dotnet run --project .\LfsModCreator.App\LfsModCreator.App.csproj
```

Para publicar Windows x64 self-contained no diretório `artifacts/publish/win-x64`:

```powershell
dotnet publish .\LfsModCreator.App\LfsModCreator.App.csproj -p:PublishProfile=win-x64
```

A publicação do veículo continua sendo feita pelo LFS Editor oficial. Este aplicativo não cria formatos finais proprietários do LFS.

## Update v0.5 — Geometry Optimizer e LOD Generator

**Geometry Optimizer:** abra por View → Geometry Optimizer ou pelo botão OPTIMIZER. Selecione um ou vários meshes, defina a redução ou uma meta de triângulos por mesh, escolha erro máximo e restrições de borda, costura UV e normais. Marque manualmente cada objeto como AllowOptimization, ProtectGeometry ou Ignore. Clique PREVIEW para calcular fora da UI e comparar Original/Optimized; APPLY pede confirmação. Objetos e materiais não são fundidos. Cada objeto/submesh é processado isoladamente.

O simplificador usa **Quadric Error Metrics (QEM) para edge collapse**, avaliando o erro nas extremidades existentes da aresta e aplicando lotes de colapsos não adjacentes. Preserva atributos escolhendo um vértice original como sobrevivente; índices de UV, normais, tangentes e demais canais UV acompanham esse vértice. A opção de costura bloqueia vértices com UVs divergentes na mesma posição; bordas abertas e mudanças bruscas de normais também são protegidas por padrão. Meta de triângulos é aproximada: restrições, erro, topologia ou prevenção de inversões podem deixar mais triângulos que o pedido. O erro QEM é aproximado, não uma garantia de distância máxima da superfície.

**Proteção de objetos:** a lista permite configurar AllowOptimization, ProtectGeometry ou Ignore. A identificação das peças é manual; o programa não infere rodas, vidros ou carroceria pelo nome.

**LOD Generator:** abra por View → LOD Generator ou pelo botão LOD GENERATOR. Escolha individualmente as reduções de LOD1, LOD2 e LOD3, gere a prévia e compare cada nível com o original. Ao adicionar, as cópias ficam separadas e ocultas no grupo Generated LODs do Scene Explorer. LOD0 é o modelo original. Undo remove os níveis adicionados e Redo os restaura. Esses níveis são organização interna; não foi comprovada compatibilidade com o sistema de LOD do Live for Speed.

**Diagnóstico e reparo:** ANALYZE MESHES informa vértices duplicados, triângulos degenerados, normais ausentes/inválidas/invertidas, componentes conectados e malhas vazias. RECALCULATE NORMALS e REMOVE DEGENERATE FACES mostram uma comparação e pedem confirmação. As alterações guardam posições, índices, UVs, normais, tangentes e canais adicionais no Undo/Redo global. A remoção atua em faces degeneradas; duplicatas são diagnosticadas, não fundidas automaticamente.

### Limites da simplificação

- Preservação de bordas, UVs e normais é controlada por restrições; não garante topologia ou aparência perfeitas. Objetos abertos e malhas com muitas costuras podem reduzir pouco ou nada.
- O vértice sobrevivente conserva seus atributos originais sem interpolação. Metas agressivas podem mudar a silhueta; confira a comparação.
- Limites de materiais são mantidos porque cada `SceneObject` é processado individualmente. Submeshes com materiais diferentes precisam continuar separados na cena.
- O diagnóstico de normais invertidas é heurístico. Os snapshots de geometria tornam Undo/Redo reversível, mas podem consumir memória em malhas grandes; a viewport WPF também pode ficar lenta com veículos densos.
- Otimizador e LOD foram testados em fixtures pequenas, não visualmente em veículo real. Antes do uso em projeto, confira carroceria, rodas, peças pequenas, materiais/UVs e Undo/Redo com um veículo licenciado.

## Update v0.6 — Project System

Ao iniciar, **LFS Mod Creator — Start Page** oferece New Project, Open Project, Recent Projects e Recover Session quando houver snapshot. Recentes mostram nome, caminho, hora local da última abertura e disponibilidade do arquivo. Remove Recent apaga somente a entrada de histórico. Ao escolher um projeto, o aplicativo abre o editor existente. Também é possível usar **File → New Project**, **Open Project**, **Save Project** e **Save Project As**; Ctrl+N, Ctrl+O, Ctrl+S e Ctrl+Shift+S estão disponíveis. A janela confirma alterações pendentes antes de abrir outro projeto, importar uma cena substituta ou fechar. Recentes armazenam somente nome, caminho e hora de abertura, com limite de 20 entradas.

O arquivo `.lfsproject` é um pacote ZIP versionado (formato 1): `project.json` guarda metadados, materiais, IDs, transforms, hierarquia, opções e referências; `geometry.bin` guarda posições, índices, UVs, normais, tangentes e canais adicionais. O SHA-256 da geometria é validado ao abrir. Salvar grava um arquivo temporário, reabre para validar e então substitui o destino; a cópia anterior também fica como `.bak`. Os caminhos internos ao diretório do projeto são relativos e os externos permanecem absolutos.

**Project Assets Manager** lista referências, estado Found/Missing e uso por material/objeto; selecione um item e use Relink selected para localizar um arquivo ausente. **Collect Project Assets** copia referências disponíveis para `Assets/Models`, `Assets/Textures` ou `Assets/Materials`, resolve colisões com sufixos e atualiza os caminhos sem mover os arquivos originais.

Em **File → Project Settings**, configure Enable Auto Backup, Backup Interval (1–1440 minutos), Maximum Backup Files (1–1000) e Backup Before Save. As preferências são gravadas em `%LocalAppData%/LfsModCreator/settings.json`; Open Backup Folder abre a pasta `Backups` do projeto atual. Snapshots têm retenção configurada e operações de backup do mesmo projeto são serializadas. Snapshots de recuperação ficam em `%LocalAppData%/LfsModCreator/Recovery`. Na Start Page, Recover Session restaura o snapshot como sessão sem caminho para não substituir o original; salve com Save As. Se houver mais de uma recuperação, a mais recente é apresentada primeiro.

O **LOD Generator** guarda no projeto reduções LOD1/2/3, metas de triângulos, preservação de bordas/costuras UV/normais, ângulo de normais e erro máximo. Essas preferências são independentes das cópias de LOD adicionadas à cena. A proteção AllowOptimization/ProtectGeometry/Ignore continua vinculada a cada objeto e também é persistida. Arquivos v0.6 sem `LodSettings` abrem com valores padrão (50/75/90%, restrições habilitadas e sem limite prático de erro), sem alterar o número de formato 1.

Limitações: o histórico Undo/Redo não é persistido. LODs adicionados à cena são meshes independentes; a aplicação não infere relações de nível nem exporta LOD para o formato do Live for Speed. O Assets Manager não incorpora dependências de MTL que não estejam referenciadas pela cena. A navegação visual da Start Page não tem teste automatizado WPF; os serviços de recentes, preferências, recuperação e persistência de LOD têm testes Core. Nenhuma interface foi aberta para inspeção visual nesta validação.

Durante o restore/build pode aparecer `NU1900` quando o NuGet não consegue acessar `https://api.nuget.org/v3/index.json` para consultar avisos de vulnerabilidade. O build ainda pode concluir usando dependências já restauradas; esse aviso não é tratado como validação de vulnerabilidades bem-sucedida.

Na validação automatizada v0.6.1, `dotnet restore .\LfsModCreator.slnx` concluiu com `NU1900`, `dotnet build .\LfsModCreator.slnx` concluiu sem erros e `dotnet test .\LfsModCreator.slnx` aprovou 36 testes. A navegação WPF não foi exercitada abrindo janelas; não houve teste manual com veículo real.

## Update v0.7 — Advanced Scene Management

O Scene Explorer mantém a hierarquia OBJ/FBX e permite criar grupos vazios pelo menu de contexto da raiz ou criar um grupo com a seleção pelo botão **Create Group**. No menu de um grupo, crie grupos aninhados, renomeie, remova (meshes e subgrupos são promovidos ao pai), adicione a seleção, selecione todo o conteúdo, bloqueie/desbloqueie, oculte/mostre e expanda/recolha. Use o menu de um mesh para movê-lo entre grupos ou removê-lo do grupo atual. As operações estruturais entram no Undo/Redo global.

Grupos organizam referências de `SceneObject`; não copiam geometria. Coleções são independentes da hierarquia e permitem associação do mesmo objeto a várias coleções. **Collections** abre o gerenciador para criar, renomear, excluir, adicionar/remover a seleção, selecionar membros e ocultar/mostrar uma coleção. Menus de contexto também permitem criar uma coleção a partir da seleção e adicionar objetos a coleções existentes. Undo/Redo cobre essas operações.

O bloqueio pode ser definido em meshes ou grupos. Grupos bloqueados protegem os descendentes. Itens bloqueados mostram um cadeado e não podem ser escolhidos por clique na viewport; continuam selecionáveis pelo Explorer para administração. Transformações, bake de transform, pivôs, duplicação e Geometry Optimizer ignoram objetos bloqueados. Excluir uma seleção bloqueada pede confirmação. Visibilidade é independente do lock; Hide/Show, Hide Others, Isolate/Restore Isolation e Show All preservam Undo/Redo. Selecionar visíveis, desbloqueados, inverter, selecionar filhos/pai ou o conteúdo do grupo complementa Select All. Expand/Collapse atua na árvore toda.

O painel Selected Object exibe nome, ID, tipo, vértices, triângulos/faces, material, mapas difuso/normal/especular, dimensões, transforms, visibilidade, lock, grupo e coleções. Para transformar vários objetos, selecione meshes no Explorer ou viewport e escolha **MEDIAN POINT**, **INDIVIDUAL ORIGINS** ou **CUSTOM PIVOT** no toolbar. Custom Pivot usa o centro mundial do objeto primário selecionado. Transformações mantêm os transforms individuais e são registradas no histórico.

Grupos e coleções, IDs e relações, flags de lock e visibilidade são persistidos dentro de `project.json` no pacote `.lfsproject`. Os novos campos são opcionais no formato 1; projetos v0.6/v0.6.1 recebem nodes não-grupo desbloqueados/visíveis e nenhuma coleção, preservando a compatibilidade. Nenhuma geometria é duplicada para organizar a cena.

Limitações v0.7: a multi-seleção no Explorer usa Ctrl-click; não há Shift-range. A seleção geométrica na viewport continua limitada ao hit-test de um mesh, sem box/lasso. Coleções são filtros organizacionais, não camadas de renderização; ocultar uma coleção altera a visibilidade efetiva dos membros. Não há suporte para pivô 3D livre editável, apenas o centro do objeto primário. O Explorer ainda reconstrói a árvore após operações; virtualização/incrementalização para milhares de nós fica pendente. A interface não foi aberta para inspeção visual e nenhum veículo real foi usado nesta etapa.

Na validação v0.7, `dotnet restore .\LfsModCreator.slnx` concluiu, `dotnet build .\LfsModCreator.slnx` concluiu com 0 erros e `dotnet test .\LfsModCreator.slnx` aprovou 42 testes (0 falhas/ignorados). Restore/build/test emitiram `NU1900` para `api.nuget.org` indisponível durante a consulta de vulnerabilidades. O comando de testes também informou ausência de `VSTEST_ARTIFACTS_DIRECTORY` e usou um diretório temporário privado; isso não impediu a execução.

## Update v0.8 — Advanced Material & Texture Pipeline

O **Material Editor** edita cor difusa/ambiente/especular, opacidade, brilho, referência de textura difusa, referências de mapas normal/especular e escala, offset e rotação UV. Essas alterações ficam no Undo/Redo e no `.lfsproject`. A **Material Library** permite criar, duplicar com ID independente, renomear (atualizando os objetos associados), pesquisar, aplicar à seleção, visualizar e remover materiais sem uso. Materiais usados não podem ser removidos.

**Material Preview** fornece esfera, cubo, plano e modelo de teste. Ele e a viewport renderizam cor/textura difusa, opacidade e brilho especular disponível. Cor ambiente, mapas normal/especular e transformações UV são armazenados e persistidos, mas não são avaliados pelo renderer WPF atual. O preview apresenta esse limite explicitamente; não representa shaders avançados.

O **Texture Manager** mostra caminho, formato, dimensões, tamanho, status, materiais e objetos associados, com pesquisa, filtros por formato/status, ordenação por nome/tamanho, preview, relink, substituição individual ou de referências coincidentes e remoção de referência. Remover uma referência não apaga o arquivo. As miniaturas são decodificadas fora da UI thread, congeladas para uso WPF e mantidas em cache limitado. **Texture Preview** oferece zoom, pan, ajuste à janela, tamanho original e fundo quadriculado; o arquivo fonte é carregado somente para leitura.

**Texture Diagnostics** lista arquivos ausentes, arquivos vazios/erros de leitura, referências de difuso ausentes, conteúdos duplicados por SHA-256 e dimensões pequenas/grandes reconhecidas nos cabeçalhos PNG/BMP. Extensões ou formatos não reconhecidos não são declarados inválidos apenas por serem incomuns. O **UV Inspector** mantém o diagnóstico sem alterar UVs, desenha coordenadas após escala/offset/rotação configurados no material e carrega a textura fora da UI thread. Ele informa UV ausente/parcial, fora de 0–1 e possíveis overlaps.

O `.lfsproject` mantém o formato versionado atual; IDs de material e rotação UV foram acrescentados como campos opcionais, com defaults para projetos antigos. A duplicação mantém propriedades e referências, cria outro ID e não funde materiais automaticamente. Edições da biblioteca, atribuição de materiais e referências pelo Texture Manager usam o histórico global.

Limitações v0.8: a viewport não renderiza mapas normal/especular, cor ambiente nem transformações UV; esses valores são dados persistidos. O preview de material usa geometria de teste procedural, sem equivalência com shaders de jogo. A detecção de dimensões para avisos de tamanho cobre cabeçalhos PNG/BMP; dimensões de outros formatos ficam sem classificação quando não há leitura de cabeçalho confiável. Não há edição de pixels ou comparação destrutiva antes/depois; substituir aponta referências para um arquivo existente. A UI WPF não foi aberta para inspeção visual e nenhum veículo real foi usado nesta etapa.

Na validação v0.8, `dotnet restore .\LfsModCreator.slnx` concluiu, `dotnet build .\LfsModCreator.slnx` concluiu com 0 erros e `dotnet test .\LfsModCreator.slnx` aprovou 46 testes (0 falhas/ignorados). Restore/build/test mantiveram `NU1900` porque `api.nuget.org` não respondeu à consulta de vulnerabilidades. O runner avisou que `VSTEST_ARTIFACTS_DIRECTORY` não estava definido e usou diretório temporário privado; os testes concluíram normalmente.

## Update v0.9 — Vehicle Validation & LFS Preparation

O **Vehicle Validation Center** analisa o projeto em background, informa progresso e permite cancelar. O relatório agrupa resultados nas categorias Geometry, Materials, Textures, UV Mapping, Normals, Hierarchy, Transforms, LOD, Scene Organization e Project Assets. Cada item tem gravidade Error, Warning, Information ou Passed, código, mensagem, objeto/caminho relacionado e chave estável para ignorar avisos ou marcar resultados como resolvidos. A tela filtra por categoria, gravidade e texto, seleciona o objeto e abre ferramentas relacionadas. Relatórios podem ser exportados em HTML, JSON e TXT.

As verificações incluem meshes vazias, triângulos degenerados, vértices duplicados, componentes desconectados, normais ausentes/inválidas e orientação heurística, dimensões/posição fora dos limites configurados, materiais inválidos/sem uso/sem atribuição, propriedades inválidas e duplicatas de propriedades, referências de textura ausentes/inacessíveis, hash duplicado, formato sem perfil de decodificação e dimensões PNG/BMP, UV ausente/inválida/fora de 0–1/sobreposta e costuras potenciais, escalas/transforms/pivôs, hierarquia/IDs/coleções e estado dos assets externos. Diagnósticos não alteram geometria, UV ou arquivos de textura.

Perfis **General 3D Model**, **Vehicle Model** e **Custom Profile** permitem configurar unidades, eixo vertical, limites de posição/dimensão/escala e dimensões de textura. São limites genéricos editáveis: não correspondem a especificações oficiais do LFS. Avisos ignorados, estados resolvidos e checklist do **LFS Workflow Assistant** são salvos no `.lfsproject`; projetos anteriores que não contêm essas propriedades recebem defaults mantendo o formato versionado atual.

**Guided Fixes** seleciona o objeto e abre o Geometry Optimizer, UV Inspector, Material Library ou Texture Manager conforme a categoria. Recalcular normais e remover faces degeneradas mostram confirmação, não escrevem nos fontes e registram Undo/Redo. Outras alterações são realizadas nas ferramentas existentes e também usam o histórico global. O assistente explica o percurso geral: importar, revisar escala/orientação, organizar, verificar geometria/materiais/texturas/UVs/LODs, salvar e continuar no editor oficial.

Limitações e compatibilidade: a aplicação não publica mods, não implementa formato proprietário e não substitui o LFS Editor. Nenhuma regra proprietária do LFS ou compatibilidade de LOD foi comprovada. Níveis encontrados por nome são tratados como organização interna. Faces invertidas e costuras são heurísticas; overlaps podem ser intencionais. Dimensões do diagnóstico são lidas de cabeçalhos PNG/BMP; formatos não reconhecidos são reportados como sem perfil conhecido, nunca inválidos apenas pela extensão. Limites dimensionais são sugestões de perfil, não dimensões universais para veículos. Densidade de texel não é calculada por falta de uma convenção confiável de unidades/escala de textura. O histórico de relatórios não é armazenado; cada execução produz um relatório exportável. A interface não foi aberta para inspeção visual e nenhum veículo real foi testado.

Na validação v0.9, `dotnet restore .\LfsModCreator.slnx` concluiu, `dotnet build .\LfsModCreator.slnx` concluiu com 0 erros e 5 avisos `NU1900`, e `dotnet test .\LfsModCreator.slnx` aprovou 55 testes (0 falhas/ignorados). O acesso ao índice `api.nuget.org` falhou durante a consulta de vulnerabilidades. O runner reportou que `VSTEST_ARTIFACTS_DIRECTORY` não estava definido e usou diretório temporário privado; os testes concluíram normalmente.

## Update v1.0 RC — Estabilização e distribuição

Esta etapa estabiliza a versão 0.9 para uma Release Candidate. **Application Settings** reúne preferências gerais (pasta de projetos, unidades padrão, zoom da viewport e opções de abertura/inicialização), configurações de backup e acesso à pasta de logs. O perfil, eixo vertical e unidades de validação são ajustáveis na seção do projeto aberto. As preferências gerais ficam em `%LocalAppData%/LfsModCreator/application-settings.json`; as configurações de backup mantêm o armazenamento existente em `%LocalAppData%/LfsModCreator/settings.json`. A Start Page e o comando de novo projeto usam a pasta e as unidades padrão configuradas.

O log local fica em `%LocalAppData%/LfsModCreator/Logs`, com rotação limitada a cinco arquivos de 2 MB. Exceções globais e falhas tratadas nas operações de importação, validação, geometria e texturas são registradas; caminhos absolutos do perfil do usuário são redigidos. **Open Logs Folder** abre a pasta. O log auxilia diagnóstico local e não é enviado pela aplicação.

A gravação de `.lfsproject` valida referências estruturais da cena antes de substituir o arquivo. A abertura tenta o projeto principal e, se inválido, pode carregar um `.bak` válido, informando que a cópia de segurança foi usada. A importação de um modelo usa o fluxo comum de troca de projeto para encerrar ferramentas associadas à cena anterior. A leitura de OBJ agora percorre o arquivo em streaming e verifica extensão/existência antes de importar. O cancelamento de uma nova análise no Validation Center descarta o relatório anterior até uma análise ser concluída, evitando exportação acidental de resultados obsoletos.

O perfil de publicação `LfsModCreator.App/Properties/PublishProfiles/win-x64.pubxml` gera uma distribuição Windows x64 self-contained em `artifacts/publish/win-x64`. A distribuição publicada inclui os runtimes .NET 8 e Windows Desktop 8.0.34 e a biblioteca nativa `assimp.dll` x64, além dos arquivos gerenciados do aplicativo. O aplicativo foi compilado e publicado; o executável não foi iniciado em outra máquina nem inspecionado visualmente nesta etapa.

### Validação v1.0 RC

`dotnet restore .\\LfsModCreator.slnx` concluiu; `dotnet build .\\LfsModCreator.slnx` terminou com 0 erros e 2 avisos; `dotnet test .\\LfsModCreator.slnx` aprovou 59 testes (0 falhas/ignorados). O restore/build pode emitir `NU1900`: o NuGet não conseguiu consultar `https://api.nuget.org/v3/index.json` para avisos de vulnerabilidade em alguns passos. Portanto, a compilação aprovada não significa que a consulta de vulnerabilidades tenha sido concluída com sucesso. O restore registrou uma ocorrência e build e test registraram duas cada (durante restore e compilação); são mensagens da mesma indisponibilidade do índice, não vulnerabilidades confirmadas. A publicação self-contained exigiu acesso de rede aprovado para obter os runtime packs. O runner de testes também informou ausência de `VSTEST_ARTIFACTS_DIRECTORY` e usou um diretório temporário privado, sem afetar os resultados.

Os testes não abrem a UI WPF; nenhuma validação visual foi realizada. Também não foram executados testes manuais com veículo real, em máquina externa ou no LFS Editor. O aplicativo continua sendo uma ferramenta de preparação: não escreve formatos proprietários, não publica mods e não comprova compatibilidade com requisitos internos do Live for Speed. A rotação de logs é local e limitada; o histórico Undo/Redo continua não persistido, e importação de câmeras/luzes, animação, skinning e recursos PBR permanecem fora do escopo.
## Update v1.0.1 — OBJ Export, interface and safe shutdown

### Encerramento e logs

O log apresentado ao usuário continha uma `InvalidOperationException` do WPF: a janela não permite chamar `Close()` enquanto seu próprio evento de fechamento ainda está ativo. O caminho de encerramento da MainWindow chamava `Close()` diretamente a partir da continuação assíncrona de `OnClosing`. Agora a primeira solicitação é cancelada enquanto o app confirma salvar/descartar/cancelar; após a confirmação, timer e validação recebem cancelamento, o backup em andamento tem espera assíncrona limitada a dois segundos e o fechamento final é enfileirado para depois do evento atual. O processo não espera indefinidamente uma importação nativa não cancelável. O importador FBX mantém o `AssimpContext` dentro do ciclo `using`, liberando-o quando a importação retorna.

Os logs agora registram etapa de encerramento e `Exception.ToString()` (tipo, mensagem e stack trace), com os caminhos absolutos do perfil do usuário redigidos. Operações de importação, análise, backup e exportação que retornam após o início do fechamento não tentam atualizar a UI nem abrir mensagens em janelas fechadas. A causa foi identificada pela mensagem WPF registrada e pelo fluxo reentrante de fechamento; o registro anterior não continha stack trace. A reprodução de UI do encerramento ainda precisa ser confirmada manualmente.

### Exportação intermediária OBJ/MTL

Use **Project → Export Model**. A janela permite nome e pasta, cena completa ou seleção, filtro de visibilidade, MTL/materiais, cópia opcional de texturas e aplicação dos transforms na geometria. A cena interna já armazena triângulos; a opção de triangulação aparece desabilitada com essa explicação. A exportação escreve em staging temporário, verifica geometria e transforms finitos, protege contra sobrescrita sem confirmação na interface e não edita o `.lfsproject` nem os arquivos de origem. Cancelamento é verificado entre objetos e faces; a cópia de um arquivo de textura individual termina antes da próxima checagem.

São escritos vértices, UVs primários disponíveis, normais de vértice disponíveis, faces triangulares, nomes de meshes, atribuições e um MTL com cores difusa/ambiente/especular, opacidade, brilho e referências difusa/normal/especular. Texturas resolvidas podem ser copiadas para `<nome>_textures`; o MTL usa caminhos relativos e preserva o nome original quando não há colisão. Referências ausentes são omitidas do MTL e reportadas na conclusão. As coordenadas permanecem no eixo atual da cena; position/rotation/scale do objeto são baked quando a opção está marcada.

**FBX não é oferecido como saída.** O projeto possui importador FBX, mas nesta arquitetura não há exporter testado capaz de preservar hierarquia e transforms de forma comprovada. A importação de OBJ e FBX permanece disponível. OBJ/MTL também não preserva hierarquia de grupos, transformações UV configuradas no material, tangentes/canais UV adicionais, propriedades de material fora do MTL nem dados proprietários do LFS. A leitura de MTL agora reconhece referências `map_Bump`/`bump` e `map_Ks` como referências de normal e especular.

Testes automatizados exportam e reimportam OBJ, conferindo triângulos, UVs, normais, materiais, referências/copias de mapas, seleção/visibilidade, transforms, cancelamento e proteção contra sobrescrita. Esses testes usam uma cena sintética pequena; não constituem inspeção de um modelo completo em outra ferramenta.

### Navegação e identidade visual

Os menus principais estão agrupados em File, Project, Edit, Scene, Geometry, Materials, UV Mapping, Optimization, LOD, Validation, LFS, Settings e Help. Os painéis Scene Explorer, Viewport e Properties podem ser redimensionados pelos divisores. **LFS → Prepare and export vehicle** abre a ferramenta operacional; **LFS → Preparation guide** mantém o checklist explicativo e oferece um botão para abrir a ferramenta. **File → Export model...** abre o exportador OBJ/MTL existente.

`Themes/DarkTheme.xaml` centraliza cores da paleta escura e estilos padrão para controles WPF (botões, campos, menus, listas, árvores, combos, tabelas, abas, tooltips e afins), com contraste explícito para estados selecionado, hover e desabilitado. Controles que já possuem brushes locais mantêm seus valores. A aplicação não foi aberta para inspeção visual após a alteração; contraste de templates nativos de popup e consistência das janelas precisam de revisão manual em Windows.

### Validação v1.0.1

`dotnet restore .\LfsModCreator.slnx` concluiu com avisos `NU1900`; `dotnet build .\LfsModCreator.slnx` concluiu com 0 erros e 5 avisos, todos `NU1900`; `dotnet test .\LfsModCreator.slnx` aprovou 63 testes (0 falhas/ignorados). O NuGet não alcançou `api.nuget.org` para a consulta de vulnerabilidades; os avisos não são vulnerabilidades confirmadas e essa consulta não foi validada. O runner de testes usou um diretório temporário privado porque `VSTEST_ARTIFACTS_DIRECTORY` não estava definido.

Não foram realizados teste visual manual, sequência real de encerramento da janela, teste de exportação em outra ferramenta 3D, validação de veículo real ou abertura do OBJ no LFS Editor. A confirmação em ambiente Windows da janela sendo fechada enquanto backup, análise ou importação está em andamento permanece pendente. O formato `.lfsproject` segue separado do export OBJ; a exportação intermediária não implementa nem promete compatibilidade com formatos internos do Live for Speed.
## Update v1.0.2 — Idiomas e legibilidade dos controles

A preferência **Language** em **Settings → General** permite escolher Português, English, 日本語 e 简体中文. O idioma é persistido em `application-settings.json` e aplicado imediatamente, sem reiniciar. Projetos e configurações antigos que ainda não contêm essa propriedade recebem Português como idioma inicial. A tela inicial, menus principais, barra de ferramentas, configurações, exportação e Vehicle Validation Center têm vocabulário localizado; nomes de arquivos, objetos e materiais permanecem exatamente como foram criados. Termos técnicos e algumas mensagens detalhadas de ferramentas que ainda não têm tradução aparecem em inglês como fallback.

Os ComboBoxes agora usam um template escuro próprio, com contraste definido para valor selecionado e itens do popup, corrigindo os campos claros com texto branco vistos na janela de validação. Os filtros continuam mantendo seus valores internos em inglês para não alterar o comportamento. A janela principal limita seu tamanho à área de trabalho disponível e os campos do Validation Center foram organizados em linhas com rótulos para evitar sobreposição e cortes em resoluções menores.

Testes cobrem as traduções principais nos quatro idiomas, troca entre idiomas e persistência da preferência. `dotnet build .\LfsModCreator.slnx` concluiu com 0 erros e 4 avisos `NU1900`; `dotnet test .\LfsModCreator.slnx` aprovou 68 testes. `NU1900` permanece porque `api.nuget.org` não está acessível para consultar dados de vulnerabilidade. O runner ainda usa um diretório temporário privado quando `VSTEST_ARTIFACTS_DIRECTORY` está ausente.

A interface não foi aberta após essas mudanças. Os templates de popup e fontes para caracteres japoneses/chineses ainda precisam de confirmação visual no Windows; também não foi realizada tradução integral de todas as mensagens específicas e dinâmicas das ferramentas.

## LFS Preparation Package

O menu **LFS → Prepare vehicle for LFS** prepara um pacote intermediário, sem substituir a cena, o viewport, o Scene Explorer ou os demais projetos da solução. A ferramenta permite atribuir explicitamente objetos da cena a LOD1 (visual), LOD2 (sombra/distância) e LOD3 (física/colisão), escolher os eixos de origem e uma escala para metros, analisar geometria/UVs e exportar OBJ separado por papel LOD. A exportação mantém UVs nos OBJ, escreve triângulos e normais via exportador existente e copia texturas referenciadas sem alterar as originais.

O pacote pode conter `GEOMETRY`, `TEXTURES`, `SKINS`, `VALIDATION`, `REFERENCES`, `README_LFS_IMPORT.md` e `manifest.json`. A atribuição LOD e o Skin ID informado ficam no projeto `.lfsproject`; campos opcionais novos são ignorados por projetos antigos, mantendo o formato atual. Caminhos do LFS Editor e da pasta de preparação ficam nas preferências locais. A cópia do OBJ para `data/obj` é uma ação explícita, pede confirmação quando haverá substituição, e a abertura do editor não usa parâmetros de linha de comando.

Skin master PNG pode ser inspecionado e convertido a JPG quadrado 1024 ou 2048, preservando o PNG; quando houver alpha, a interface confirma a composição sobre branco antes de converter. O UV PNG gerado é apenas referência geométrica e não é template oficial. O relatório identifica texturas ausentes, duplicatas e informações de PNG; dimensões e alpha de JPG/DDS não são declarados verificados. A convenção de nome `_ALP` não foi confirmada pela investigação oficial e não é tratada como validação de compatibilidade.

O OBJ usa o fluxo intermediário documentado: geometria triangulada, coordenadas em metros e convenção LFS X-direita/Y-frente/Z-cima, com eixos de origem selecionáveis para não presumir orientação do modelo. A documentação consultada informa que o importador OBJ do LFS Editor não importa mapeamentos nem materiais. Configuração de materiais/mapeamentos, confirmação dos LODs dentro do editor, dados do veículo, emissão do Skin ID e publicação continuam manuais no LFS Editor e no site. O pacote do LFS Mod Creator **não é** o arquivo final publicado e não promete compatibilidade completa sem validação no editor oficial.

## Correção da exportação de texturas

O pacote intermediário coloca OBJ por função LOD em `GEOMETRY/<LOD>/`, os MTLs correspondentes em `MATERIALS/`, todas as imagens referenciadas por materiais exportados em `TEXTURES/`, e relatórios em `VALIDATION/`. Os OBJ apontam a seus MTLs usando caminho relativo e os MTLs apontam para `../TEXTURES/<arquivo>`. São coletados mapas difusos, normais e especulares existentes; duplicatas idênticas são guardadas uma vez, sem alterar os originais. O campo `ResolvedTexturePath` serve de fallback quando a referência difusa gravada no material não resolve. Arquivos selecionados manualmente como texturas adicionais também entram no pacote.

Referências ausentes geram achados `TEXTURE_MISSING` com material, objeto, referência e caminho pesquisado; a confirmação informa que o pacote está incompleto. A reimportação OBJ resolve caminhos de textura difusa, normal e especular no pacote. O MTL facilita o transporte e a referência das imagens; ele não faz o LFS Editor importar automaticamente materiais ou mapeamentos.

A ferramenta operacional de preparação inclui MTLs e mapas referenciados para manter o pacote portátil. **EXPORT MODEL** gera os OBJ selecionados e os recursos correspondentes; referências ausentes são sinalizadas como pendências. O comando de exportação comum também está disponível em **File → Export model...**.

## Update v1.0.2 — Compatibility analysis and submission archive checks

Após importar OBJ ou FBX, o aplicativo abre uma análise de compatibilidade em segundo plano, baseada no `VehicleValidator` existente. **LFS → Compatibility analysis** permite executá-la novamente. Edições registradas no histórico e mudanças nas configurações de preparação marcam o relatório como desatualizado. O perfil salvo no `.lfsproject` diferencia **WIP / Test** de **Complete Mod** e exige as atribuições de LOD correspondentes observáveis nesta ferramenta.

O relatório classifica resultados como verde, amarelo, vermelho ou cinza, mostra recomendações e permite selecionar o objeto associado. Cada achado identifica se deriva de uma regra documentada, uma checagem técnica, uma heurística configurável ou uma etapa que ainda depende do editor oficial. Coordenadas, escalas e triângulos são analisados com os limites da validação configurada; limites heurísticos não são apresentados como especificações oficiais. OBJ/MTL não prova que o importador do LFS aplicará materiais ou mapeamentos. Nenhum resultado significa “approved by LFS” ou garante aceitação/publicação.

**LFS → Verify file for LFS submission** verifica, antes do envio manual, existência, extensão, nome exato `<mod name>.7z`, limite de tamanho configurável (padrão 20.000.000 bytes), assinatura 7z e confirmação declarada de origem pelo usuário. Não há uma biblioteca ou verificador independente de integridade incluído: a integridade dos dados comprimidos fica explicitamente não verificada. O app não usa executáveis da instalação do LFS Editor. A confirmação de origem não é prova criptográfica, e passar nas verificações observáveis não garante aprovação do site. A criação do arquivo final e as etapas no editor/site continuam manuais.

## LFS Mod Creator v1.0 Standalone — preparação Windows x64

O programa usa .NET 8 WPF e inclui no pacote publicado o runtime self-contained e as bibliotecas gerenciadas/nativas exigidas pelos importadores (incluindo AssimpNetter e `assimp.dll`). A configuração do LFS Editor é opcional; por padrão não há caminho predefinido. Importação, edição, validação, exportação OBJ/MTL/texturas e geração do ZIP de preparação não consultam a instalação do editor. Os botões para abrir o editor ou copiar o pacote para `data/obj` só funcionam depois que o usuário configurar uma instalação existente.

Para reproduzir a publicação Windows x64 em um computador com .NET SDK 8 e acesso às dependências NuGet:

```powershell
dotnet publish .\LfsModCreator.App\LfsModCreator.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:PublishTrimmed=false -p:DebugSymbols=false -p:DebugType=None -o .\Release\LfsModCreator
```

A pasta pronta desta execução fica em `Release/LfsModCreator/` e inclui `LfsModCreator.App.exe`, runtime .NET, assemblies WPF, AssimpNetter e `assimp.dll`. Não contém `LFS_EDITOR`, `.lfsproject` do usuário nem código-fonte/testes. Execute o `.exe` em Windows x64; não é necessário instalar o LFS Editor nem o runtime .NET separadamente. A publicação foi produzida e seus arquivos/dependências foram inspecionados, mas não foi aberta em uma segunda máquina nem validada visualmente nesta execução. O aviso NU1900 ao restaurar dependências ocorre porque o feed de vulnerabilidades `api.nuget.org` não respondeu.

O botão **Export preparation ZIP** compacta a pasta `LFS_Preparation` para transporte. Esse ZIP contém OBJ/MTL, texturas, manifesto e relatórios quando existentes; não é arquivo `.7z` de publicação. A preparação de skins permite pré-visualizar o PNG e o JPG, escolher qualidade JPEG e confirmar composição da transparência; o PNG mestre é mantido.

O modelo atual representa explicitamente texturas difusa, normal e especular. Outras propriedades `map_*` encontradas em MTL são preservadas e seus mapas coletados quando a referência está disponível. Tipos de mapas ainda não representados pelo importador ou vindos de formatos com slots desconhecidos não podem ser inferidos; não são inventados. Materiais e mapeamentos continuam exigindo configuração manual no fluxo oficial do LFS Editor, que permanece necessário para criar o arquivo de veículo a publicar.

## Licença e contribuições

O LFS Mod Creator é distribuído sob a licença MIT. Consulte [LICENSE](LICENSE) para os termos completos. As contribuições são bem-vindas por pull request no repositório oficial, depois de confirmado o destino GitHub do projeto.

Para mudanças, mantenha os quatro projetos da solução, execute `dotnet restore .\LfsModCreator.slnx`, `dotnet build .\LfsModCreator.slnx` e `dotnet test .\LfsModCreator.slnx`. Não inclua pastas de build, dados de projetos pessoais nem a instalação do LFS Editor no controle de versão.

## Comunidade

Participe do Discord oficial do LFS Mod Creator: https://discord.gg/syhKa7UuxG

# Video Downloader Studio — guia da biblioteca (Windows)
Projeto derivado do N_m3u8DL_RE_GUI (MIT; LICENSE original preservada).
Este guia descreve principalmente o WPF. Para a interface Avalonia, consulte [LINUX.md](LINUX.md); alguns botões e modos de seleção diferem. A solução Windows usa C# / .NET 10 / WPF e os motores externos N_m3u8DL-RE, FFmpeg e yt-dlp (YouTube e outros sites), instalados pelo botão **Instalar dependências** ou conforme [PORTABLE.md](PORTABLE.md). Não contorna controles de acesso nem usa chaves DRM. Cookies e cabeçalhos só são usados quando vêm da sua própria sessão, pela captura do navegador ou pela extensão, e nunca vão para as listas exportadas. Use somente links autorizados e em dispositivos nos quais a execução é permitida.

## Compilar e abrir
Na raiz do repositório:
```powershell
dotnet build CourseDownloader.sln
dotnet run --project src/CourseDownloader.Desktop
dotnet run --project tests/CourseDownloader.SmokeTests
```
O executável fica em src/CourseDownloader.Desktop/bin/Debug/net10.0-windows/CourseDownloaderStudio.exe. Configure os motores externos conforme [PORTABLE.md](PORTABLE.md).

## Capturar vídeos pelo navegador
Botão **Capturar vídeos pelo navegador** (Biblioteca, Windows e Linux). Cole o endereço da página do curso (a que mostra os módulos, por exemplo `.../jornada/<curso>/conteudos`) ou de uma aula e clique em **Capturar**:

1. Com **Usar o Chrome ou o Edge já aberto, com o meu login** marcado (padrão), o Studio procura um dos dois aberto com a depuração remota ativada e captura na aba do curso que já estiver aberta, com a sua sessão. Sem ela, usa outra aba da mesma plataforma; sem nenhuma, abre uma aba nova. O navegador pede sua permissão a cada captura: clique em **Allow**. Para ativar, uma vez em cada navegador (Chrome 144 ou mais novo), abra `chrome://inspect/#remote-debugging` (ou `edge://inspect/#remote-debugging`) e marque **Allow remote debugging for this browser instance**. No fim, ou ao clicar em **Parar**, a sua aba volta para a página em que estava; se a captura abriu uma aba nova, só ela fecha. Não use essa aba durante a captura. O Studio captura três aulas ao mesmo tempo: além dessa, abre duas abas em segundo plano, que fecham sozinhas, e não baixa os vídeos nessa etapa. Detalhes e cuidados em [Course Scraper](../tools/course-scraper/README.md#usar-o-navegador-já-aberto-e-logado).
   Se não encontrar um navegador assim, ou se você negar, o Studio abre uma janela com um perfil próprio, que fica em `~/.video-downloader-scraper/perfil` para Chrome e `perfil-<navegador>` para os demais (`%USERPROFILE%\.video-downloader-scraper` no Windows). Na primeira vez, faça login; a captura volta para o endereço do curso e começa sozinha (espera até 15 min). Nas próximas vezes o login já está salvo.
2. O capturador lê a lista de aulas da tela (título, duração e módulo), abre as seções recolhidas e, quando o curso é dividido em várias páginas (ex.: os níveis de uma jornada da Rocketseat), segue o link "Próximo conteúdo - módulo" até a última, sem sair do curso. A numeração é contínua (001, 002...) e cada página (nível) é um módulo. Depois clica aula por aula e registra pela rede, inclusive dentro do iframe do player (ex.: Bunny `iframe.mediadelivery.net`), o vídeo de cada aula com o `Referer` do player: playlist HLS/DASH, arquivo de vídeo aberto direto na página ou player incorporado (YouTube, Vimeo e outros). Vídeo protegido por DRM fica sem link, com o motivo no registro. Aula bloqueada ("Desbloquear agora") fica sem link.
3. Ele monta o JSON do Studio num arquivo temporário; o Studio importa as aulas na tabela, prontas para baixar, e apaga o arquivo (ele tem cookies e links com token).
4. Depois que as aulas entram na tabela, o Studio salva sozinho `<Nome do curso>.json` na pasta do curso (a mesma dos vídeos) e mostra o caminho no resumo. É a mesma lista do **Exportar JSON**: sem cookies nem cabeçalhos, mas com os links das aulas, então não compartilhe. Sem o `Referer`, um player que o exige pode recusar os links se você importar esse arquivo depois; nesse caso, capture de novo. Capturar o mesmo curso outra vez atualiza o arquivo; se já houver outro arquivo com esse nome, ele é mantido e o novo ganha ` (2)`. Se não der para gravar, as aulas continuam na tabela e o resumo mostra o motivo.

**Parar no meio:** ao clicar em **Parar**, a janela continua aberta e mostra **Adicionar N vídeos à tabela**, com os vídeos que já tinham link. Clique para levá-los à tabela, ou em **Fechar** para descartar. Se a tabela já tiver vídeos, o Studio pergunta se você quer adicionar ao fim (sem repetir links) ou substituir. Um JSON do mesmo curso com mais vídeos, já salvo na pasta, é mantido. Dois títulos que ficaram com o mesmo vídeo não entram, porque essa conferência só acontece no fim da captura. **Capturar de novo** recomeça o curso desde o início.

A **Pasta de destino** e a opção **Pasta escolhida já é a pasta do curso** também aparecem na janela de captura, com os valores da Biblioteca. Se você mudar ali, a Biblioteca passa a usar a nova pasta quando as aulas entrarem na tabela; se a captura for cancelada ou descartada, nada muda.

O módulo de cada aula vem sempre, na coluna **Módulo do vídeo** e no JSON do curso (campo `modulo`), quando a plataforma mostra a divisão. Na hora de baixar você escolhe na Biblioteca: por padrão as aulas ficam soltas na pasta do curso; marque **Separar os downloads em subpastas por módulo** para ter uma pasta por módulo. Mudar essa opção não move nem baixa de novo o que já existe. Em **MP4 único por módulo**, os vídeos unidos ficam soltos em `.compilados`, um por módulo e com o nome dele.

Para um curso já baixado sem módulos, deixe as aulas na tabela, abra **Capturar vídeos pelo navegador**, cole o endereço da página do curso e marque **Só buscar os módulos dos vídeos que já estão na tabela**. O Studio só lê a lista do site, preenche os módulos e atualiza o JSON da pasta, sem capturar links nem baixar. O mesmo atalho aparece como **Buscar no site do curso** quando você pede um MP4 por módulo e a lista não tem módulos.

A pasta do curso segue a opção **Pasta escolhida já é a pasta do curso**. Os links expiram em algumas horas: baixe logo depois de capturar (o resumo mostra o horário).

Requisitos: Node.js 20 ou mais novo (https://nodejs.org). No Linux/macOS, o Studio reconhece instalações do NVM mesmo quando aberto pelo menu: usa primeiro o Node compatível do PATH ativo; se necessário procura em `NVM_BIN`, `NVM_DIR`, `~/.nvm` e no diretório XDG, em ordem de versão dentro de cada instalação. Não reinstala o Node nem executa os arquivos de inicialização do shell. Chrome, Edge, Opera, Brave, Vivaldi e Chromium precisam do navegador nativo instalado. Firefox baixa a versão própria do Playwright na primeira captura, usando perfil separado (dependências nativas do sistema podem ser necessárias). O Firefox do Playwright não reutiliza a sessão do Firefox instalado: faça login uma vez no perfil próprio do Studio, preservado entre capturas. Não é necessário instalar extensão para usar o botão **Capturar**. A opção de sessão aberta vale apenas para Chrome e Edge. O Studio não embute o capturador: na primeira captura baixa os arquivos de `tools/course-scraper` da tag desta versão no GitHub (ou da `main`, em builds de desenvolvimento) para a pasta local do Studio (`CourseDownloaderStudio/course-scraper`) e o `playwright-core` (Apache-2.0, sem navegador) do registro do npm, conferindo o SHA-512 do `package-lock.json`. O npm não é necessário. Para testes, `COURSE_STUDIO_SCRAPER_DIR` aponta uma pasta local com o capturador e `COURSE_STUDIO_SCRAPER_REF` escolhe a tag ou branch.

Use somente em cursos que você tem direito de acessar. Conteúdo com DRM não é baixável.

## Detectar vídeos de uma página
Botão **Detectar vídeos de uma página** (Biblioteca, Windows e Linux). Serve para qualquer página com vídeo, mesmo sem lista de aulas, e não precisa da extensão do navegador. Usa o mesmo navegador da captura de cursos e também precisa do Node.js.

1. Cole o endereço e clique em **Abrir página**. Valem as mesmas opções da captura: navegador e **Usar o Chrome ou o Edge já aberto, com o meu login**.
2. Reproduza o vídeo no navegador. Ele aparece na lista com qualidades, duração, formato e site. Você pode passar por várias páginas antes de escolher.
3. Marque os vídeos, escolha a **Qualidade** e clique em **Adicionar à tabela**. Eles entram no fim da tabela da Biblioteca, prontos para baixar, com o `Referer` do player. Links que já estão na tabela não entram de novo.

**Captura** escolhe quem dá o play:
- **Manual** (padrão): você abre as páginas e reproduz, como nos passos acima.
- **Automática**: o Studio abre as aulas da página uma por uma, em até três abas, como em **Capturar vídeos pelo navegador**. Os vídeos entram na lista já marcados, com o módulo. Você pode clicar em **Adicionar à tabela** antes do fim; isso encerra a leitura. Precisa de uma página com lista de aulas.

**Quando o site para de entregar os vídeos** (a página mostra "Não foi possível carregar o vídeo", limita os acessos ou pede login de novo), a detecção automática não passa adiante deixando vídeos para trás. Ela entra em pausa, mostra um aviso com o motivo e a hora da próxima tentativa (2, 5 e 15 minutos, ou o tempo que o site pedir) e continua do mesmo vídeo, com uma aba só e mais devagar. **Tentar agora** encerra a espera. Se o site continuar recusando, ou se for preciso entrar de novo, a detecção é interrompida com a lista guardada.

**Continuar de onde parou** aparece depois de parar, de uma interrupção ou quando algum vídeo ficou sem link. O Studio lê só os que faltam e mantém a lista, as marcações e os módulos. Vale enquanto a janela estiver aberta; **Detectar de novo** recomeça do início.

**Módulo**: a coluna vem preenchida quando a página mostra a lista de aulas dividida em módulos, na captura manual ou automática, em qualquer plataforma. O Studio abre os módulos recolhidos e reconhece o título que se repete antes de cada grupo de aulas. Se a página não mostrar essa divisão, a coluna fica vazia e a janela avisa. Você também pode escrever em cada linha, ou digitar o nome no campo **Módulo** e clicar em **Aplicar aos marcados**. Com **Numerar os módulos** ligado, eles entram como "01 - ", "02 - " e continuam a numeração da tabela. Para baixar em subpastas, marque a opção na Biblioteca.

**Marcar todos** marca ou desmarca a lista inteira. **Remover marcados** tira da lista os vídeos marcados, e o **✕** da linha tira só aquele. O que você remove não volta enquanto a página estiver aberta; nada é apagado do computador nem da tabela.

Com a qualidade limitada (por exemplo, 720p), entra a maior que não passe dela. Se o site entrega áudio e vídeo separados, o vídeo entra na melhor qualidade e o Studio avisa. Vídeos ao vivo entram como gravação: use **Parar e salvar** no download. Vídeo com DRM aparece com o aviso e não pode ser marcado. Para o YouTube, prefira colar o link na aba **YouTube e sites**.

## Montar o JSON com vídeos já baixados
Botão **Montar JSON com vídeos baixados** (Biblioteca, Windows e Linux), para quando os MP4 já estão na pasta, mas sem a lista do curso, ou quando as aulas estão bloqueadas na plataforma:

1. Escolha na Biblioteca a pasta onde estão os vídeos e clique no botão. Se a pasta de destino foi renomeada ou movida, o Studio avisa e já abre a escolha da pasta nova; a tabela continua, com links e módulos, quando os vídeos são os mesmos. **Carregar vídeos da pasta** faz o mesmo.
2. Cole o endereço da página do curso (a que mostra os módulos e as aulas), de uma trilha ou de um catálogo, em qualquer plataforma. Em catálogos com vários cursos, escreva em **Filtrar catálogo (opcional)** uma parte do nome. Depois clique em **Ler nomes do site**. O Studio lê só nomes e durações: não abre aula bloqueada nem baixa vídeo. A última leitura fica guardada.
3. Marque as trilhas ou os módulos. A ordem em que você marca é a sequência do curso; **Subir** e **Descer** mudam essa ordem. **Marcar todos** marca, na ordem do site, tudo o que tem vídeo na pasta.
   Se a plataforma só mostra a lista para quem entrou, faça login na janela que abre ou marque **Usar o meu Chrome ou Edge já aberto**.
4. Confira o arquivo de cada aula. O Studio compara o título e a duração. Quando há dúvida, a aula pede que você escolha o arquivo, e **Montar JSON** só libera depois disso. Aula sem arquivo na pasta fica de fora. Em **Situação do arquivo**, acima da lista, escolha ver todas as aulas, só as em dúvida, só as sem arquivo ou só as com arquivo; cada opção mostra a quantidade. Esse filtro só muda o que aparece, não o JSON.
5. **Montar JSON** preenche a tabela, com cada trilha como módulo, e salva `<Nome da lista>.json` na própria pasta. Os vídeos não são movidos nem renomeados.

Para unir tudo, escolha **MP4 único do curso** (um arquivo só, na sequência das trilhas) ou **MP4 único por módulo** (um por trilha). O JSON guarda em `arquivo` o caminho de cada vídeo em relação à pasta dele: ao importar esse JSON depois, deixe-o junto dos vídeos.

## Importar
TXT UTF-8 (um link por linha, nomes opcionais):
```text
Introdução e Abertura | https://example.com/a.m3u8
Introdução ao FastAPI | https://example.com/b.m3u8
```
O formato original título,URL também é aceito. URLs sem título recebem Vídeo 001 etc. Edite diretamente a tabela.
CSV com cabeçalho ordem,titulo,url (e, se quiser, modulo) e campos entre aspas se contiverem vírgulas.
JSON: {"curso":"FastAPI","modulo":"Fundamentos","aulas":[{"ordem":1,"titulo":"Introdução","url":"https://example.com/a.m3u8"}]}.
Cada aula também pode trazer o próprio `modulo`. O módulo organiza a tabela; ele só vira subpasta se você marcar **Separar os downloads em subpastas por módulo**.

Os links devem ser HTTP(S). São aceitos HLS (.m3u8), DASH (.mpd), arquivos diretos de vídeo e áudio, vídeos do YouTube e páginas de outros sites suportados pelo yt-dlp. Sem extensão conhecida, o Studio identifica o tipo pelo conteúdo ao baixar. Parâmetros de consulta são preservados.

**Remover links repetidos ao importar** vem ligado: mantém a primeira ocorrência de cada link e renumera as aulas. No Windows, também dá para arrastar o arquivo TXT, CSV ou JSON do Explorador para a janela.

Links podem ser sensíveis ou expirar. Não versione arquivos reais com URLs.

## Download
1. Importe o arquivo ou copie as linhas e clique em Colar links e títulos.
2. Edite curso, módulo, ordem, título e destino.
3. Confirme autorização. Escolha 1 download para execução estritamente sequencial; 2 ou mais permitem paralelismo.
4. Clique em Baixar / tentar novamente. Os nomes são prefixados por 001, 002 etc. Arquivos concluídos são ignorados na próxima execução por caminho; confira os títulos antes de reexecutar.
5. Cancelar encerra os processos iniciados pela aplicação. Arquivos parciais permanecem em .incompletos. Retomar fragmentos depende do motor; não há garantia de retomada.
6. Exportar JSON grava a lista para futuras sessões.

## JavaScript opcional
scripts/exportar-titulos.js coleta apenas títulos visíveis por seletor CSS informado pelo usuário e associa links de download autorizados fornecidos manualmente, na mesma ordem. Execute somente se permitido pela política local. Não captura automaticamente tráfego ou links protegidos. O arquivo curso.json resultante pode ser importado na interface.

## Limitações
Do projeto original resta somente o leitor de listas BatchInputParser; o restante continua no histórico do Git. O histórico de URLs e a fila de uploads são persistidos localmente. A extensão própria e a integração com YouTube estão disponíveis; consulte [o guia da extensão](BROWSER-EXTENSION.md) e [o guia YouTube](YOUTUBE-INTEGRATION.md). A telemetria de downloads depende dos dados do motor e não garante progresso exato por fragmento. Arquivos existentes são identificados pelo caminho, não pelo hash. O N_m3u8DL-RE, o FFmpeg e o yt-dlp possuem suas próprias licenças; confira-as antes de redistribuir. Não publique materiais de terceiros sem autorização.

## Aparência
Use o switch arredondado de tema no cabeçalho (lua e indicador roxo no modo escuro; sol e indicador cinza no modo claro) para alternar sem reiniciar. O texto indica o tema de destino: Tema claro no modo escuro e Tema escuro no modo claro. A preferência fica em %LOCALAPPDATA%\CourseDownloaderStudio\theme.txt; a instalação começa no tema claro. A interface usa o tema Fluent do WPF e recursos dinâmicos para a paleta do aplicativo. Os diálogos nativos seguem o comportamento do Windows.

## Fila dinâmica de downloads
No Windows, o seletor aceita qualquer número inteiro positivo ou Ilimitado. No Linux, oferece 1, 2, 3, 4, 6, 8, 16, Ilimitado e Personalizado (inteiro positivo). O padrão é 2; acima de 8 e no modo ilimitado há confirmação de risco. A fila libera uma vaga assim que uma aula termina; os nomes numerados preservam a ordem original. Cada aula HLS usa até 16 conexões com 1 ou 2 downloads simultâneos, e menos conforme o número sobe (mínimo 4, cerca de 32 no total por janela); se o servidor recusar tantas conexões no meio da aula, o Studio continua com 4 a partir do que já baixou. O limite opcional em Mbps é por download HLS, não global. As novas tentativas são configuráveis de 0 a 3, com espera crescente.
Selecione uma aula e use Pausar download ou Retomar download. Pausar encerra o processo daquela aula e conserva os fragmentos existentes; retomar reinicia o motor e o reaproveitamento dos fragmentos depende dele. Cancelar encerra a fila inteira. A telemetria usa a saída do motor: quando não houver dados, mostra um traço; a estimativa agregada considera apenas downloads ativos e não a fila inteira. O progresso individual pode refletir a faixa de áudio ou vídeo atualmente reportada, não uma estimativa exata de todo o arquivo. O modo ilimitado não remove cotas ou limites do servidor, da rede, do sistema ou do dispositivo.

## Pausa do YouTube

Muitos pedidos seguidos fazem o YouTube recusar a rede inteira por um tempo, com o pedido de confirmar que não é um robô. Para evitar isso, os vídeos do YouTube começam com 6 segundos de intervalo, somando todas as janelas. Se a recusa acontecer, as aulas mostram **Pausado até HH:mm** e a fila continua sozinha depois de 15, 30 e 60 minutos, testando um vídeo por vez. Se o YouTube recusar depois das três esperas, os vídeos que faltam falham com o motivo; clique em Baixar mais tarde para baixar só eles. O Studio não usa cookies nem a sua conta nesses downloads.

## Várias pastas ao mesmo tempo

Clique em **Nova janela**, no cabeçalho, para baixar outro curso em outra pasta enquanto a janela atual continua baixando. Cada janela tem lista, pasta de destino, fila, pausa e cancelamento próprios, e o título mostra a pasta escolhida. O limite de downloads simultâneos vale para cada janela: duas janelas com limite 2 baixam até 4 aulas ao mesmo tempo.

A nova janela começa vazia. Se a janela de origem usa a própria pasta do curso, a nova sugere a pasta acima dela; escolha outra em Procurar. O Studio recusa iniciar um download, união ou renomeação numa pasta que outra janela está usando. Fechar a principal fecha as extras; se alguma ainda estiver baixando, capturando ou enviando, o Studio avisa e mantém tudo aberto.

Cada janela também tem:

- **Captura de curso própria.** Duas janelas capturam ao mesmo tempo. Com o Chrome ou o Edge já aberto, a segunda captura usa outra aba do curso dela ou abre uma janela nova do navegador, com o mesmo login; nunca a aba da primeira. Sem o navegador já aberto, a segunda usa um perfil separado: se a plataforma pedir login, entre uma vez nele.
- **YouTube Studio próprio**, com as mesmas contas salvas e uma fila de envio por janela. A fila da janela 2 volta quando você abrir a janela 2 de novo. O mesmo arquivo não é enviado por duas janelas na mesma sessão.

As atualizações e as dependências valem para o Studio inteiro: o botão Atualizações de uma janela extra abre as Configurações da principal. A pasta lembrada para a próxima abertura também é a da principal.

## Versão portátil
Consulte [PORTABLE.md](PORTABLE.md) para baixar o executável Windows x64 das releases.


## Importação e títulos em lote
Preencha Nome do curso e Módulo antes de importar. TXT, CSV e JSON preservam os valores não vazios já digitados; campos vazios recebem metadados do JSON ou, para o curso, o nome do arquivo como fallback. Colar links também preserva os campos. Para trocar de curso, limpe ou edite os campos antes de importar. Uma importação inválida não substitui a lista atual.
O TXT aceita uma URL HTTP(S) por linha ou Título | URL. Não cole uma lista apenas de títulos na importação de links. URLs de playlist precisam ser completas; a validação aceita espaços externos e aspas envolvendo a URL, sem modificar a query string.
Após importar links autorizados na ordem original, clique em Aplicar títulos em lote, cole um título por linha e confira a prévia. A quantidade deve ser exatamente a mesma e o pareamento usa a coluna Ordem, não a ordenação visual da tabela. Durações no fim da linha (HH:MM:SS) são removidas. Se já baixou os MP4 com nomes genéricos, marque Renomear também os MP4 existentes, confira o destino e confirme. Só são renomeados arquivos correspondentes aos nomes antigos, sem sobrescrever destinos existentes. Sem marcar, apenas a lista muda.


## Destino, arquivos existentes e módulos individuais
Cole ou digite um caminho absoluto no campo Pasta de destino, ou clique em Procurar... para abrir o seletor de pastas do Windows. Por padrão, a aplicação cria a subpasta do curso; se selecionar uma pasta que já representa o curso, marque Pasta escolhida já é a pasta do curso. O campo Módulo (opcional) é o módulo padrão: a coluna Módulo do vídeo, quando preenchida, tem prioridade. O módulo só vira subpasta com Separar os downloads em subpastas por módulo marcado.
A verificação ocorre ao selecionar a pasta, sair dos campos de destino/curso/módulo, editar uma aula, importar e antes de baixar. O botão **Verificar existentes** atualiza a situação sob demanda. A contagem de MP4 considera a pasta escolhida e as pastas previstas do curso/módulos, sem busca recursiva indiscriminada. Ao baixar, o Studio busca só os vídeos que faltam e ignora, sem perguntar, os que já estão na pasta do curso: arquivo com o nome esperado, arquivo que o próprio Studio baixou do mesmo link (mesmo com outro número, outro nome ou em outra subpasta) ou, sem link guardado, arquivo único com o mesmo título na pasta da aula. Títulos curtos ou genéricos, como "Introdução" e "Aula 003", não bastam sem o link. No YouTube, um arquivo baixado de outro link não conta, mesmo com o título igual. Isso não comprova a integridade do vídeo. Ter só o mesmo número não conta: o vídeo é baixado. Se o arquivo de mesmo número for mesmo a aula, com outro título, use Associar por ordem antes de baixar e confirme a lista. O resumo do fim da fila diz quantos foram ignorados. Arquivos vazios não são considerados completos e não são sobrescritos.
Distribuir módulos permite definir prefixo, número inicial e quantidade de aulas por módulo. Com 1 aula por módulo, sete vídeos formam sete módulos. Em Dividir pelo número de módulos, informe quantos módulos o curso tem: o Studio divide todos os vídeos entre eles, em ordem, e a sobra vai um a um para os primeiros (161 vídeos em 24 módulos dão 17 módulos com 7 e 7 com 6). Também é possível escolher à mão quais aulas formam cada módulo ou editar o módulo diretamente na tabela. A numeração das aulas permanece global e o JSON exportado preserva os módulos individuais. CSV aceita opcionalmente o cabeçalho ordem,titulo,url,modulo. A opção Mover também os MP4 existentes reorganiza arquivos de nome exato a partir dos destinos anteriores, após confirmação e sem sobrescrever. Sem a opção, só a lista muda. Aplicar títulos em lote também respeita o módulo de cada aula.


## Organizar vídeos locais sem importar links
A pasta de destino e o modo direto são restaurados do arquivo library-destination.json em %LOCALAPPDATA%/CourseDownloaderStudio, fora da instalação. Ao selecionar ou colar uma pasta com MP4 e sair do campo (ou pressionar Enter), se a tabela estiver vazia os vídeos são carregados automaticamente. Verificar existentes também carrega uma tabela vazia. Para trocar a lista atual, use Carregar vídeos da pasta e confirme. Nenhum arquivo é excluído. Curso dividido em subpastas: escolha a pasta raiz. Se só há vídeos nas subpastas, o Studio mostra quantos achou em cada uma e pergunta se deve carregar tudo; Carregar vídeos da pasta faz o mesmo a qualquer momento. A primeira subpasta vira o módulo da aula, e pastas dentro dela também são lidas. Montar JSON com vídeos baixados usa a mesma busca e, quando há títulos repetidos, prefere o arquivo da subpasta com o nome do módulo. São ignorados arquivos vazios e pastas ocultas/de incompletos. Se os nomes têm prefixos numéricos únicos no curso inteiro, a ordem original é preservada; se a numeração recomeça em cada subpasta, vale a ordem das subpastas (Modulo 2 antes de Modulo 10) e, dentro delas, a dos arquivos, com números únicos na tabela. Confira a ordem antes de aplicar títulos.
As linhas locais sem histórico correspondente têm URL vazia, situação Já existe (local) e progresso 100% se o arquivo permanece acessível. Aplicar títulos em lote e Distribuir módulos funcionam sem URL. Marque a opção de renomear/mover arquivos e confirme para efetivar as alterações; sem marcar, apenas a tabela muda. O caminho real de origem permanece associado à linha mesmo quando o título ou módulo muda. Não há novo download em listas exclusivamente locais. A exportação de lista de downloads JSON continua exigindo as URLs originais. Para mudar de pasta, recarregue a lista; arquivos fora do destino escolhido não são movimentados.


## Colagem com prévia e interface compacta
Colar links e títulos abre uma janela de edição e validação; a área de transferência é carregada se disponível. Uma aula por linha: Título | URL, URL | Título ou apenas URL. O botão Importar TXT carrega um arquivo no editor, antes de confirmar a lista. O TXT usa os mesmos formatos. Use o separador | e não altere parâmetros da URL. Os títulos entram na prévia e no nome numerado do MP4. Aplicar títulos em lote recebe somente os títulos, um por linha, na ordem das aulas; para arquivos locais, marque a renomeação e confirme.
A janela principal inicia maximizada, com configurações compactas e opções avançadas recolhidas. Expandir tabela recolhe as configurações, deixando mais altura para a biblioteca; Restaurar configurações reabre o painel. Mostrar URL e telemetria alterna as colunas de URL, velocidade e tempo restante, que também aparecem ao começar um download. Em HLS, a velocidade vem do N_m3u8DL-RE (0.5.1 ou 0.6.0) e soma vídeo e áudio separados. Em links diretos ela é estimada pela taxa de bits da origem e pelo ritmo de leitura do FFmpeg; em DASH pode aparecer só a porcentagem. A tabela prioriza título e módulo, tem linhas compactas e virtualização. A tabela possui rolagem própria e a opção Acompanhar vídeo ativo, que rola até a próxima aula iniciada e pode ser desativada.


## Seleção múltipla e histórico de URLs
O download exige um link válido em cada aula, mas títulos, módulos e verificação de arquivos usam apenas a validação de ordem e títulos. Para editar a lista inteira, deixe Editar só seleção desmarcado. Para editar um subconjunto, selecione células ou linhas usando Ctrl/Shift, ou Selecionar todos, marque Editar só seleção e abra Aplicar títulos em lote ou Distribuir módulos. A sequência de títulos segue a ordem numérica das aulas selecionadas. Remover selecionados apenas retira linhas da tabela, sem apagar vídeos. **Limpar tabela** esvazia a tabela inteira depois de baixar tudo, como limpar um cache: pede confirmação, fica bloqueado enquanto houver download em andamento e não apaga nenhum vídeo baixado nem arquivo. A tabela continua vazia até você usar Carregar vídeos da pasta (Linux: Carregar MP4 da pasta) ou importar outra lista; ao reabrir o app, os MP4 da pasta de destino voltam a ser listados.
Depois de um download realmente concluído, o Studio grava sua URL original em %LOCALAPPDATA%/CourseDownloaderStudio/download-history, com DPAPI do usuário Windows. A recuperação usa o caminho, tamanho e data de alteração do MP4; ao organizar arquivos pelo Studio, o registro acompanha a movimentação. Links antigos não registrados ou arquivos alterados podem ficar sem URL. O histórico local não captura tráfego nem renova URLs temporárias. A extensão opcional identifica referências autorizadas conforme suas permissões. Links podem expirar; nunca compartilhe URLs com tokens. O histórico pode ser apagado fechando o Studio e removendo essa pasta específica; os MP4 não serão afetados.


## Limpeza de downloads temporários
Após mover um MP4 concluído para seu destino final, o Studio remove a pasta de trabalho daquela aula. A pasta .incompletos é excluída automaticamente quando fica vazia. Ao encerrar a fila, o Studio também remove subpastas temporárias vazias nos destinos utilizados. Fragmentos de downloads interrompidos, falhos ou cancelados são preservados para possíveis novas tentativas, assim como arquivos antigos não identificados com segurança. Caso sobrem arquivos ou a limpeza seja bloqueada, a situação aparece no resumo. Nenhum MP4 final é removido por essa rotina.


## Mudar a ordem das aulas

A ordem da tabela é a ordem dos downloads e da união. Para mudar, selecione uma ou várias aulas (Ctrl ou Shift) e:

- arraste pela alça **≡**, no começo da linha: a linha azul mostra onde elas vão ficar, e a tabela rola sozinha perto da borda;
- use Alt+Seta para cima ou para baixo, ou os botões **Subir** e **Descer**;
- digite um número e clique em **Mover para o nº**, útil em listas longas.

As aulas são renumeradas e a nova ordem fica guardada com a tabela. Arquivos já baixados não são renomeados nem baixados de novo: cada aula continua ligada ao seu vídeo, mesmo com o número antigo no nome. Os próximos downloads usam o número novo. Um MP4 único que já existe não é refeito; para gerar na nova ordem, mova ou renomeie o arquivo de .compilados. Durante um download ou uma união, a ordem fica bloqueada.

## Formatos de saída e compilação de vídeos
Na biblioteca, escolha MP4 por vídeo (original), MP4 único por módulo ou MP4 único do curso. O modo padrão permanece individual. Os downloads continuam usando a fila existente, inclusive concorrência ilimitada se escolhida. Nos modos de compilação, o Studio só inicia a junção após todas as aulas da lista estarem concluídas ou presentes. Se houver falha ou cancelamento, a junção não inicia. Para MP4 já baixados, escolha o modo desejado e clique Unir vídeos existentes; a opção Editar só seleção permite compilar um subconjunto. Nenhuma URL é necessária para organizar os arquivos locais.
Ao baixar com MP4 único (por módulo ou do curso), as aulas são temporárias: ficam na subpasta .aulas do curso, são unidas quando todas terminam e saem módulo a módulo, depois que o MP4 unido tem a duração e o final conferidos. Sobram só os MP4 em .compilados. Marque **Manter também os vídeos separados** para ficar com os dois. Em falha ou cancelamento, .aulas é mantida e o próximo Baixar continua de onde parou; se você mudar para MP4 por vídeo, elas passam para a pasta do curso. Vídeos que já estavam na pasta entram na união, mas nunca são apagados. Módulos que já têm MP4 em .compilados não são baixados nem refeitos: para gerar de novo, mova ou renomeie o arquivo.
A ordem global é a coluna Ordem; para módulo, agrupa pelo módulo da aula ou, sem ele, pelo padrão, e mantém a ordem dentro do grupo. Se nenhuma aula tiver módulo, o Studio oferece buscar a divisão no site do curso ou marcar à mão quais aulas formam cada um, sem mover arquivos, e a confirmação mostra quantos MP4 serão gerados. As aulas em H.264 com o mesmo tamanho de vídeo, dentro da resolução escolhida, são unidas sem recodificar, sem perda de qualidade, e vídeos menores mantêm o tamanho original. O próprio Studio copia os dados e refaz o índice do arquivo; o FFmpeg só entra na junção quando o formato foge do comum. Se só algumas aulas tiverem outro tamanho ou codec, apenas elas são convertidas para o tamanho das demais, mantendo a taxa de quadros. Em computadores com chip de vídeo Intel (Quick Sync), a conversão usa o chip e trata duas aulas ao mesmo tempo; se ele não existir ou falhar, o processador assume a aula. No chip, aulas com proporção até 2% diferente são ajustadas ao quadro sem barras. Se o áudio for diferente ou faltar em alguma aula, o áudio é refeito. O rodapé mostra progresso, velocidade e tempo restante da etapa: na conversão, a velocidade é o ritmo do vídeo (4,0x converte 4 minutos de aula por minuto). Quando mais da metade da duração precisaria ser convertida, o FFmpeg normaliza a resolução escolhida (1080p ou 720p), proporção com barras quando necessário, vídeo H.264 a 30 fps e áudio AAC estéreo, com custo de processamento e possível perda de qualidade; aulas sem áudio recebem silêncio. Os vídeos fora de .aulas são sempre preservados, incluindo o histórico. Os compilados ficam na subpasta .compilados do curso, excluída da descoberta automática de aulas, e podem ser adicionados manualmente na aba YouTube Studio; se o curso só existir como MP4 unido, a aba já os recebe da biblioteca. Não há capítulos internos nesta versão. A saída existente nunca é sobrescrita. Durante a compilação o botão Cancelar interrompe o FFmpeg; resultados já concluídos e aulas ainda não unidas permanecem, e a rotina tenta limpar apenas seus temporários.

Em Windows e Linux, Importar TXT na edição em lote aplica os títulos por ordem após validar a quantidade; a colagem manual continua usando Aplicar títulos. O tema claro usa uma superfície cinza-azulada e texto escuro, preservando as cores funcionais dos botões.

### Arquivo de cada vídeo: vídeo ou áudio

Ao lado do formato de saída, **Arquivo de cada vídeo** define o arquivo gerado por aula: MP4 (padrão, igual às versões anteriores), MKV (copia os fluxos sem recodificar), WebM (VP9 e Opus), MP3, M4A ou Opus (somente áudio). A regra fica no Core (`OutputFormats` e `DownloadEngine`) e vale igual no Windows e no Linux.

- Arquivos diretos (MP4, WebM, MKV, MOV e também MP3, M4A, AAC, Ogg, Opus, WAV, FLAC) vão direto ao formato escolhido pelo FFmpeg. HLS e YouTube baixam em MP4 e convertem no final; no YouTube, os formatos de áudio baixam só a faixa de áudio.
- Formatos de áudio exigem o modo MP4 por vídeo: não há união em vídeo nem envio ao YouTube Studio para arquivos de áudio. Fontes somente de áudio exigem MP3, M4A ou Opus.
- Verificar existentes procura o arquivo com a extensão escolhida; renomear e mover preservam a extensão real. Carregar MP4 da pasta continua lendo apenas MP4.
- Listas JSON (incluindo as da extensão) podem trazer `"formato": "mp3"`; o Studio seleciona esse formato ao importar e o Exportar JSON grava a escolha atual. Sem o campo, a lista continua em MP4.
- Nenhum arquivo existente é sobrescrito; a conversão acontece na área temporária da aula e só o resultado final é movido.

### Paridade Windows/Linux

Os dois frontends oferecem os três modos MP4, 1080p/720p, remoção de linhas sem apagar os MP4, abertura da pasta, verificação de existentes e associação por ordem com confirmação. A aba **YouTube e sites** permite consultar metadados públicos com yt-dlp externo e importar uma seleção autorizada, também no Windows. A extensão possui revisão de listas nos dois sistemas. A edição individual no Windows é feita na tabela; no Linux, pelo editor de aula. Os mecanismos de credenciais e instalação continuam específicos de cada sistema.

# Video Downloader Capture — Chrome, Edge, Chromium e Firefox

## Firefox (variante de teste)

Use o ZIP `video-downloader-capture-firefox-unsigned.zip` quando estiver disponível na release ou gere a pasta com `python scripts/package-firefox-extension.py artifacts/firefox-extension`. Extraia, abra `about:debugging#/runtime/this-firefox`, selecione **Carregar extensão temporária** e escolha `manifest.json`. Esta variante não é assinada: será removida ao reiniciar o Firefox; instalação permanente exige assinatura Mozilla. Não desative a segurança de extensões.

Para enviar ao Studio no Linux (pacote instalado), registre o host por usuário:

```bash
bash /opt/course-downloader-studio/register-native-host-linux.sh firefox video-downloader-capture@victoralecrim11.github.io /opt/course-downloader-studio/CourseDownloaderStudio.Avalonia
```

No Windows: `./scripts/register-native-host.ps1 -Browser Firefox -ExtensionId video-downloader-capture@victoralecrim11.github.io -ExecutablePath "C:\\Apps\\CourseDownloaderStudio.exe"`. O Firefox usa `allowed_extensions` e exige um Studio atualizado; o Studio antigo v1.1.63 não aceita essa invocação. O uso de Firefox Flatpak/Snap pode requerer integração adicional do host; nesses casos, exporte JSON. O navegador continua pedindo permissão explícita de cada origem. O registro de host não concede acesso às páginas nem instala a extensão.

A versão atual está no `manifest.json` da extensão e no [README](../README.md#funcionalidades). Este guia vale para a 0.5.1 ou mais nova. No Chrome e no Edge é preciso a versão 116 ou mais nova.

Para capturar um curso inteiro, o botão **Capturar vídeos pelo navegador** do Studio funciona independentemente desta extensão externa. No Firefox, a captura automática usa um perfil próprio persistente do Playwright, não o perfil do navegador instalado. A extensão é opcional e não faz parte desse diálogo. Veja o [guia do Studio](COURSE-STUDIO.md#capturar-vídeos-pelo-navegador).

## Instalação e atualização

Use somente em dispositivos e navegadores onde a instalação seja autorizada.

1. Prefira o ZIP `video-downloader-capture-chrome-edge.zip` nas [releases oficiais](https://github.com/victoralecrim11/video-downloader-studio/releases); para testes, baixe o artefato `video-downloader-capture-chrome-edge` de uma execução aprovada do [CI](https://github.com/victoralecrim11/video-downloader-studio/actions/workflows/course-studio-ci.yml) ou use a pasta `extensions/course-downloader-capture` do checkout atualizado.
2. Extraia o ZIP para uma pasta estável, com o manifest.json na raiz. Abra chrome://extensions, edge://extensions ou chromium://extensions. Habilite o modo de desenvolvedor, se permitido, e clique Carregar sem compactação.
3. Se já instalada, atualize os arquivos na mesma pasta e clique Recarregar na página de extensões. Confirme se o número da versão mudou. A mudança de nome não altera o ID de uma instalação existente se recarregada no mesmo local. Aceite a nova permissão de downloads se o navegador solicitar; ela permite salvar as listas pelo gerenciador de downloads.
4. Copie o ID de 32 caracteres se quiser usar Native Messaging. Não altere políticas corporativas nem desative proteções.

A versão 0.1.8 mudou apenas a identidade pública da extensão em relação à 0.1.7; mantenha a instalação existente para preservar o cache. A 0.2.0 acrescenta novos tipos de mídia, o formato do download e a página de configurações com origens permitidas (seções abaixo), sem pedir permissões novas no manifest. A 0.3.0 reconhece links sem extensão pelo Content-Type e repassa ao Studio os cabeçalhos da requisição (seção abaixo), também sem permissões novas. A 0.4.0 lê a estrutura do curso e guia a captura; a 0.4.1 sugere as origens do player ao ler a estrutura e aceita playlists que voltam do cache (304); a 0.4.2 mostra as origens ignoradas e explica por que a exportação sem capturas não funciona.

## Detectar e baixar os vídeos de uma página (0.5.0)

O popup abre em **Vídeos desta página**. A captura de curso, das versões anteriores, continua logo abaixo, em **Captura de curso (lista de aulas para o Studio)**, com lista e permissões próprias.

1. Clique **Ligar detecção automática** uma vez e aceite o pedido do navegador para acessar os sites. Vem desligada; **Desligar detecção** devolve a permissão.
2. Abra ou recarregue a página e dê play. O ícone da extensão mostra quantos vídeos ela achou naquela aba.
3. No popup, escolha a qualidade e clique **Baixar**. Uma aba própria mostra o progresso: ela precisa ficar aberta até o fim. O arquivo vai para a pasta de downloads do navegador.

| O que aparece | O que dá para fazer |
| --- | --- |
| HLS gravado (.m3u8) | **Baixar** na qualidade escolhida. A própria extensão junta os trechos em um MP4, sem recodificar e sem enviar nada a servidores. |
| HLS ao vivo | **Gravar** a partir de agora. **Parar e salvar** guarda o que já foi gravado em MP4. |
| Vídeo ou áudio direto (MP4, WebM, MP3 e outros) | **Baixar** no formato original. |
| DASH (.mpd) | **Enviar ao Studio** ou **Copiar link**: o navegador sozinho não junta esse formato. |
| Player incorporado do YouTube, Vimeo, Loom, Wistia e outros | **Enviar ao Studio** ou **Copiar link**, para colar na aba **YouTube e sites**. |
| Vídeo com DRM | Só um aviso. Não é baixado. |

- **Enviar ao Studio** usa o Native Messaging (abaixo) e leva os cabeçalhos do player. Sem o registro, use **Copiar link**.
- A 0.5.1 corrige vídeos que a 0.5.0 não achava: MP4 grande, que ainda está carregando enquanto toca; página que termina de carregar depois do vídeo; e player que busca o vídeo por um service worker.
- A lista fica na memória do navegador, por aba, e some ao trocar de página ou fechar a aba. Guarda até 60 vídeos por página.
- A extensão pede a playlist de novo, uma vez, para ler qualidades, duração e se é ao vivo. Nessa leitura e no download ela repete o `Referer` e o `Origin` do player, com regras que valem só para as requisições dela (permissão `declarativeNetRequestWithHostAccess`).
- MP4 é montado com vídeo H.264 e áudio AAC em `.ts`, ou com qualquer codec em fMP4. Codec antigo em `.ts` é salvo como `.ts`, que o Studio e os players comuns abrem.
- O YouTube fica de fora: cole o link na aba **YouTube e sites** do Studio.
- Se o link expirar (erro 401, 403, 404 ou 410), recarregue a página, dê play e baixe de novo.

Para achar vídeos sem instalar a extensão, use o botão **Detectar vídeos de uma página** do Studio ([guia](COURSE-STUDIO.md#detectar-vídeos-de-uma-página)).

## Estrutura do curso e captura guiada (0.4.0)

1. Com a página do curso aberta, clique **Ler estrutura do curso**. A extensão lê módulos, títulos e links das aulas do JSON embutido na página ou, sem ele, da lista de links. Se a lista não for reconhecida, informe o **Seletor CSS dos links das aulas (opcional)**. A estrutura não contém links de vídeo.
2. A leitura também preenche as origens do player e da CDN conhecidas (Bunny e Vimeo). Confira e clique **Iniciar nesta aba**: só então o navegador pede as permissões. Se o monitoramento já estava ativo, inicie de novo para incluir as origens.
3. Abra as aulas e reproduza cada uma. **Abrir próxima aula pendente** leva à próxima sem captura. Cada playlist entra na aula aberta, uma por aula, na ordem do curso.
4. Exporte ou envie ao Studio. A numeração do curso é mantida mesmo com aulas pendentes. **Limpar estrutura** apaga a estrutura e mantém as capturas.

Ler a estrutura não captura os vídeos: para exportar TXT ou JSON é preciso ter ao menos uma aula capturada. Se uma playlist vier de uma origem fora da sessão, o popup mostra a origem e a contagem para você decidir se a adiciona.

## Tipos de mídia capturados (0.2.0)

| Tipo | Extensões | Quando é registrado |
| --- | --- | --- |
| HLS | .m3u8 | qualquer requisição da aba nas origens autorizadas |
| DASH | .mpd | qualquer requisição da aba nas origens autorizadas |
| Vídeo direto | .mp4, .webm, .mkv, .mov, .m4v | somente quando carregado por um elemento `<video>`/`<audio>` (tipo `media`) |
| Áudio direto | .mp3, .m4a, .aac, .ogg, .oga, .opus, .wav, .flac, .weba | somente quando carregado por um elemento de mídia |

Segmentos baixados pelo player via script (XHR/fetch), como `.ts`, `.m4s` ou pedaços `.mp4` de HLS/DASH, não entram na lista. Respostas 206 (faixa de bytes) de um vídeo ou áudio contam como uma única aula; repetições aparecem como duplicadas no diagnóstico. Cada item mostra o tipo na lista do popup e o envia no JSON (`tipo`).

Sem extensão conhecida (por exemplo `/play?id=1`), o tipo vem do `Content-Type` da resposta: `application/vnd.apple.mpegurl`/`application/x-mpegurl` vira HLS e `application/dash+xml` vira DASH em qualquer requisição; `video/*` e `audio/*` só contam quando carregados por elemento de mídia. Segmentos (`video/mp2t`, `*/iso.segment`, `.ts`, `.m4s` etc.) continuam fora. No Studio, um link sem extensão e sem `tipo` é identificado no download lendo os primeiros 4 KB da resposta (`#EXTM3U`, XML com `<MPD`, assinaturas MP4/WebM/MP3/Ogg/WAV/FLAC/TS) e, se o conteúdo não for conclusivo, pelo `Content-Type`.

## Cabeçalhos repassados ao Studio (0.3.0)

Para cada item registrado a extensão guarda `Referer`, `Origin`, `User-Agent` e `Cookie` da própria requisição da playlist ou do arquivo (outros cabeçalhos, como `Authorization`, são ignorados). Eles ficam só no armazenamento de sessão da extensão (memória, apagado ao fechar o navegador, ao Limpar lista ou ao remover o item) e seguem apenas no envio por Native Messaging (campo `cabecalhos`), onde a caixa de entrada do Studio é criptografada. Exportar JSON/TXT, na extensão ou no Studio, nunca grava esses cabeçalhos. O Studio repassa os valores ao N_m3u8DL-RE (`-H`), ao yt-dlp (`--add-header`) e ao FFmpeg (`-headers`), e também à leitura inicial que identifica o tipo do link; nessa leitura o cookie não é enviado se o link redirecionar para outro host. Cookies de sessão expiram: se o download falhar com 401/403, capture a aula de novo.

## Formato do download (0.2.0)

O popup tem o campo **Formato do download no Studio**: MP4 (padrão), MKV, WebM, MP3, M4A ou Opus. A escolha vai no JSON exportado e na lista enviada por Native Messaging (`formato`) e seleciona o mesmo formato em **Arquivo de cada vídeo** ao importar no Studio, onde ainda pode ser trocada antes de baixar. Listas sem o campo continuam em MP4.

- MP4 mantém o comportamento anterior da biblioteca. MKV copia os fluxos sem recodificar. WebM recodifica em VP9 e Opus.
- MP3, M4A e Opus salvam só o áudio e geram um arquivo por aula; a união em um vídeo único e o envio ao YouTube Studio não se aplicam a arquivos de áudio.
- Itens só de áudio exigem MP3, M4A ou Opus; a extensão e o Studio avisam antes de enviar ou baixar.
- A conversão usa o FFmpeg já exigido pelo Studio (libx264, libvpx-vp9, libopus, libmp3lame e AAC, presentes nas compilações comuns de Windows e Linux). HLS e YouTube baixam em MP4 e convertem ao final; arquivos diretos vão direto ao formato escolhido. Nada é sobrescrito.

## Origens permitidas nas configurações (0.2.0)

Abra **Gerenciar origens permitidas** no popup (ou Detalhes > Opções da extensão) para cadastrar servidores de player ou de mídia que você tem autorização para usar.

1. Digite a origem, por exemplo `https://media.exemplo.com` (sem `https://` também é aceito), e clique **Adicionar e pedir permissão**. O navegador mostra o pedido de permissão só para essa origem; sem a sua confirmação nada é cadastrado.
2. Somente `http://` ou `https://` com servidor e porta são aceitos. Caminhos, parâmetros, usuário, senha, curingas (`*`) e outros esquemas são recusados neste cadastro. O curinga de um subdomínio, como `https://*.b-cdn.net`, só vale no campo de origens do popup, para a aba atual.
3. A lista mostra se a permissão está concedida ou pendente (por exemplo, se foi revogada em chrome://extensions) e oferece **Conceder** e **Remover**. Remover também devolve a permissão ao navegador, exceto quando a origem é a página da captura ativa.
4. As origens cadastradas entram no escopo quando você clica **Iniciar nesta aba**; o monitoramento continua manual e limitado à aba. O campo do popup segue disponível para origens usadas só naquela aba.

O cadastro fica no armazenamento local da extensão (até 50 origens) e não expira com o cache de 24 horas da lista.

## Uso e cache

1. Abra a página de conteúdo autorizado, informe o curso (opcional para exportação), confirme a autorização e clique Iniciar nesta aba. Conceda somente as origens necessárias. A captura observa respostas HTTP(S) normais de playlists e mídias apenas na aba e nas origens aprovadas. Ela guarda os cabeçalhos Referer, Origin, User-Agent e Cookie dessas requisições somente para repassar ao Studio (veja Cabeçalhos repassados ao Studio) e não extrai credenciais nem chaves DRM.
2. Recarregar a página, navegar entre aulas da mesma origem ou fechar o popup não deve limpar a lista. A extensão não visita aulas automaticamente. O módulo serve para organização, não para filtrar a captura. O título é sugerido pelo h1/título da página; o módulo pelo seletor CSS opcional ou pelo módulo padrão.
3. A lista, seleção, ordem, títulos e configurações são gravados no armazenamento local da extensão. Sobrevivem ao reinício do service worker, à recarga da extensão e ao reinício do navegador enquanto o cache for válido. A autorização de monitoramento fica separada no armazenamento de sessão: após reiniciar o navegador ou recarregar a extensão, confirme a autorização e clique Iniciar nesta aba novamente. Nenhum monitoramento é reiniciado automaticamente.
4. Após 24 horas sem alterações no cache, os registros são removidos na próxima utilização; não é uma exclusão agendada. URLs podem conter tokens e o cache da extensão não é criptografado. Use Limpar lista ao terminar ou antes de trocar de curso. Pausar não apaga dados. Desinstalar a extensão, apagar seus dados ou trocar de perfil/ID pode remover o cache. Uma lista antiga que já foi perdida não pode ser recuperada; a versão nova migra os registros antigos somente se ainda estiverem disponíveis.
5. Revise variantes, títulos, módulos, ordem e seleção. O limite é de 500 registros. A ordem de identificação pode ser diferente da ordem curricular. Links podem expirar mesmo quando estão salvos.

## Exportar e importar

Clique Exportar JSON ou Exportar TXT. O navegador abre o diálogo de salvamento e gerencia a transferência independentemente do popup. Confira a conclusão em chrome://downloads ou edge://downloads. JSON preserva curso, ordem, título, módulo individual, URL e duração disponível; TXT usa Título | URL, sem módulos individuais. Sem nome de curso, JSON usa Curso. Apenas aulas marcadas são exportadas. Para uma lista muito grande, exporte subconjuntos. Não compartilhe nem versione arquivos com URLs privadas.

No Studio, use Biblioteca e Downloads > Importar TXT / CSV / JSON. Não é necessário Native Messaging para exportar e importar arquivos.

## Native Messaging (opcional)

### Windows (Chrome ou Edge)

Na raiz do repositório, após publicar o executável single-file na pasta padrão:

```powershell
.\scripts\register-native-host.ps1 -ExtensionId ID_DA_EXTENSAO -Browser Edge
```

Se baixou o executável para outra pasta estável, informe seu caminho absoluto:

```powershell
.\scripts\register-native-host.ps1 -ExtensionId ID_DA_EXTENSAO -Browser Edge -ExecutablePath "C:\Apps\CourseDownloaderStudio.exe"
```

Use Chrome se for esse navegador. O registro é por usuário, em HKCU, sem elevação administrativa. Não contorne políticas.

### Linux (CachyOS/Arch, Debian/Ubuntu e demais distribuições compatíveis)

Para instalação Arch/DEB:

```bash
bash /opt/course-downloader-studio/register-native-host-linux.sh chromium ID_DA_EXTENSAO /opt/course-downloader-studio/CourseDownloaderStudio.Avalonia
```

Para pacote portátil, abra o terminal na pasta extraída e execute:

```bash
bash register-native-host-linux.sh chromium ID_DA_EXTENSAO "$(realpath ./CourseDownloaderStudio.Avalonia)"
```

Substitua chromium por chrome ou edge conforme o navegador. Instale jq e habilite/desbloqueie um Secret Service compatível (KWallet no KDE, quando disponível). O script cria o manifesto com.coursestudio.capture.json no diretório NativeMessagingHosts do navegador sob ~/.config. Não use sudo. Para AppImage, use uma instalação portátil estável para o host; a montagem temporária do AppImage não é um caminho persistente. Consulte [LINUX.md](LINUX.md).

### Testar e receber

Clique Testar conexão com Studio na extensão. O teste de conexão (ping) não exige aulas e não cria uma mensagem. Depois de revisar a seleção, clique Enviar ao Studio. O Studio não tem mais uma aba para a extensão: em até três segundos o botão Ver lista recebida aparece em Biblioteca e Downloads, no Windows e no Linux. Clique nele, confira a prévia, selecione a mensagem se houver mais de uma e confirme a importação. Sem listas esperando, o botão fica oculto. A caixa de entrada é protegida por DPAPI no Windows e AES-GCM com chave no Secret Service no Linux. Limites: 100 mensagens, 500 aulas por mensagem. Importar não inicia downloads automaticamente.

Se o teste falhar, confirme o ID, caminho do executável, navegador, registro, permissões e, no Linux, o cofre. Se mover o executável, registre novamente. Como alternativa, exporte JSON. Para remover o registro, exclua somente a entrada com.coursestudio.capture em HKCU/Software/Google/Chrome/NativeMessagingHosts ou HKCU/Software/Microsoft/Edge/NativeMessagingHosts; no Linux, remova somente o manifesto correspondente do navegador. Nenhum registro precisa ser alterado para exportação manual.

## Diagnóstico de captura

Inicie antes da reprodução de conteúdo autorizado. Requisições anteriores ao início não são registradas. O navegador precisa conceder permissão para as origens aprovadas de página, player e mídia. Requisições em cache de memória podem não emitir eventos. Confira a seção de rede para saber se há eventos observáveis; ela não distingue todos os casos de falta de permissão ou de tráfego. Nenhuma proteção é contornada.

## Inspeção de origens (0.1.2)
Após marcar a autorização, clique Detectar origens da mídia. O diagnóstico consulta elementos de mídia, iframes e referências M3U8 da Resource Timing API nos documentos acessíveis. Ele retorna apenas origens e contagens, não URLs completas, tokens, conteúdo de blobs ou chaves. Marque exclusivamente as origens autorizadas sugeridas e clique Iniciar nesta aba para solicitar permissões específicas ao navegador. Se um iframe não estiver acessível, a inspeção usa o documento principal e informa a limitação; não contorna a política de mesma origem. Referências já carregadas podem aparecer no diagnóstico, mas não são importadas automaticamente. A captura continua baseada em respostas de rede observáveis após o início da sessão e exige permissão para o destino e iniciador. Requisições em cache de memória podem não gerar eventos. Use conteúdo de teste próprio/autorizado. Nenhuma origem ou permissão global é adicionada automaticamente. O diagnóstico não confirma que o conteúdo pode ser baixado.


## Diagnóstico avançado de frames e rede (0.1.3)
Recarregue a extensão e abra a página de teste autorizada. O botão Detectar origens da mídia inspeciona o documento principal. Na seção Diagnóstico avançado de frames e rede, Inventariar frames solicita a permissão opcional webNavigation para enumerar os frames da aba atual. O navegador pode pedir acesso a informações de navegação; a extensão usa a API sob demanda, apenas para a aba selecionada. Se a permissão não for concedida, o relatório permanece limitado ao documento principal. Nenhuma permissão de origem é concedida por esse botão. O inventário exibe origem, frameId, pai, estado e contagens de referências dos documentos acessíveis. A inspeção de conteúdo exige origem selecionada e permissão de host (ou activeTab para o documento principal); erros de um frame não interrompem os demais.
O botão Atualizar rede exibe contagens dos eventos M3U8 já visíveis ao webRequest na sessão atual, origem iniciadora, destino, frameId, status/duplicidade e sinal de cache quando disponível. Os dados de diagnóstico são resumidos a até 40 linhas e não incluem caminhos, queries, cabeçalhos ou URLs completas. As requisições de outras abas e sem vínculo com uma aba (tabId -1) são ignoradas, pois não é possível atribuí-las com segurança. Web Workers não são inspecionados. Se não houver eventos visíveis, o painel não distingue ausência de tráfego de falta de permissão ou eventos não expostos pelo navegador. Não existe mecanismo de contorno de controles de acesso. Testes automatizados usam APIs simuladas e domínios fictícios; a validação em Chrome real com playlist sintética e origens loopback foi concluída; reprodução real de vídeos e validação em plataformas externas permanecem pendentes.


Referências: https://developer.chrome.com/docs/extensions/develop/concepts/native-messaging e https://developer.chrome.com/docs/extensions/reference/api/downloads

Na versão 0.1.7, as origens selecionadas no diagnóstico são salvas imediatamente, mas não recebem permissões automaticamente. O estado do monitoramento é separado dos avisos de operação; a interface indica se a aba atual possui sessão ativa e se há permissões pendentes para as origens informadas. A inspeção não inicia uma sessão. A captura continua limitada às origens explicitamente aprovadas.

A versão 0.1.7 distingue permissões do navegador, escopo ativo da aba e contagem das linhas de diagnóstico. A autorização visual é restaurada apenas para a sessão ativa na mesma aba e origem; desmarcá-la pausa a sessão. A ausência de eventos não comprova ausência de mídia. Nenhum acesso adicional é concedido automaticamente.

O painel de rede 0.1.7 distingue gravação confirmada, duplicata/resposta não elegível, falha de armazenamento e observações antigas. Os totais cobrem apenas as 40 linhas agregadas disponíveis da sessão, não todo o tráfego do navegador. São aceitas respostas HTTP 2xx elegíveis e, desde a 0.4.1, `304 Not Modified`. Não amplia permissões, não lê conteúdo protegido nem recupera requisições invisíveis ao navegador.

## Teste de integração com o host nativo

`tests/browser/extension-native-host.cjs` carrega os scripts reais do popup, do worker e da página de configurações e conversa com o host real do Studio por uma ponte que reproduz o Native Messaging do Chrome no Linux (manifesto em `~/.config/chromium/NativeMessagingHosts`, verificação de `allowed_origins`, origem como argumento e mensagens com prefixo de 4 bytes). O CI Linux roda o teste contra o pacote gerado, dentro de um HOME descartável com Secret Service sintético:

```bash
bash scripts/register-native-host-linux.sh chromium abcdefghijklmnopabcdefghijklmnop /caminho/CourseDownloaderStudio.Avalonia
STUDIO_EXTRA_MEDIA="http://127.0.0.3:9000/a.mp4 http://127.0.0.3:9000/b.mp3" node tests/browser/extension-native-host.cjs
```

O teste cadastra uma origem pela página de configurações, confere o ping, inicia a captura, registra HLS, vídeo e áudio, escolhe o formato, envia a lista ao host e confirma que listas inválidas são recusadas. Não usa navegador real, perfis, cookies nem rede externa; o diálogo de permissão do navegador é simulado.

## Teste de integração em navegador (loopback)

O arquivo `tests/browser/extension-loopback.cjs` usa Puppeteer e Chrome em perfil descartável, exclusivamente em três servidores HTTP loopback. O teste cria uma cópia temporária da extensão com permissões limitadas aos servidores de teste e verifica: gravação de uma playlist sintética, persistência ao recarregar a página, duplicatas e ausência de registros quando o servidor não tem permissão ou está fora do escopo. Não utiliza a sessão real do navegador nem conteúdo externo. A playlist é um fixture textual, sem reprodução de segmentos de vídeo. O teste não exercita o diálogo de permissão do popup nem eventos de cache em memória.

Execute a partir da raiz do repositório, com Node.js, Puppeteer compatível com `enableExtensions` e Chrome já instalados. `STUDIO_PUPPETEER_MODULE` pode indicar o caminho absoluto de uma instalação existente de Puppeteer; `STUDIO_CHROME_BIN` indica o executável do navegador. Sem as variáveis, usa a resolução padrão do Node e do Puppeteer.

```bash
node tests/browser/extension-loopback.cjs
```

Resultado observado no CachyOS para a extensão 0.1.7: 3/3 cenários passaram. A ausência de eventos por restrição de permissão é comportamento esperado e não deve ser contornada. Não foi comprovada a causa de ausência de eventos em serviços de terceiros.

## Teste da detecção em navegador

`tests/browser/extension-detect.cjs` carrega a extensão real num Chromium descartável, com servidores locais e mídia sintética gerada pelo FFmpeg. Confere detecção, qualidades, download em MP4, gravação ao vivo, DRM e o `Referer` exigido pelo servidor. A cópia de teste já recebe a permissão dos sites, então o pedido do navegador não é exercitado.

```bash
NODE_PATH=/caminho/node_modules STUDIO_CHROME_BIN=/caminho/chrome node tests/browser/extension-detect.cjs
```

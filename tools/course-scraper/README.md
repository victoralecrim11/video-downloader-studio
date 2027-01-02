# Course Scraper (Node + Playwright)

Capturador integrado ao Video Downloader Studio, independente de extensões de navegador. Abre o curso num navegador controlado pelo Playwright,
lê a lista de aulas da tela, abre aula por aula e registra pela rede, inclusive dentro do iframe do player
(por exemplo Bunny: `iframe.mediadelivery.net` e `*.b-cdn.net`), o vídeo de cada aula (veja [Formatos e hospedagens](#formatos-e-hospedagens)) com
`Referer`, `Origin`, `User-Agent` e `Cookie`. O resultado é o JSON que o Studio importa (**Importar TXT / CSV / JSON**).

Use somente em cursos que você tem direito de acessar. Conteúdo com DRM não é baixável: o scraper avisa.

## Formatos e hospedagens

Em cada aula vale a primeira opção encontrada, nesta ordem:

| O que o player usa | Onde é comum | `tipo` no JSON | Quem baixa no Studio |
| --- | --- | --- | --- |
| HLS (`.m3u8`) ou DASH (`.mpd`) | Bunny, Panda Video, Cloudflare Stream, Mux, JW Player, Wistia, Brightcove, Kaltura | `hls`, `dash` | N_m3u8DL-RE, FFmpeg |
| Player incorporado | YouTube, Vimeo, Dailymotion, Loom, Wistia, Streamable, Brightcove, Vidyard, SproutVideo, Google Drive | `pagina` (YouTube: sem `tipo`) | yt-dlp |
| Arquivo aberto direto num `<video>` (`.mp4`, `.m4v`, `.webm`, `.mov`, `.ogv`, `.mkv` ou resposta `video/*` sem extensão) | Moodle, WordPress e sites próprios | `video` | FFmpeg |

O player incorporado e o arquivo direto esperam 4 segundos por uma playlist antes de valer. Do player incorporado vai só o
`Referer` da página onde ele está, sem os cookies do curso. No arquivo direto, um `<video>` em repetição (`loop`, fundo de página)
é ignorado e, com várias qualidades em `<source>`, vale a maior.

Playlist com Widevine, PlayReady ou FairPlay fica **sem link**, com o motivo “vídeo protegido por DRM”. Nenhuma proteção é contornada.

## Dentro do Studio

O Studio usa este scraper no botão **Capturar vídeos pelo navegador**: roda `node course-scraper.js <url> --login --eventos --parar-pela-entrada --saida <temporário> --navegador chrome|msedge|firefox|opera|brave|vivaldi|chromium --navegador-aberto` (o último só é enviado para Chrome/Edge quando **Usar o Chrome ou o Edge já aberto, com o meu login** está marcado; com `--somente-lista` quando é só para preencher os módulos de um curso que já está na tabela), mostra o progresso, importa as aulas na tabela e apaga o JSON. Com `--eventos`, além do texto normal, cada etapa sai numa linha `::studio::{json}`:

| `tipo` | Campos |
| --- | --- |
| `login` | `segundos` (espera pela lista com `--login`) |
| `espera` | `nome` (`login` ou `verificação`: a plataforma espera você resolver na janela, com `--catalogo`) |
| `permissao` | `nome` (navegador aberto que vai pedir sua permissão) |
| `navegador` | `nome`, `aberto` (`true`: usa o que já estava aberto), `motivo` (por que abriu a janela própria) |
| `modulo` | `nome`, `aulas`, `pagina` (uma por página do curso) |
| `lendo` | Lendo os módulos do curso na página aberta (com `--detectar`) |
| `lista` | `curso`, `aulas`, `paginas`, `modulos`, `detalhe` (`nome` e `aulas` de cada módulo, na ordem; vazio quando a página não informa os módulos) |
| `inicio` | `total` (aulas a capturar) |
| `aula` | `atual`, `total`, `ordem`, `titulo`, `ok`, `erro`, `aviso` |
| `trilhas` | `total` (trilhas a ler, com `--catalogo`), `catalogo` (trilhas no catálogo) |
| `trilha` | `atual`, `total`, `nome`, `aulas`, `erro` |
| `detectando` | Página aberta, à espera de vídeos (com `--detectar`) |
| `midias` | `itens`: a lista completa a cada mudança, com `id`, `titulo`, `formato`, `site`, `alturas`, `duracao`, `aoVivo`, `drm`, `bytes`, `modulo` |
| `pronto` | `ok`, `total`, `faltam`: a leitura automática terminou e espera a escolha (com `--detectar --automatico`) |
| `parado` | `ok`, `faltam`: a procura foi encerrada por `parar` e os vídeos já listados esperam a escolha (com `--detectar`) |
| `pausa` | `motivo` (`limite`, `login`, `recusa`, `rede` ou `pagina`), `codigo` (HTTP), `mensagem` (o que a página mostrou), `faltam`, `segundos`: o site parou de entregar os vídeos e a leitura espera (com `--automatico`) |
| `retomada` | `faltam`: a leitura continua de onde parou |
| `interrompido` | Os campos de `pausa`, sem `segundos`, e `ok`: as esperas não resolveram ou é preciso entrar de novo no site; aguarda `continuar` ou a escolha |
| `semvideo` | `seguidos`: várias aulas seguidas sem link, sem um motivo reconhecido |
| `fechado` | O navegador foi fechado; a escolha ainda vale |
| `fim` | `arquivo`, `ok`, `total`, `semLink` (ordens), `melhorQualidade` (com `--detectar`), `expira` (ISO, o primeiro link a expirar) |

O Studio baixa estes arquivos (`course-scraper.js`, `lesson_list.js`, `package.json`, `package-lock.json`) da tag da sua versão e instala o `playwright-core` direto do registro do npm, conferindo o SHA-512 do lock; por isso mudanças aqui chegam ao Studio na próxima release.

## Duas capturas ao mesmo tempo

Cada captura marca em `~/.video-downloader-scraper/em-uso` as abas e o perfil que está usando. Outra captura iniciada enquanto isso:

- com `--navegador-aberto`, usa outra aba aberta do curso dela ou abre uma janela nova no mesmo navegador, já com o seu login;
- na janela própria, usa um perfil separado (`perfil-janela2`, `perfil-janela3`...), que pede login na primeira vez e depois o lembra.

A marca de uma captura encerrada deixa de valer sozinha. Com `--perfil`, a pasta é sempre a informada.

## Por que existe

A extensão depende de permissão por origem (player e CDN) e da playlist não voltar do cache (304). O scraper
não tem essas limitações: o Playwright vê todas as requisições do navegador, de qualquer frame, e as
playlists são pedidas sem cache (sempre 200).

Continuam valendo os limites de qualquer ferramenta:

- **Login e acesso**: é preciso estar logado e ter acesso à aula (“Desbloquear agora” = sem acesso; a aula é marcada como bloqueada).
- **Links expiram**: o token da playlist dura algumas horas. O scraper mostra quando expiram; importe e baixe logo depois.
- **403 sem cabeçalhos**: por isso o JSON leva o Referer do player; o Studio repassa ao N_m3u8DL-RE.
- **DRM** (Widevine/FairPlay/PlayReady): fora de alcance; a aula fica sem link e o motivo aparece no registro.

## Instalação (Windows ou Linux)

Pelo terminal, precisa do Node.js 18.3 ou mais novo. O botão do Studio exige o Node.js 20 ou mais novo.

```
cd tools/course-scraper
npm install
```

A dependência é `playwright-core`. Chrome (padrão) e Edge podem usar a sessão já aberta. Opera, Brave, Vivaldi e Chromium usam executáveis nativos detectados ou `--executavel <caminho>`. O Firefox usa a versão própria do Playwright, baixada na primeira captura se necessário; não controla o Firefox instalado. Cada navegador usa seu próprio perfil. Faça login uma vez na janela de navegador aberta pelo Studio: o perfil é preservado entre capturas, sem acessar o perfil do Firefox instalado.
(Começou em Python; foi portado para Node porque redes corporativas costumam bloquear o PyPI e liberar o npm.)

## Uso

Primeira vez (faz login num perfil próprio, que fica salvo em `~/.video-downloader-scraper/perfil`):

```
node course-scraper.js "https://app.rocketseat.com.br/.../aula/primeira-aula" --login
```

1. A janela abre na URL. Faça login, se pedir; a captura volta para a URL e começa sozinha (espera até 15 minutos).
2. Ele lê a lista (título, duração, módulo), abrindo as seções recolhidas (sanfona que abre uma por vez, com ou sem número no nome do módulo) e seguindo o link “Próximo conteúdo - módulo” quando o curso é dividido em várias páginas (níveis), sem sair do curso. Depois clica aula por aula e espera a playlist de cada uma. Num curso em várias páginas, o módulo de cada aula é o nome da página (nível).

   O número de módulos e de aulas vem da própria página, sem quantidade fixa. Um endereço que já aparece na lista como aula não é
   tratado como módulo, mesmo no formato `/curso/x/aula/123`: nesse caso, o módulo de cada aula é o título de seção da lista.

   O módulo é o bloco com título que vem logo antes de um grupo de aulas e se repete na página, seja um título, um botão ou um
   texto comum. Um título único em volta da lista inteira é o do curso. A quantidade de aulas e o tempo ao lado do nome ficam de
   fora. Módulos sem `aria-expanded` também são abertos, quando pelo menos um deles já mostra as aulas. Aula antes do primeiro
   módulo, ou página sem esses blocos: o módulo fica vazio, sem palpite. Aí vale `--seletor-modulos` ou escrever o nome no Studio.
3. Grava `<curso>.json` na pasta atual. Importe no Studio.

Depois do primeiro login o perfil lembra a sessão; dá para rodar sem `--login` (e até com `--headless`).

Opções úteis:

| Opção | Para quê |
| --- | --- |
| `--somente-lista` | Só mostra a lista de aulas detectada (confira antes de capturar). Com `--saida`, grava a lista em JSON, com módulos e sem links |
| `--catalogo` | Lê só os nomes das trilhas e das aulas de um catálogo, mesmo bloqueadas, sem abrir aula nem capturar vídeo (veja abaixo) |
| `--detectar` | Lista os vídeos de qualquer página que você abrir e reproduzir, sem procurar aulas (veja abaixo) |
| `--automatico` | Com `--detectar`, abre as aulas da página uma por uma, sem o seu play |
| `--esperas S,S,S` | Com `--automatico`, quanto esperar a cada recusa do site (padrão: 120,300,900) |
| `--filtro=TEXTO` | Com `--catalogo`, lê só as trilhas com essas palavras no nome (ex.: `"--filtro=NLW 15"`) |
| `--eventos` | Também escreve o progresso em linhas `::studio::{json}` (usado pelo Studio) |
| `--aulas 1-5,8,10-` | Captura só essas posições (ex.: repetir as que falharam) |
| `--curso "Nome"` / `--saida arquivo.json` | Nome do curso e arquivo de saída |
| `--expandir-modulos` | Abre módulos recolhidos antes de ler a lista |
| `--titulo-da-pagina` | Usa o h1 da aula aberta como título |
| `--so-esta-pagina` | Não segue o link “Próximo conteúdo - módulo” (curso dividido em várias páginas) |
| `--sem-modulos` | Grava o módulo no campo `nivel` em vez de `modulo`. O Studio atual não precisa dela: a escolha das subpastas é feita nele, na hora de baixar. Mesmo sem ela, um título genérico como “Conteúdo” ou um módulo único não contam como módulo |
| `--seletor-aulas CSS` / `--seletor-modulos CSS` | Quando a lista não é detectada sozinha |
| `--tempo 25` | Segundos de espera pelo vídeo de cada aula |
| `--abas 3` | Quantas aulas capturar ao mesmo tempo, cada uma numa aba (de 1 a 6; 1 = uma aula por vez) |
| `--pausa 0.3` | Segundos de pausa entre aulas, em cada aba |
| `--navegador-aberto` | Usa o Chrome ou o Edge já aberto e logado (veja abaixo) |
| `--cdp http://127.0.0.1:9222` | Usa um Chrome já aberto com `--remote-debugging-port=9222 --user-data-dir=<pasta>` |

## Começar pela página do curso

A captura começa sempre pela primeira aula do curso, mesmo que o endereço seja o de uma aula do meio ou do fim. Para achar o
que vem antes, o scraper usa o menu de módulos, a página do curso e o link “Módulo anterior”, o que a plataforma tiver.

PDFs, documentos e aulas só de texto são ignorados: links para esses arquivos nem entram na lista, e uma aula que abre sem player
aparece no registro como ignorada, fora do total e das falhas. Se houver um player que o scraper não reconhece, a aula continua como falha.

O endereço pode ser o de uma aula ou o da página do curso que mostra os módulos (na Rocketseat,
`https://app.rocketseat.com.br/jornada/<curso>/conteudos`). Nesse caso o scraper abre cada módulo recolhido, junta os
endereços deles na ordem da página, entra em cada um e lê a lista de aulas. Itens sem aulas, como um certificado, são
ignorados. Se a plataforma pedir login e depois mostrar outra página, ele volta sozinho para o endereço do curso.

## Detectar os vídeos de uma página

```
node course-scraper.js "https://site.com/pagina" --detectar
```

Abre a página e lista cada vídeo que ela carregar (HLS, DASH, arquivo direto ou player incorporado). Digite `usar 1,3` para gravar o JSON só com esses ou `usar 1,3 720` para limitar a qualidade a 720p. Para definir módulos, acrescente um JSON com os números da lista: `usar 1,3 720 {"1":"Fundamentos"}`. É o que o botão **Detectar vídeos de uma página** do Studio usa: ele escreve a mesma linha na entrada do processo, e fechar a entrada cancela.

Quando a página aberta mostra a lista de aulas, ele lê antes todos os módulos do curso (abrindo as seções recolhidas) e atribui cada vídeo por essa lista, pelo endereço ou pelo título da aula. Sem módulos na página, ou com o mesmo título em módulos diferentes e sem endereço próprio, o módulo fica vazio. Em curso com um módulo por página, a leitura manual conhece os módulos das páginas por onde você passar; a automática percorre todos.

Com `--detectar --automatico`, em vez de esperar o seu play, ele percorre a lista de aulas da página como na captura de cursos, em várias abas, e acrescenta cada vídeo à lista. A escolha vale a qualquer momento; feita antes do fim, encerra a leitura. Precisa de uma página com lista de aulas.

`parar` e Enter encerram só a procura: o navegador é liberado e os vídeos já listados continuam esperando o `usar`. Uma aula sem link ou com o vídeo de outra é conferida na hora; nenhuma aula anterior é reaberta, e depois da última a leitura não volta ao começo. Se ela tiver mesmo o vídeo de outra, o andamento avisa.

Se o site para de entregar os vídeos, a leitura espera e tenta a mesma aula, com uma aba só. Uma recusa clara (HTTP 429, ou a página pedindo a senha) vale na hora; um erro na página, só na segunda aula seguida. O `Retry-After` do site é respeitado. Depois das esperas de `--esperas`, a leitura é interrompida e a lista fica guardada. `continuar` e Enter leem só as aulas que faltam; durante uma espera, tentam na hora.

Códigos de saída: 0 (JSON gravado), 1 (a página não abriu), 4 (nenhum dos escolhidos pode ser baixado, com `--eventos`), 5 (navegador fechado antes de achar vídeo) e 130 (parado).

## Ler só os nomes, sem capturar

Para quem já tem os vídeos e quer só a lista: `--catalogo` rola a página do catálogo até o fim, entra na visão geral de cada
trilha e grava título, duração e trilha (no campo `modulo`) das aulas, sem links. Funciona também com o endereço de uma trilha só
ou da página de um curso, em qualquer plataforma que mostre a lista de aulas: módulos recolhíveis (abre um por um), listas sempre
abertas, playlists e tempos como `12min` ou `1h 5m`. Aula sem tempo fica sem `duracao`. Se a página pedir login ou uma verificação,
a leitura espera você resolver na janela; sem lista por 60 segundos, termina com o código 3. Nenhuma verificação é contornada.

```
node course-scraper.js "https://app.rocketseat.com.br/catalogo/contexto/tipo/event" --catalogo "--filtro=NLW 15" --saida nlw.json
```

No Studio é o botão **Montar JSON com vídeos baixados**, que casa essa lista com os MP4 da pasta.

## Quando a captura falha

A última linha traz o motivo em português ("O endereço não foi encontrado", "A página demorou demais para responder"). No Studio, a janela mostra só esse motivo, e o rastro interno da última falha fica em `ultima-falha.txt`, na pasta `CourseDownloaderStudio/course-scraper` dos dados locais (`~/.local/share` no Linux, `%LOCALAPPDATA%` no Windows). Os endereços entram nele sem o caminho, porque podem ter token.

Uma página que responde, mas demora a terminar de carregar, não encerra a captura: ela segue com o que já apareceu.

## Usar o navegador já aberto e logado

Com `--navegador-aberto`, o scraper procura um Chrome ou Edge aberto com a **depuração remota** ativada e captura na
sua aba do curso, com a sua sessão, sem novo login. Ative uma vez em cada navegador (Chrome 144 ou mais novo):

1. No navegador do dia a dia, abra `chrome://inspect/#remote-debugging` (no Edge, `edge://inspect/#remote-debugging`).
2. Marque **Allow remote debugging for this browser instance**.

A cada captura o navegador pergunta **Allow remote debugging?**; clique em **Allow** em até 90 segundos. Como funciona:

- Com os dois disponíveis, vale o que tem uma aba da plataforma do curso aberta; sem nenhuma, o de `--navegador`.
- A aba usada é, nesta ordem: a da própria aula, a do mesmo curso, outra do mesmo endereço (`app.escola.com`). Sem nenhuma, ele
  abre uma aba nova.
- As aulas são capturadas em três abas: a sua e mais duas, abertas em segundo plano, que fecham no fim ou ao parar (`--abas 1` usa só
  a sua). Durante a captura, os pedaços do vídeo não são baixados; só a playlist é lida. Quatro falhas seguidas voltam a captura para uma
  aba só, e no fim as aulas que falharam ou ficaram com o mesmo vídeo de outra são refeitas, uma por vez.
- O scraper só escuta a rede e intercepta pedidos nessas abas. No fim, ou ao parar, a sua aba volta para a página em que estava
  (recarregada: um texto não enviado nela se perde); a aba nova é fechada. O navegador continua aberto. Não use a aba durante a captura.
- Sem navegador disponível, com a permissão negada ou sem resposta, ele abre a janela com o perfil próprio, como antes.
- A permissão do navegador é ampla (inclui dados e cookies da sessão). Permita só capturas que você iniciou e desmarque a
  opção se não for mais usar. Uma política da empresa pode bloquear a depuração remota.

No Linux, o Chrome e o Edge instalados pelo Flatpak também são encontrados (pasta `~/.var/app/<aplicativo>/config`). Sem a versão
de pacote, a janela própria também abre pelo Flatpak, com acesso liberado só à pasta do perfil da captura; isso vale ainda para Opera,
Brave, Vivaldi e Chromium.

O Chrome não aceita `--remote-debugging-port` no perfil padrão; por isso `--cdp` exige outra pasta de dados, e a janela
própria usa o perfil do scraper. Essa janela pode ficar aberta ao mesmo tempo que o seu Chrome normal.

## O JSON gerado

```json
{
  "curso": "Formação Node",
  "aulas": [
    {"ordem": 1, "titulo": "Boas-vindas", "url": "https://vz-xxx.b-cdn.net/<id>/playlist.m3u8?...",
     "duracao": "00:05:10", "modulo": "Módulo 1", "tipo": "hls",
     "cabecalhos": {"Referer": "https://iframe.mediadelivery.net/embed/...", "User-Agent": "...", "Cookie": "..."}}
  ]
}
```

Aulas sem link (bloqueadas ou sem playlist) ficam fora do JSON, com a ordem original preservada, e são listadas no
final para repetir com `--aulas`. O arquivo contém cookies da sua sessão: não compartilhe e apague depois de importar.

## Testes

```
cd tools/course-scraper && npm test
```

Os testes de ponta a ponta sobem um curso falso (lista de botões com duração, sem links, URL muda por aula) e um
player em outra origem que só entrega a playlist com o Referer do player, como a Bunny. Eles usam o Chrome instalado,
ou o Chromium indicado em `COURSE_SCRAPER_CHROMIUM`.

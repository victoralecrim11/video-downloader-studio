# Video Downloader Studio

[![CI](https://github.com/victoralecrim11/video-downloader-studio/actions/workflows/course-studio-ci.yml/badge.svg)](https://github.com/victoralecrim11/video-downloader-studio/actions/workflows/course-studio-ci.yml)
![Linux x64](https://img.shields.io/badge/Linux-x64-FCC624)
![Windows x64](https://img.shields.io/badge/Windows-x64-0078D4)
![.NET](https://img.shields.io/badge/.NET-10-512BD4)
![C%23](https://img.shields.io/badge/C%23-WPF%20%2F%20Avalonia-512BD4)
[![Licença MIT](https://img.shields.io/badge/Licen%C3%A7a-MIT-green)](LICENSE)

Anteriormente **Course Downloader Studio**. A identidade pública mudou, mas os nomes técnicos dos executáveis, pacotes, diretórios de dados e do host nativo foram preservados para compatibilidade.

Aplicação desktop em **C# / .NET 10 / WPF (Windows) e Avalonia (Linux)** para baixar vídeos autorizados (HLS, DASH, arquivos diretos, YouTube e outros sites), organizar bibliotecas de aulas, compilar vídeos por módulo ou curso e publicar mídias próprias ou licenciadas no YouTube. Tem interface em português, temas claro e escuro e captura de cursos independente de extensões. A extensão externa continua disponível opcionalmente para Chrome, Edge, Chromium e Firefox (variante sem assinatura).

## Interface

### Windows (WPF)

![Biblioteca no Windows](docs/screenshots/windows-dark-library.png)

![Configurações no Windows](docs/screenshots/windows-dark-settings.png)

### Linux (Avalonia)

A edição Linux tem as mesmas abas. As capturas das duas interfaces são geradas pelos testes do CI com dados sintéticos; as mais recentes ficam nos artefatos [Windows](https://github.com/victoralecrim11/video-downloader-studio/actions/workflows/course-studio-ci.yml) e [Linux](https://github.com/victoralecrim11/video-downloader-studio/actions/workflows/course-studio-linux.yml).

## Funcionalidades

| Área | Recursos |
| --- | --- |
| Biblioteca | Importação TXT, CSV e JSON (no Windows, também arrastando o arquivo), com remoção de links repetidos; edição em lote de títulos e módulos; organização e renomeação de MP4 locais. A tabela é preservada ao fechar e atualizar o Studio. |
| Captura de cursos | **Capturar vídeos pelo navegador** lê a lista de aulas e os módulos no Chrome ou Edge já aberto com o seu login (ou numa janela própria em Chrome, Edge, Firefox do Playwright, Opera, Brave, Vivaldi e Chromium) e traz os links prontos para baixar. Requer Node.js 20 ou mais novo, sem instalação de extensão. No Firefox, o perfil persistente do Playwright é separado do Firefox instalado. |
| Downloads | Fila simultânea configurável, progresso, velocidade, tempo restante, pausa, cancelamento e limpeza de temporários concluídos. HLS com até 16 conexões por aula. Subpastas por módulo são opcionais. |
| Segundo plano | Fechar a janela durante uma captura, uma detecção, um download ou um envio não interrompe o trabalho: o Studio continua com um ícone perto do relógio, de onde você o reabre ou encerra. Abrir o programa de novo também traz as janelas de volta. A janela de captura é independente: minimizar o Studio não a minimiza. Em ambiente Linux sem ícones perto do relógio, as janelas são só minimizadas. |
| Várias pastas ao mesmo tempo | O botão **Nova janela** abre outra janela com lista, pasta de destino, downloads, captura de curso e fila do YouTube próprios, enquanto as outras continuam trabalhando. Duas janelas não gravam na mesma pasta ao mesmo tempo. |
| Ao vivo | Detecta playlists HLS ao vivo (sem `#EXT-X-ENDLIST`), manifestos DASH ao vivo (`.mpd` com `type="dynamic"`) e lives do YouTube em andamento; grava em tempo real com N_m3u8DL-RE ou yt-dlp e salva com **Parar e salvar** ou quando a live termina. Veja [docs/LIVE-RECORDING.md](docs/LIVE-RECORDING.md). |
| Outros sites | Na aba **YouTube e sites**, cole a página de um vídeo ou playlist de outro site (Vimeo, Twitch, Dailymotion e os demais suportados pelo [yt-dlp](https://github.com/yt-dlp/yt-dlp)); o yt-dlp acha o vídeo e baixa direto, sem precisar capturar o `.m3u8` com a extensão. Links de página colados na biblioteca (TXT/CSV/JSON) também vão para o yt-dlp, inclusive lives (gravadas com **Parar e salvar**). Conteúdo com DRM continua fora de escopo. |
| Compilação | MP4 por vídeo, um MP4 por módulo ou um MP4 do curso, sem deixar aulas soltas na pasta (há a opção de mantê-las). Aulas compatíveis são unidas sem recodificar; só as diferentes são convertidas, com o chip de vídeo Intel (Quick Sync) quando existe. |
| Formatos | Arquivo por aula em MP4 (padrão), MKV, WebM ou só áudio em MP3, M4A e Opus, com a mesma regra no Windows e no Linux. |
| Vídeos de qualquer página | **Detectar vídeos de uma página** abre o endereço no navegador e lista os vídeos conforme você reproduz (HLS, DASH, arquivo direto e ao vivo), com escolha de qualidade. Quando a página mostra a lista do curso, lê antes os módulos e as aulas de cada um e atribui cada vídeo por ela; sem módulos na página, avisa. Os marcados entram na tabela, prontos para baixar. Requer Node.js 20 ou mais novo, sem extensão. |
| Extensão externa (opcional) | Video Downloader Capture <!-- extensao:inicio -->0.5.1<!-- extensao:fim --> para Chrome/Edge e Firefox (variante de teste sem assinatura); detecção automática dos vídeos da página, com escolha de qualidade e download direto em MP4 pelo navegador (HLS, ao vivo e arquivo direto); leitura da estrutura do curso (módulos, títulos e links das aulas, pelo JSON embutido na página ou pela lista de links) com captura guiada: cada playlist capturada entra na aula aberta, uma por aula, na ordem do curso, com botão para abrir a próxima aula pendente; identificação de playlists HLS/DASH e arquivos de vídeo e áudio autorizados (também por Content-Type, sem depender da extensão do link), repasse de Referer, Origin, User-Agent e Cookie ao Studio, escolha do formato do download (MP4, MKV, WebM, MP3, M4A, Opus), cadastro manual de origens permitidas nas configurações, diagnóstico de frames, cache local de 24h de inatividade, exportação TXT/JSON e envio ao Studio via Native Messaging. Não tem aba própria no Studio: quando uma lista chega, o botão **Ver lista recebida** aparece em **Biblioteca e Downloads**. |
| YouTube | Consulta e download de vídeos e playlists, inclusive a lista de playlists do canal conectado. Para publicar: OAuth 2.0, upload em lote com três a seis vídeos ao mesmo tempo, conforme a rede, e retomada se a conexão cair ou o computador trocar de rede, progresso e estados de processamento, playlists (criar, ordenar, remover vídeos e excluir playlist), seleção de playlist com busca (digite parte do nome ou do ID), fila persistente com **Limpar tabela**, validação de duração e retomada manual após limites. |
| Persistência | Sessão Google, tabela da biblioteca, histórico de URLs e fila de uploads protegidos por DPAPI no Windows ou Secret Service/AES-GCM no Linux; preferência de tema salva localmente. |

## Instalação rápida

A versão estável atual é publicada em [GitHub Releases](https://github.com/victoralecrim11/video-downloader-studio/releases/latest) (<!-- versao:inicio -->v1.1.127 em 02/01/2027<!-- versao:fim -->). Cada release traz:

| Asset | Para quem |
| --- | --- |
| `video-downloader-studio-win-x64-single.exe` | Windows x64, executável único (recomendado). |
| `video-downloader-studio-win-x64-multi.zip` | Windows x64, executável e dependências numa pasta. |
| `video-downloader-studio-linux-x64.pkg.tar.zst` | Arch/CachyOS e derivados. |
| `video-downloader-studio-linux-amd64.deb` | Debian, Ubuntu, Kubuntu, Linux Mint. |
| `video-downloader-studio-linux-x64-single` / `.tar.gz` | Qualquer Linux x86_64, portátil. |
| `video-downloader-capture-chrome-edge.zip` | Extensão para Chrome/Edge/Chromium. |
| `video-downloader-capture-firefox-unsigned.zip` | Variante Firefox para teste temporário; instalação permanente requer assinatura Mozilla. |
| `THIRD-PARTY-NOTICES.zip`, `SHA256SUMS.txt` | Avisos de licenças e hashes. |

Não há asset RPM na release: no Fedora, instale pelo repositório DNF abaixo. No Linux, o jeito mais simples de instalar **e atualizar por comando** é o repositório assinado (seção seguinte). No Windows e no Linux portátil, o botão **Verificar atualizações** (aba Configurações) baixa e aplica a nova versão.

Na aba **Configurações**, clique em **Instalar dependências** para obter os motores ausentes após confirmação. A instalação pode exigir direitos administrativos; os motores baixados diretamente são verificados por SHA-256 e ficam na pasta de dados do usuário.

Os motores externos FFmpeg e N_m3u8DL-RE (e o yt-dlp para YouTube e outros sites) não vêm no pacote: veja [PORTABLE.md](docs/PORTABLE.md) no Windows e [LINUX.md](docs/LINUX.md) no Linux. Builds de desenvolvimento ficam nos artefatos do [GitHub Actions](https://github.com/victoralecrim11/video-downloader-studio/actions/workflows/course-studio-ci.yml) e expiram; para uso normal, prefira as releases.

## O que mudou

As cinco versões mais recentes. A lista completa está no [CHANGELOG.md](CHANGELOG.md).

<!-- novidades:inicio -->
### 1.1.127 - 02/01/2027

- Adiciona o segundo plano: fechar a janela durante uma captura, uma detecção, um download ou um envio não interrompe o trabalho, e um ícone perto do relógio reabre ou encerra o Studio ([#144](https://github.com/victoralecrim11/video-downloader-studio/pull/144))
- Corrige a janela de captura, que era minimizada junto com a janela principal ([#144](https://github.com/victoralecrim11/video-downloader-studio/pull/144))
- Melhora a abertura do programa: abrir o Studio de novo mostra o que já está aberto ([#144](https://github.com/victoralecrim11/video-downloader-studio/pull/144))
- Melhora a estabilidade dos testes da captura no Windows ([#145](https://github.com/victoralecrim11/video-downloader-studio/pull/145))

### 1.1.125 - 02/01/2027

- Melhora o tempo de publicação: os testes da captura rodam em paralelo e a versão nova sai mais cedo depois de cada mudança ([#143](https://github.com/victoralecrim11/video-downloader-studio/pull/143))

### 1.1.124 - 02/01/2027

- Corrige a detecção de vídeos, que voltava ao começo depois de terminar ([#142](https://github.com/victoralecrim11/video-downloader-studio/pull/142))
- Corrige o navegador, que passava para a frente do Studio durante a detecção e a captura de cursos ([#142](https://github.com/victoralecrim11/video-downloader-studio/pull/142))
- Melhora o botão Parar da detecção: os vídeos já encontrados continuam na lista, prontos para adicionar à tabela ([#142](https://github.com/victoralecrim11/video-downloader-studio/pull/142))
- Adiciona o botão Detectar de novo quando a detecção termina ou é parada ([#142](https://github.com/victoralecrim11/video-downloader-studio/pull/142))
- Renomeia o botão de captura para "Capturar vídeos pelo navegador" ([#141](https://github.com/victoralecrim11/video-downloader-studio/pull/141))
- Melhora a edição em lote, com instruções mais claras, exemplo de títulos no campo e aviso de quantos títulos faltam ou sobram ([#140](https://github.com/victoralecrim11/video-downloader-studio/pull/140))
- Melhora o "Distribuir módulos" da edição em lote no Linux, que já abre dividido pela quantidade de vídeos por módulo ([#140](https://github.com/victoralecrim11/video-downloader-studio/pull/140))

### 1.1.121 - 02/01/2027

- Renomeia os botões para "Pausar download" e "Retomar download" ([#139](https://github.com/victoralecrim11/video-downloader-studio/pull/139))

### 1.1.120 - 01/01/2027

- Adiciona em "Distribuir módulos" a divisão de todos os vídeos pelo número de módulos do curso ([#138](https://github.com/victoralecrim11/video-downloader-studio/pull/138))
- Corrige o botão "Cancelar" desalinhado na janela "Distribuir módulos" no Linux ([#138](https://github.com/victoralecrim11/video-downloader-studio/pull/138))
- A detecção de vídeos identifica os módulos do curso em qualquer formato de página, inclusive os que só aparecem ao clicar. ([#137](https://github.com/victoralecrim11/video-downloader-studio/pull/137))
- A quantidade de aulas não aparece mais colada ao nome do módulo. ([#137](https://github.com/victoralecrim11/video-downloader-studio/pull/137))
- Troca "aula" por "vídeo" nos textos do Studio, no Windows e no Linux ([#136](https://github.com/victoralecrim11/video-downloader-studio/pull/136))
<!-- novidades:fim -->

## Visualização das tabelas

Nas abas Biblioteca e Downloads e YouTube Studio, em Windows e Linux, use **Expandir tabela** para ocultar as configurações, **Restaurar configurações** para voltar ao modo normal e **Ocultar tabela / Mostrar tabela** para recolher completamente a área de vídeos, liberando espaço para as configurações. A tabela tem rolagem própria; **Acompanhar vídeo ativo** é opcional. As abas e os principais controles têm ajuda ao passar o mouse. Para trocar de aba pelo teclado, como no navegador, use **Ctrl + número** (1 é a primeira aba, na ordem em que aparecem), **Ctrl+9** para a última e **Ctrl+Tab** / **Ctrl+Shift+Tab** para a próxima e a anterior; servem os números de cima e os do teclado numérico, com o Num Lock ligado. Os botões têm espaçamento e cores por finalidade; os contadores usam indicadores coloridos com rótulos. Essas ações não removem itens nem interrompem operações.

## Como utilizar

1. Na aba **Biblioteca e Downloads**, importe uma lista autorizada (no Windows, também arrastando o TXT, CSV ou JSON do Explorador para a janela) ou escolha a pasta dos MP4 para detectá-los. O último destino é salvo por usuário e restaurado entre releases e builds portáteis.
2. Defina o curso, os módulos, a pasta de destino e o formato de saída.
3. Confirme a autorização e inicie os downloads; para arquivos locais, utilize **Unir vídeos existentes**.
4. Para cursos, use **Capturar vídeos pelo navegador**; para vídeos do YouTube, cole o link na aba **YouTube e sites**. Opcionalmente, use a aba **YouTube Studio** para enviar vídeos cuja publicação você esteja autorizado a realizar.

Exemplo de lista TXT (URLs ilustrativas):

```text
001 - Introdução | https://example.com/a.m3u8
002 - Fundamentos | https://example.com/b.m3u8
```

## Instalar e atualizar por comando no Linux

Os repositórios assinados Pacman, APT e DNF estão publicados em https://victoralecrim11.github.io/video-downloader-studio/ e recebem cada release estável automaticamente. Configure uma vez (como usuário normal, não root) com o fingerprint da chave `A082E68B63055EDF5AAA062957FFA837E15AB2FA`:

```bash
curl -fsSLO https://raw.githubusercontent.com/victoralecrim11/video-downloader-studio/main/scripts/configure-linux-repository.sh
less configure-linux-repository.sh   # revise antes de rodar
bash configure-linux-repository.sh A082E68B63055EDF5AAA062957FFA837E15AB2FA
```

| Distribuição | Instalar | Atualizar depois |
| --- | --- | --- |
| Arch, CachyOS, Manjaro | `sudo pacman -Syu video-downloader-studio` | `sudo pacman -Syu` |
| Ubuntu 24.04+, Kubuntu, Debian 13, Linux Mint 22/27 | `sudo apt update && sudo apt install video-downloader-studio` | `sudo apt update && sudo apt full-upgrade` |
| Fedora 44 | `sudo dnf install video-downloader-studio` | `sudo dnf upgrade --refresh video-downloader-studio` |

Feche o Studio antes de atualizar pelo terminal. O CI instala o pacote pelos repositórios em contêineres Arch, Debian 13, Ubuntu 24.04, Ubuntu 26.04 e Fedora 44 a cada publicação. Detalhes, versões suportadas e remoção em [Repositórios Linux](docs/LINUX-REPOSITORIES.md).

## Linux (Avalonia)

O projeto Avalonia compartilha o núcleo .NET 10 com a edição WPF do Windows. A versão Linux é usada no dia a dia em CachyOS (KDE) e tem download, gravação ao vivo, compilação, extensão via Native Messaging, histórico protegido e o painel YouTube completo. Consulte o [guia Linux/CachyOS](docs/LINUX.md) para dependências, motores externos e limitações conhecidas.

## Desenvolvimento local

Para WPF: Windows x64, Git, SDK .NET 10, Node.js para os testes da extensão e Python 3 para os testes de release.

```powershell
git clone https://github.com/victoralecrim11/video-downloader-studio.git
cd video-downloader-studio
dotnet build CourseDownloader.sln -c Release
dotnet run --project src/CourseDownloader.Desktop -c Release --no-build
```

### Validação e publicação

```powershell
$env:COURSE_STUDIO_TEST_FFMPEG = (Get-Command ffmpeg.exe -CommandType Application).Source
dotnet run --project tests/CourseDownloader.SmokeTests -c Release --no-build
node --test extensions/course-downloader-capture/worker.test.cjs extensions/course-downloader-capture/diagnostics.test.cjs extensions/course-downloader-capture/advanced-diagnostics.test.cjs extensions/course-downloader-capture/session-status.test.cjs extensions/course-downloader-capture/formats-origins.test.cjs
python -m unittest discover -s tests/release -p "test_*.py"
```

Com o Studio fechado, execute `./scripts/publish-current.ps1` para validar e substituir os dois pacotes em `artifacts/`.

## Estrutura do projeto

```text
video-downloader-studio/
├── src/
│   ├── CourseDownloader.Core/       # Manifestos, fila, motores e compilação
│   ├── CourseDownloader.Desktop/    # Interface WPF e integrações
│   └── CourseDownloader.Avalonia/   # Interface Linux
├── extensions/course-downloader-capture/ # Extensão Chrome/Edge
├── tools/course-scraper/            # Captura de cursos pelo navegador (Node)
├── N_m3u8DL_RE_GUI.Core/            # Leitor de listas em lote do projeto original
├── tests/                           # Núcleo, extensão no navegador e release
├── scripts/                         # Publicação, versão, changelog e registro do host
├── packaging/linux/                 # Pacotes e repositórios Linux
├── docs/                            # Documentação detalhada
├── CHANGELOG.md                     # Histórico de versões
└── CourseDownloader.sln
```

## Documentação

| Guia | Conteúdo |
| --- | --- |
| [Changelog](CHANGELOG.md) | O que mudou em cada versão. |
| [Studio](docs/COURSE-STUDIO.md) | Importação, downloads, módulos, edição e compilação. |
| [Extensão](docs/BROWSER-EXTENSION.md) | Instalação, permissões, Native Messaging e diagnóstico. |
| [Course Scraper (Node)](tools/course-scraper/README.md) | Usado pelo botão **Capturar vídeos pelo navegador** e também pelo terminal: Playwright lê a lista de aulas e captura a playlist de cada aula, gerando o JSON de importação. |
| [Configurar o login Google](docs/GOOGLE-OAUTH.md) | Primeiro uso: criar o cliente OAuth, baixar o JSON e conectar as contas. |
| [YouTube Studio](docs/YOUTUBE-INTEGRATION.md) | OAuth, fila persistente, playlists, limites e recuperação. |
| [Linux / CachyOS](docs/LINUX.md) | Edição Avalonia, dependências e limitações. |
| [Repositórios Linux](docs/LINUX-REPOSITORIES.md) | Instalar e atualizar por pacman, apt ou dnf. |
| [Gravação ao vivo](docs/LIVE-RECORDING.md) | Lives HLS, DASH e YouTube. |
| [Pacotes portáteis](docs/PORTABLE.md) | Download, compilação e atualização dos executáveis. |
| [Atualizações e OAuth](docs/UPDATES.md) | Atualizador interno, login Google reutilizável, releases e changelog. |
| [Componentes de terceiros](docs/THIRD-PARTY.md) | Procedência, licenças e obrigações de redistribuição. |

## Origem e licença

O Video Downloader Studio possui uma solução própria, desenvolvida a partir do projeto [N_m3u8DL-RE GUI](https://github.com/naravid19/N_m3u8DL_RE_GUI), de Narawit. A [documentação original](https://github.com/naravid19/N_m3u8DL_RE_GUI#readme), o histórico Git e a [licença MIT](LICENSE) permanecem como referências. Os motores [N_m3u8DL-RE](https://github.com/nilaoda/N_m3u8DL-RE) e [FFmpeg](https://ffmpeg.org/) possuem licenças próprias; consulte os avisos de terceiros antes de redistribuir binários.

> Use apenas conteúdo autorizado e dispositivos onde a execução seja permitida. A aplicação não contorna DRM nem controles de acesso. A autorização de download não implica autorização de publicação. Não versione credenciais OAuth ou URLs privadas. Integrações dependem das permissões e dos limites das plataformas; testes automatizados não substituem a validação real.

### Atualizações e login Google

O login reutiliza a configuração OAuth protegida; o atualizador consulta as versões oficiais e baixa o pacote compatível após confirmação. Em instalações por pacote no Linux, o botão **Copiar comando de atualização** copia o comando do terminal (pacman, apt ou dnf). Na primeira vez, siga [Configurar o login Google](docs/GOOGLE-OAUTH.md). Consulte [Atualizações e OAuth](docs/UPDATES.md) para a publicação de releases.

Para Linux portátil, prefira o asset `video-downloader-studio-linux-x64-single` da release (um binário ELF x64). Consulte [LINUX.md](docs/LINUX.md) para permissões de execução, motores externos e integração do navegador.

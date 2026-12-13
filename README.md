# Video Downloader Studio

[![CI](https://github.com/victoralecrim11/video-downloader-studio/actions/workflows/course-studio-ci.yml/badge.svg)](https://github.com/victoralecrim11/video-downloader-studio/actions/workflows/course-studio-ci.yml)
![Linux x64](https://img.shields.io/badge/Linux-x64-FCC624)
![Windows x64](https://img.shields.io/badge/Windows-x64-0078D4)
![.NET](https://img.shields.io/badge/.NET-10-512BD4)
![C%23](https://img.shields.io/badge/C%23-WPF%20%2F%20Avalonia-512BD4)
[![Licença MIT](https://img.shields.io/badge/Licen%C3%A7a-MIT-green)](LICENSE)

Anteriormente **Course Downloader Studio**. A identidade pública mudou, mas os nomes técnicos dos executáveis, pacotes, diretórios de dados e do host nativo foram preservados para compatibilidade.

Aplicação desktop em **C# / .NET 10 / WPF (Windows) e Avalonia (Linux)** para baixar vídeos HLS autorizados, organizar bibliotecas de aulas, compilar vídeos por módulo ou curso e publicar mídias próprias ou licenciadas no YouTube. Inclui uma extensão para Chrome, Edge e Chromium, interface em português e temas claro e escuro.

## Funcionalidades

| Área | Recursos |
| --- | --- |
| Biblioteca | Importação TXT, CSV e JSON; edição em lote de títulos e módulos; organização e renomeação de MP4 locais. |
| Downloads | Fila simultânea configurável, progresso, velocidade, tempo restante, pausa, cancelamento e limpeza de temporários concluídos. |
| Ao vivo | Detecta playlists HLS ao vivo (sem `#EXT-X-ENDLIST`), manifestos DASH ao vivo (`.mpd` com `type="dynamic"`) e lives do YouTube em andamento; grava em tempo real com N_m3u8DL-RE ou yt-dlp e salva com **Parar e salvar** ou quando a live termina. Veja [docs/LIVE-RECORDING.md](docs/LIVE-RECORDING.md). |
| Outros sites | Na aba **YouTube e sites**, cole a página de um vídeo ou playlist de outro site (Vimeo, Twitch, Dailymotion e os demais suportados pelo [yt-dlp](https://github.com/yt-dlp/yt-dlp)); o yt-dlp acha o vídeo e baixa direto, sem precisar capturar o `.m3u8` com a extensão. Links de página colados na biblioteca (TXT/CSV/JSON) também vão para o yt-dlp, inclusive lives (gravadas com **Parar e salvar**). Conteúdo com DRM continua fora de escopo. |
| Compilação | MP4 por aula, um MP4 por módulo ou um MP4 do curso; junção de arquivos existentes com FFmpeg, preservando os originais. |
| Formatos | Arquivo por aula em MP4 (padrão), MKV, WebM ou só áudio em MP3, M4A e Opus, com a mesma regra no Windows e no Linux. |
| Extensão | Video Downloader Capture 0.3.0 para Chrome/Edge; identificação de playlists HLS/DASH e arquivos de vídeo e áudio autorizados (também por Content-Type, sem depender da extensão do link), repasse de Referer, Origin, User-Agent e Cookie ao Studio, escolha do formato do download (MP4, MKV, WebM, MP3, M4A, Opus), cadastro manual de origens permitidas nas configurações, diagnóstico de frames, cache local de 24h de inatividade, exportação TXT/JSON e envio ao Studio via Native Messaging. |
| YouTube | OAuth 2.0, upload em lote, progresso e estados de processamento, playlists (criar, ordenar, remover vídeos e excluir playlist), fila persistente com **Limpar tabela**, validação de duração e retomada manual após limites. |
| Persistência | Sessão Google, histórico de URLs e fila de uploads protegidos por DPAPI no Windows ou Secret Service/AES-GCM no Linux; preferência de tema salva localmente. |

## Instalação rápida

Para Windows, o Studio é portátil x64 e não exige Python nem instalação separada do runtime .NET.

1. Abra o [GitHub Actions](https://github.com/victoralecrim11/video-downloader-studio/actions/workflows/course-studio-ci.yml) e selecione uma execução bem-sucedida da branch `main`.
2. Baixe um dos artefatos abaixo (o GitHub pode solicitar login).
3. Extraia o ZIP e execute `video-downloader-studio-win-x64-single.exe` (single-file) ou `CourseDownloaderStudio.exe` (multi-file).

| Pacote | Formato |
| --- | --- |
| `video-downloader-studio-single-file-win-x64` | Executável único (recomendado). |
| `video-downloader-studio-multi-file-win-x64` | Executável e dependências em uma pasta; mantenha os arquivos juntos. |
| `video-downloader-capture-chrome-edge` | Extensão para instalação local autorizada. |

No Windows, instale os motores externos FFmpeg e N_m3u8DL-RE conforme [PORTABLE.md](docs/PORTABLE.md). O Studio não inclui mais os binários herdados. Para Linux, consulte o [guia CachyOS/Linux](docs/LINUX.md). Para instalações estáveis, utilize [GitHub Releases](https://github.com/victoralecrim11/video-downloader-studio/releases) ou o atualizador interno; os artefatos do Actions expiram.

Consulte o [guia de publicação portátil](docs/PORTABLE.md) para requisitos, atualização e limitações de redistribuição.

## Visualização das tabelas

Nas abas Biblioteca e Downloads e YouTube Studio, em Windows e Linux, use **Expandir tabela** para ocultar as configurações, **Restaurar configurações** para voltar ao modo normal e **Ocultar tabela / Mostrar tabela** para recolher completamente a área de vídeos, liberando espaço para as configurações. A tabela tem rolagem própria; **Acompanhar aula ativa** é opcional. As abas e os principais controles têm ajuda ao passar o mouse. Os botões têm espaçamento e cores por finalidade; os contadores usam indicadores coloridos com rótulos. Essas ações não removem itens nem interrompem operações.

## Como utilizar

1. Na aba **Biblioteca e Downloads**, importe uma lista autorizada ou escolha a pasta dos MP4 para detectá-los. O último destino é salvo por usuário e restaurado entre releases e builds portáteis.
2. Defina o curso, os módulos, a pasta de destino e o formato de saída.
3. Confirme a autorização e inicie os downloads; para arquivos locais, utilize **Unir vídeos existentes**.
4. Opcionalmente, use a aba **Extensão** para receber listas e a aba **YouTube Studio** para enviar vídeos cuja publicação você esteja autorizado a realizar.

Exemplo de lista TXT (URLs ilustrativas):

```text
001 - Introdução | https://example.com/a.m3u8
002 - Fundamentos | https://example.com/b.m3u8
```

## Repositórios de pacotes Linux

O projeto prepara canais assinados Pacman (Arch/CachyOS), APT (Debian/Ubuntu) e DNF (Fedora x86_64). Consulte [Repositórios Linux](docs/LINUX-REPOSITORIES.md) para ativação, instalação e limites de compatibilidade. A publicação depende da configuração da chave e do GitHub Pages.

## Linux (prévia em migração)

O projeto Avalonia compartilha o núcleo .NET 10 e mantém a edição WPF para Windows. Consulte o [guia Linux/CachyOS](docs/LINUX.md) para o pacote experimental, dependências e funcionalidades ainda pendentes. A prévia inclui download, compilação, Native Messaging, histórico protegido e painel YouTube portado; a versão 1.1.0 foi testada no CachyOS com mídia sintética, navegador e host nativo; Google/YouTube e paridade visual foram confirmados pelo mantenedor. A release 1.1.3 foi publicada automaticamente e passou nos testes do binário em CachyOS; a homologação completa do atualizador entre releases ainda está pendente.

## Desenvolvimento local

Para WPF: Windows x64, Git, SDK .NET 10 e Node.js para os testes da extensão.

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
node --test extensions/course-downloader-capture/worker.test.cjs extensions/course-downloader-capture/diagnostics.test.cjs extensions/course-downloader-capture/advanced-diagnostics.test.cjs extensions/course-downloader-capture/session-status.test.cjs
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
├── tests/CourseDownloader.SmokeTests/    # Testes automatizados
├── scripts/                         # Publicação e registro do host
├── docs/                            # Documentação detalhada
└── CourseDownloader.sln
```

## Documentação

| Guia | Conteúdo |
| --- | --- |
| [Studio](docs/COURSE-STUDIO.md) | Importação, downloads, módulos, edição e compilação. |
| [Extensão](docs/BROWSER-EXTENSION.md) | Instalação, permissões, Native Messaging e diagnóstico. |
| [YouTube Studio](docs/YOUTUBE-INTEGRATION.md) | OAuth, fila persistente, playlists, limites e recuperação. |
| [Linux / CachyOS](docs/LINUX.md) | Prévia Avalonia, instalação e limitações. |
| [Pacotes portáteis](docs/PORTABLE.md) | Download, compilação e atualização dos executáveis. |
| [Atualizações e OAuth](docs/UPDATES.md) | Login Google reutilizável e releases. |
| [Componentes de terceiros](docs/THIRD-PARTY.md) | Procedência, licenças e obrigações de redistribuição. |

## Origem e licença

O Video Downloader Studio possui uma solução própria, desenvolvida a partir do projeto [N_m3u8DL-RE GUI](https://github.com/naravid19/N_m3u8DL_RE_GUI), de Narawit. A [documentação original](https://github.com/naravid19/N_m3u8DL_RE_GUI#readme), o histórico Git e a [licença MIT](LICENSE) permanecem como referências. Os motores [N_m3u8DL-RE](https://github.com/nilaoda/N_m3u8DL-RE) e [FFmpeg](https://ffmpeg.org/) possuem licenças próprias; consulte os avisos de terceiros antes de redistribuir binários.

> Use apenas conteúdo autorizado e dispositivos onde a execução seja permitida. A aplicação não contorna DRM nem controles de acesso. A autorização de download não implica autorização de publicação. Não versione credenciais OAuth ou URLs privadas. Integrações dependem das permissões e dos limites das plataformas; testes automatizados não substituem a validação real.

### Atualizações e login Google

O login reutiliza a configuração OAuth protegida; o atualizador consulta as versões oficiais e baixa o pacote compatível após confirmação. Consulte [Atualizações e OAuth](docs/UPDATES.md) para configuração inicial e publicação de releases.

Para Linux portátil, prefira o artefato `video-downloader-studio-single-file-linux-x64` (um binário ELF x64). Consulte [LINUX.md](docs/LINUX.md) para permissões de execução, motores externos e integração do navegador.

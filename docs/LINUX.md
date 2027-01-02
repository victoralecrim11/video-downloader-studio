# Linux — edição Avalonia

A edição Linux usa .NET 10 e Avalonia 11.3.12 e compartilha o CourseDownloader.Core com a edição WPF do Windows: downloads, união e formatos seguem as mesmas regras.

## Recursos

| Recurso | Situação no Linux |
| --- | --- |
| Importação TXT, CSV, JSON e texto | Disponível; arrastar arquivos para a janela é só no Windows |
| Capturar vídeos pelo navegador | Disponível; requer Node.js 20 ou mais novo ([guia](COURSE-STUDIO.md#capturar-vídeos-pelo-navegador)) |
| Biblioteca, edição em lote, módulos e tabela preservada | Disponível |
| Downloads simultâneos, pausa individual, progresso, velocidade e restante | Disponível |
| Gravação ao vivo HLS, DASH e YouTube | Disponível ([guia](LIVE-RECORDING.md)) |
| MP4 por módulo ou curso e temas claro/escuro | Disponível |
| Extensão, Native Messaging e histórico protegido | Disponível |
| YouTube Studio: contas, fila e playlists | Disponível |
| Pacotes Arch, DEB e binário portátil | Publicados em cada release |
| Repositórios Pacman, APT e DNF (RPM) | Publicados desde a v1.1.25 ([guia](LINUX-REPOSITORIES.md)) |
| AppImage | Só pelo script de empacotamento; fora das releases |
| Flatpak e Snap | Não implementados |

O Studio salva a tabela da biblioteca, as URLs de downloads concluídos, a sessão OAuth e as filas somente em armazenamento protegido. O cofre Secret Service guarda a chave AES-256-GCM; os dados cifrados ficam em ~/.local/share/CourseDownloaderStudio/avalonia-linux (ou XDG_DATA_HOME). Não há fallback para texto puro. A opção de renomear/mover arquivos em lote deve ser marcada explicitamente. Avalonia 11 utiliza X11; no KDE Wayland, precisa de XWayland. Validação automatizada em hardware CachyOS realizada em 10/12/2026: pacote 1.1.0-1, KDE Wayland/XWayland a 1920 × 1080 e escala 100%; pacman -Qk encontrou 248 arquivos, nenhum ausente. O comando `course-downloader-studio --verify-ui` retornou 0, com importação, progresso, tema, detecção de motores, persistência cifrada e estados de upload sintéticos. A confirmação de integração Google/YouTube e paridade visual foi fornecida posteriormente pelo mantenedor.

## CachyOS / Arch Linux x86_64

1. Instale o FFmpeg pelos repositórios da distribuição: `sudo pacman -S --needed ffmpeg libsecret jq xorg-xwayland ttf-dejavu`. Se usa KDE Wayland, confirme que XWayland está disponível.
2. Obtenha o motor N_m3u8DL-RE para Linux x64 na [página oficial de releases](https://github.com/nilaoda/N_m3u8DL-RE/releases), conferindo a procedência. Extraia o binário e permita a execução (`chmod +x N_m3u8DL-RE`). Em Configurações > Instalar dependências, o Studio pode instalar motores ausentes após confirmação. FFmpeg/FFprobe usam o gerenciador de pacotes e podem exigir autorização administrativa; N_m3u8DL-RE e yt-dlp são obtidos das releases upstream com SHA-256. Na aba Biblioteca e Downloads, expanda Configurações do curso e download > Motores e opções avançadas e clique em Verificar motores. Deixe os campos vazios para localizar automaticamente N_m3u8DL-RE, n-m3u8dl-re, n_m3u8dl-re ou N-m3u8DL-RE e ffmpeg no PATH. Se instalado via AUR, confira o nome com `pacman -Ql n-m3u8dl-re-bin | grep /usr/bin/`. Um caminho absoluto explícito tem prioridade e precisa apontar para um arquivo executável.
3. Baixe de [GitHub Releases](https://github.com/victoralecrim11/video-downloader-studio/releases/latest) o binário avulso `video-downloader-studio-linux-x64-single` ou o pacote Arch, que termina em `.pkg.tar.zst`. Para instalar e atualizar por comando, use os [repositórios Linux](LINUX-REPOSITORIES.md). Builds de teste ficam nos artefatos do [workflow Linux](https://github.com/victoralecrim11/video-downloader-studio/actions/workflows/course-studio-linux.yml) e expiram.

```bash
chmod +x video-downloader-studio-linux-x64-single
./video-downloader-studio-linux-x64-single
```

O binário é um ELF Linux x86_64, não um .exe de Windows e não um AppImage. O runtime .NET está incluído; bibliotecas nativas podem ser extraídas automaticamente em cache pelo runtime. FFmpeg, N_m3u8DL-RE e dependências gráficas do sistema continuam externos. Não é necessário instalar o SDK .NET. Use Configurações > Salvar avisos de licenças para exportar os avisos incorporados. O atualizador reconhece o binário single-file e preserva backup ao substituir o arquivo. Não renomeie o binário se pretende usar a instalação automática.

Como alternativa, o TAR.GZ da release traz o mesmo executável único, a documentação e o script Native Messaging, sem DLLs externas:

```bash
tar -xzf video-downloader-studio-linux-x64.tar.gz
cd CourseDownloaderStudio-linux-x64-preview
./CourseDownloaderStudio.Avalonia
```

O pacote é self-contained para o runtime .NET, mas depende das bibliotecas gráficas e de sistema da distribuição. É necessária pelo menos uma família de fontes instalada (por exemplo, ttf-dejavu no Arch ou fonts-dejavu-core no Debian). Fontconfig sozinho não fornece fontes. Os pacotes nativos declaram essa dependência; tar.gz e AppImage dependem das fontes do sistema. Os motores externos não são redistribuídos. O binário avulso não precisa de arquivos auxiliares ao lado. O TAR.GZ inclui documentação e script de registro do navegador; mantenha-os se usar esses recursos. Para instalar a atualização, extraia em uma pasta nova, feche a versão antiga e substitua a pasta anterior, sem apagar vídeos ou configurações pessoais.

## Desenvolvimento

Na branch `main`, com SDK .NET 10 instalado:

```bash
dotnet build src/CourseDownloader.Avalonia -c Release
dotnet run --project src/CourseDownloader.Avalonia -c Release --no-build
COURSE_STUDIO_TEST_FFMPEG="$(command -v ffmpeg)" dotnet run --project tests/CourseDownloader.SmokeTests -c Release
bash scripts/publish-linux.sh
```

Para teste de abertura com servidor X virtual: `VERIFY_LINUX_UI=1 bash scripts/publish-linux.sh` (requer xvfb-run e xauth). O CI testa o núcleo e MP4 sintéticos com FFmpeg, abre a janela e valida importação, progresso, tema, seleção de playlist, histórico e persistência de sessão com credenciais fictícias. Um teste separado usa Secret Service e protocolo Native Messaging com dados sintéticos. Não faz downloads reais nem usa contas Google.

Em janelas baixas (1000×600 ou o mínimo de 760×560), a Biblioteca e o YouTube Studio mantêm a tabela com pelo menos 150 DIP e as ações fixas (baixar, pausar, enviar, cancelar) sempre visíveis; as configurações e a barra de ferramentas passam a rolar numa área própria, com barra de rolagem visível. O `--verify-ui` mede esses dois tamanhos.

## Cofre e YouTube

No KDE Plasma, habilite e desbloqueie o serviço de segredos (KWallet com suporte a org.freedesktop.secrets, ou um Secret Service compatível). O comando /usr/bin/secret-tool deve estar disponível na sessão gráfica. A aplicação não solicita senha do cofre diretamente. Sem o serviço, a persistência de URLs e credenciais fica indisponível; não apague o cofre para tentar reparar uma sessão. A edição WPF usa DPAPI; credenciais antigas do Windows não são transferidas ao Linux.

Se a chave se perder (sistema reinstalado com a mesma pasta pessoal, chaveiro trocado ou pasta de dados copiada de outro computador), as contas salvas não podem mais ser abertas. Ao clicar em Conectar com Google ou Configurar OAuth (.json), o Studio explica a causa e oferece **Recomeçar**: os arquivos que não abrem vão para `~/.local/share/CourseDownloaderStudio/avalonia-linux-anterior-<data>`, sem serem apagados, e basta importar o JSON e autorizar as contas de novo. Com o chaveiro só bloqueado, o Studio pede o desbloqueio e não oferece recomeçar.

Na aba YouTube Studio, clique em Conectar com Google. Na primeira conexão sem cliente incorporado ou salvo, use Configurar OAuth (.json) uma vez, com o arquivo criado em [Configurar o login Google](GOOGLE-OAUTH.md); pode reutilizar o mesmo JSON OAuth desktop do Windows (não transfira arquivos DPAPI). Desbloqueie o cofre Linux se solicitado, confirme a conta no navegador e revise os vídeos, direitos, público infantil e playlist antes de enviar. A sessão e fila ficam separadas por canal; os limites oficiais permanecem aplicáveis. Nenhum upload ocorre automaticamente na abertura. O comportamento segue o [guia YouTube](YOUTUBE-INTEGRATION.md). Os tokens de teste continuam sujeitos às políticas do Google.

## Extensão e Native Messaging

Instale a extensão Chrome/Chromium/Edge a partir do repositório autorizado; copie seu ID na página de extensões. Para o pacote portátil extraído em uma pasta estável:

```bash
bash register-native-host-linux.sh chromium ID_DA_EXTENSAO "$(realpath ./CourseDownloaderStudio.Avalonia)"
```

Troque chromium por chrome ou edge conforme o navegador. O script registra somente a origem informada, na configuração local do usuário. Não contorna políticas de navegador ou sandbox. Para DEB/Arch, o executável fica em /opt/course-downloader-studio/CourseDownloaderStudio.Avalonia e o script no mesmo diretório. Para AppImage, prefira a instalação portátil estável para Native Messaging; a montagem temporária do AppImage não é um caminho de host persistente. Teste a conexão na extensão, envie a lista e clique em Ver lista recebida, botão que aparece em Biblioteca e Downloads quando ela chega. A exportação TXT/JSON manual permanece disponível. Consulte o [guia da extensão](BROWSER-EXTENSION.md) para instalação, cache, atualização e diagnóstico.

## Empacotamento

Com o tar.gz confiável produzido pelo script de publicação, em um checkout da branch:

```bash
bash scripts/package-linux.sh arch artifacts/video-downloader-studio-linux-x64-preview.tar.gz
bash scripts/package-linux.sh deb artifacts/video-downloader-studio-linux-x64-preview.tar.gz
APPIMAGETOOL=/caminho/appimagetool bash scripts/package-linux.sh appimage artifacts/video-downloader-studio-linux-x64-preview.tar.gz
```

Arch requer base-devel/makepkg, dependências instaladas e usuário não root. DEB requer dpkg-deb. AppImage requer appimagetool oficial e bibliotecas de sistema compatíveis. Os formatos não incluem FFmpeg nem N_m3u8DL-RE. Consulte os artefatos gerados e aprovados pelo CI; scripts não equivalem a pacote testado.

## Pendências e limitações

- A captura em plataformas externas depende de cada site e precisa ser conferida em conteúdo autorizado. Em CachyOS, os testes de mídia sintética, Chrome e host nativo passaram na versão 1.1.0; o mantenedor confirmou Google/YouTube e paridade visual.
- Consolidar o código dos serviços YouTube atualmente portado para as duas interfaces, e revisar a redistribuição de dependências.
- Flatpak e Snap não estão implementados. Em distribuições sem repositório próprio (openSUSE, RHEL/Alma/Rocky, Ubuntu 22.04), use o binário portátil, que se atualiza pelo botão Verificar atualizações.

Use apenas vídeos autorizados. A autorização para baixar não implica autorização para publicar. Nenhuma proteção ou política da máquina deve ser contornada.

## Interface da biblioteca

A tabela de aulas tem colunas de ordem, nome, módulo, URL opcional, situação, progresso, velocidade e restante. As opções avançadas e de edição ficam recolhidas por padrão; a área de configurações tem altura limitada e rolagem. Expandir tabela oculta essa área. A seleção múltipla por linhas permanece disponível. A tabela tem rolagem própria; Acompanhar vídeo ativo é opcional. Colar links e títulos oferece Importar TXT e Adicionar à biblioteca, com editor ampliado. Feche o Studio antes de atualizar e confirme que executou o binário da versão instalada.

A aba Configurações reúne o atualizador por releases e as dependências; veja [Atualizações e OAuth](UPDATES.md). O caminho `/opt/course-downloader-studio`, o comando antigo e os diretórios de dados continuam compatíveis.

Cada merge na main gera uma release depois dos testes. O que mudou em cada versão está no [changelog](../CHANGELOG.md).

A publicação local requer Python 3 para gerar THIRD-PARTY-NOTICES.zip com o inventário e os textos de licença da build. O ZIP acompanha o TAR.GZ e os pacotes derivados, ao lado de CourseDownloaderStudio.Avalonia. Em instalações Arch/DEB, consulte /opt/course-downloader-studio/THIRD-PARTY-NOTICES.zip. A inclusão do AppImage em releases oficiais continua opcional, pendente da revisão de seu runtime.

Para Native Messaging com o binário avulso, obtenha o script register-native-host-linux.sh do checkout confiável ou do TAR.GZ da mesma versão e informe o caminho absoluto do binário single-file. Não registre um caminho temporário.

### Detecção de vídeos e persistência do destino

Escolha a pasta em Procurar, ou digite o caminho absoluto e pressione Enter ou saia do campo. Com a biblioteca vazia, os MP4 não vazios são carregados automaticamente em ordem numérica. A pasta do curso pode ser identificada sem nome previamente preenchido; se só houver vídeos nas subpastas, o Studio pergunta se deve carregar todas, cada uma como um módulo. Arquivos ocultos de trabalho, compilados e links simbólicos não são importados. Se já houver lista importada, apenas correspondências exatas são marcadas; a lista não é substituída automaticamente. Use Carregar MP4 da pasta para recarregar explicitamente. Não há monitoramento contínuo do sistema de arquivos.

O último destino, modo direto e nome do curso ficam em `~/.local/share/CourseDownloaderStudio/library-destination.json` (ou XDG_DATA_HOME). O caminho permanece mesmo se a pasta estiver temporariamente indisponível. Não depende da versão, do diretório do executável ou do cache de atualizações; não contém URLs nem OAuth. Para redefinir a preferência, feche o Studio e remova somente esse arquivo. A pasta não é criada ou apagada pela descoberta.

### Downloads simultâneos

O seletor oferece 1, 2, 3, 4, 6, 8, 16, Ilimitado e Personalizado (qualquer inteiro positivo), com padrão 2. O modo Ilimitado não usa um semáforo de limite da fila, assim como no Windows. Acima de 8 ou em Ilimitado, confirme o aviso de concorrência alta. Pausa, retomada e cancelamento continuam funcionando; limites do servidor, da rede e da máquina permanecem válidos.

Cada aula HLS usa até 16 conexões ao mesmo tempo com 1 ou 2 downloads simultâneos, e menos conforme o número sobe (mínimo 4, cerca de 32 no total por janela). Se o servidor recusar tantas conexões no meio da aula, o Studio continua com 4 a partir do que já baixou.

### Pausa do YouTube

Muitos pedidos seguidos fazem o YouTube recusar a rede inteira por um tempo, com o pedido de confirmar que não é um robô. Para evitar isso, os vídeos do YouTube começam com 6 segundos de intervalo, somando todas as janelas. Se a recusa acontecer, as aulas mostram **Pausado até HH:mm** e a fila continua sozinha depois de 15, 30 e 60 minutos, testando um vídeo por vez. Se o YouTube recusar depois das três esperas, os vídeos que faltam falham com o motivo; clique em Baixar mais tarde para baixar só eles. O Studio não usa cookies nem a sua conta nesses downloads.

### Várias pastas ao mesmo tempo

Clique em **Nova janela**, no cabeçalho, para baixar outro curso em outra pasta enquanto a janela atual continua baixando. Cada janela tem lista, pasta de destino, fila, pausa e cancelamento próprios, e o título mostra a pasta escolhida. O limite de downloads simultâneos vale para cada janela: duas janelas com limite 2 baixam até 4 aulas ao mesmo tempo.

A nova janela começa vazia. Se a janela de origem usa a própria pasta do curso, a nova sugere a pasta acima dela; escolha outra em Procurar. O Studio recusa iniciar um download, união ou renomeação numa pasta que outra janela está usando. Fechar a principal fecha as extras; se alguma ainda estiver baixando, capturando ou enviando, o Studio avisa e mantém tudo aberto.

Cada janela também tem:

- **Captura de curso própria.** Duas janelas capturam ao mesmo tempo. Com o Chrome ou o Edge já aberto, a segunda captura usa outra aba do curso dela ou abre uma janela nova do navegador, com o mesmo login; nunca a aba da primeira. Sem o navegador já aberto, a segunda usa um perfil separado: se a plataforma pedir login, entre uma vez nele.
- **YouTube Studio próprio**, com as mesmas contas salvas e uma fila de envio por janela. A fila da janela 2 volta quando você abrir a janela 2 de novo. O mesmo arquivo não é enviado por duas janelas na mesma sessão.

As atualizações e as dependências valem para o Studio inteiro: o botão Atualizações de uma janela extra abre as Configurações da principal. A pasta lembrada para a próxima abertura também é a da principal.

### Edição de títulos e tema claro

Em Edição em lote, selecione as aulas desejadas, marque Trocar só nos vídeos selecionados na tabela (ou desmarque para todos), e use Importar TXT para aplicar um título por linha imediatamente. A quantidade deve corresponder exatamente às aulas; arquivos locais só são renomeados se a opção explícita estiver marcada. O editor e Aplicar títulos continuam disponíveis para colagem manual. Uma linha acima dos botões mostra quantos títulos faltam ou sobram. Distribuir módulos, nessa mesma seção, abre a prévia já dividida pelo campo Vídeos por módulo; o botão de mesmo nome na barra abre na atribuição manual. A aba YouTube e sites usa a paleta do Studio e uma tabela com seleção múltipla e rolagem vertical/horizontal. O tema claro usa cinza-azulado suave, texto escuro e bordas de maior contraste.

### Fontes de vídeo e aba YouTube e sites

A biblioteca aceita URLs HTTP(S) de HLS (.m3u8), DASH (.mpd) e arquivos MP4, WebM, MKV, MOV, AVI, M4V, TS, MPEG/MPG. Também aceita arquivos de áudio, vídeos do YouTube e páginas de outros sites suportados pelo yt-dlp. O padrão é MP4, e o formato pode ser trocado em Arquivo de cada vídeo; vídeo H.264 e áudio AAC são copiados sem recodificar. Instale FFmpeg com encoder libx264. HLS mantém o motor N_m3u8DL-RE; para YouTube e outros sites, instale o yt-dlp pelo botão Instalar dependências ou pelo gerenciador da distribuição. A aba YouTube e sites consulta metadados públicos de até 5000 vídeos por playlist (acima disso lista os primeiros 5000 e avisa), permite selecionar um ou vários e importar somente a seleção à biblioteca. Confira o destino e marque a autorização antes de baixar. Com um canal conectado, também lista as playlists dele, inclusive particulares; a consulta não garante que vídeos particulares possam ser baixados. Não contorna DRM nem controles de acesso. O limite de velocidade atual é exclusivo do HLS. A barra principal oferece os modos MP4 por vídeo, MP4 único por módulo ou MP4 único do curso, com qualidade de compilação 1080p/720p. Os MP4 individuais são preservados. Use Unir vídeos existentes para a seleção ou a lista completa. Remover selecionados exclui somente linhas; Abrir pasta de destino abre o gerenciador de arquivos. Verificar existentes e Associar por ordem revisam correspondências sem renomear arquivos automaticamente.

### Paridade com Windows

A janela de listas recebidas da extensão, aberta pelo botão Ver lista recebida, apresenta prévia, importação confirmada e remoção explícita de mensagens. Opções avançadas incluem limite HLS em Mbps e 0–3 tentativas. A concorrência personalizada aceita inteiros positivos. As interfaces mantêm seus controles nativos e armazenamento protegido específico do sistema.

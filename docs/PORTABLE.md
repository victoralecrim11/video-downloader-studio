# Video Downloader Studio - Windows x64 portátil

## Versão em um único EXE (recomendada)
1. Abra a [release mais recente](https://github.com/victoralecrim11/video-downloader-studio/releases/latest).
2. Em Assets, baixe `video-downloader-studio-win-x64-single.exe`. Para conferir o arquivo, compare o SHA-256 com `SHA256SUMS.txt`.
3. Guarde o EXE numa pasta em que você possa gravar, para o atualizador conseguir substituí-lo, e execute. Não há DLLs separadas do Studio para copiar.
4. Em Configurações, clique em **Instalar dependências** para obter os motores ausentes, ou instale-os separadamente.
5. Use apenas em dispositivos autorizados e para conteúdos cujo download seja permitido.

A publicação self-contained inclui o runtime .NET 10 para Windows x64, mas não incorpora os motores. Para instalar à mão, use as fontes oficiais:

- [FFmpeg](https://ffmpeg.org/download.html) — obtenha o executável Windows pela página indicada pelo projeto.
- [N_m3u8DL-RE](https://github.com/nilaoda/N_m3u8DL-RE/releases) — escolha a distribuição Windows x64.
- [yt-dlp](https://github.com/yt-dlp/yt-dlp/releases) — `yt-dlp.exe`, para YouTube e outros sites.

Extraia os executáveis em uma pasta de ferramentas de sua confiança. Adicione essa pasta ao PATH, coloque os executáveis ao lado do Studio, ou defina `COURSE_STUDIO_FFMPEG` e `COURSE_STUDIO_DOWNLOADER` com os caminhos absolutos de `ffmpeg.exe` e `N_m3u8DL-RE.exe`. Reinicie o Studio após alterar variáveis de ambiente. Os caminhos explícitos têm prioridade, seguidos da pasta do aplicativo e do PATH. O Studio não procura executáveis no diretório de trabalho nem baixa motores sem confirmação explícita.

Para uma instalação existente que usava motores embutidos, configure as ferramentas externas antes de trocar de versão. Os dados, credenciais e histórico continuam no diretório local existente. O runtime .NET continua incluído; não é preciso instalar SDK ou Python.

## Instalação assistida

Em Configurações, clique em **Instalar dependências**. Após confirmação, o Studio consulta as releases upstream de N_m3u8DL-RE, FFmpeg (BtbN) e yt-dlp, valida o SHA-256 publicado pelo GitHub e instala os arquivos necessários no diretório de dados do usuário. Não é necessário reiniciar para localizar os motores gerenciados. O tooltip informa que direitos administrativos podem ser necessários.

## Atualizações e validação
Cada merge na main gera uma nova release depois dos testes; o [changelog](../CHANGELOG.md) mostra o que mudou. Builds de teste ficam nos artefatos do [workflow Windows](https://github.com/victoralecrim11/video-downloader-studio/actions/workflows/course-studio-ci.yml). A pipeline exige exatamente um arquivo de saída e executa o bundle em modo --verify-package, confirmando a ausência de motores incorporados e testando a resolução de caminhos externos com arquivos sintéticos, sem baixar vídeos. O SHA-256 do EXE fica no log da publicação. Os artefatos têm retenção de 30 dias.
O atualizador interno consulta somente releases oficiais publicadas; veja [UPDATES.md](UPDATES.md). A publicação oficial continua condicionada à revisão das licenças e avisos dos componentes efetivamente distribuídos. Consulte [THIRD-PARTY.md](THIRD-PARTY.md).

## Compilar localmente (somente se autorizado e com SDK disponível)
Na raiz:
```powershell
./scripts/publish-single-file.ps1
```
A saída padrão é artifacts/CourseDownloaderStudio-single-file. Use um diretório vazio ou informe -OutputDirectory. O comando --verify-package é destinado à validação do pacote limpo, antes de instalar ferramentas externas ao lado do EXE. Use --verify-engines para verificar os comandos de versão dos motores já instalados.
A versão anterior em pasta continua disponível pelo script ./scripts/publish-portable.ps1. Mantenha seus arquivos auxiliares juntos. Não altere restrições de segurança do dispositivo para executar a aplicação.

## Formatos alternativos
A release também traz `video-downloader-studio-win-x64-multi.zip` como alternativa ao EXE único, com o mesmo código e funcionalidades. Os dois scripts de publicação executam o teste de regressão de importação TXT e atualização da barra de progresso WPF antes de aprovar o pacote. O problema de fechamento durante a importação era uma associação TwoWay a uma propriedade somente leitura, não o empacotamento.


## Publicação local e limpeza de versões antigas
Para atualizar ambas as versões locais, feche o aplicativo e execute, na raiz:
    .\scripts\publish-current.ps1
O script compila e valida os dois pacotes em uma pasta temporária antes de substituir as versões atuais em artifacts/CourseDownloaderStudio-single-file e artifacts/CourseDownloaderStudio-multi-file. Remove somente as pastas de publicação antigas conhecidas; não apaga o código-fonte, as pastas de download ou diretórios desconhecidos. Se detectar mídia, links de sistema de arquivos ou um executável em uso, interrompe a substituição para revisão. Se a nova compilação falhar, mantém os pacotes atuais. Não criar novas pastas permanentes com sufixos de correção a cada atualização.

Os scripts de publicação local exigem Python 3 (somente no ambiente de build) para coletar as licenças NuGet. O EXE incorpora o arquivo THIRD-PARTY-NOTICES.zip; em Configurações, use **Salvar avisos de licenças**. O pacote multifile também contém o ZIP ao lado do aplicativo. O usuário final não precisa instalar Python.

A pasta de destino da biblioteca é persistida por usuário em library-destination.json no diretório de dados CourseDownloaderStudio, fora do executável e das pastas de publicação. Trocar de artefato ou atualizar o pacote não redefine o destino.

### Interface Windows

Os controles WPF do Studio usam templates próprios com paleta clara/escura, incluindo dropdowns editáveis, popups, checkboxes, abas e botões. As barras de ações quebram linha e as opções da fila possuem rolagem independente. O CI valida os templates renderizados em 1000×600 e 1280×800 DIP e publica capturas sintéticas das abas no artefato studio-windows-ui-snapshots, sem dados pessoais. O frontend Avalonia Linux é independente, e alterações no projeto WPF também disparam sua pipeline de regressão.

Para consultar vídeos ou playlists públicas ou páginas de outros sites na aba **YouTube e sites**, use **Instalar dependências** ou coloque o yt-dlp.exe da fonte oficial no PATH ou ao lado do Studio, ou configure COURSE_STUDIO_YTDLP com o caminho absoluto. A consulta não baixa mídia; a seleção vai para a biblioteca e exige autorização antes de baixar.

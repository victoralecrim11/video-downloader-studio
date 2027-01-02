# Gravação de transmissões ao vivo

O Studio grava transmissões ao vivo pela mesma fila de downloads, no Windows (WPF) e no Linux (Avalonia).

## Como funciona

1. Ao iniciar a aula, o motor consulta a fonte:
   - **HLS (.m3u8)**: baixa a playlist (e a primeira variante, se for master). Sem `#EXT-X-ENDLIST` e sem `#EXT-X-PLAYLIST-TYPE:VOD`, é ao vivo.
   - **DASH (.mpd)**: baixa o manifesto com os cabeçalhos capturados. `<MPD type="dynamic">` é ao vivo; `type="static"` (ou sem `type`) segue pelo download normal com FFmpeg.
   - **YouTube**: o próprio download usa `--match-filters "!is_live"`. Se o yt-dlp pular o vídeo, o Studio confirma com `--print live_status` e grava; assim um vídeo comum é consultado uma vez só. Lives em andamento entram na importação também dentro de playlists; só as agendadas (`is_upcoming`) ficam de fora.
   - **Outros sites**: páginas suportadas pelo yt-dlp (por exemplo, Twitch) passam pela mesma consulta e são gravadas pelo yt-dlp.
   - Se a consulta falhar, a aula segue pelo download normal.
2. A gravação começa do momento atual (não volta ao início da live):
   - HLS: `N_m3u8DL-RE --live-take-count 3 --live-real-time-merge --live-keep-segments false`, que começa perto da borda ao vivo e grava cada faixa no seu arquivo durante a live (vídeo e áudio separados são juntados com FFmpeg ao salvar, sem recodificar).
   - DASH: o mesmo comando do N_m3u8DL-RE da HLS (ele lê o MPD dinâmico). O N_m3u8DL-RE só é exigido quando a live DASH é detectada; sem ele, a aula falha com uma mensagem pedindo a instalação, e os DASH VOD continuam só com FFmpeg.
   - YouTube: `yt-dlp --hls-use-mpegts --no-part`, também em TS.
3. A linha mostra **● Ao vivo tempo · MB** e a velocidade média da gravação. No Windows, **Parar e salvar** funciona com a linha ou uma célula selecionada; com uma única gravação em andamento, não é preciso selecionar.
4. Uma live em gravação devolve a sua vaga de "Downloads simultâneos": os outros vídeos da playlist continuam baixando enquanto ela grava (a live entra na fila na ordem da playlist).
5. A gravação termina quando:
   - você seleciona a aula e clica **Parar e salvar**. A linha passa a **Salvando gravação...** e o motor ainda grava o trecho que está chegando: no HLS e na DASH, até o segmento em andamento entrar no arquivo; no YouTube, mais 6 s, porque a gravação fica alguns segundos atrás do player (no máximo 20 s nos dois). Depois o motor recebe Ctrl+C, que no YouTube faz o FFmpeg gravar o buffer e fechar o arquivo; se não sair em 15 s, é encerrado à força;
   - a live termina (a playlist ganha `#EXT-X-ENDLIST`, ou o MPD deixa de ser dinâmico);
   - a conexão cai (o que foi gravado é salvo; não há nova tentativa automática quando nada foi gravado após parar).
6. A gravação (TS na HLS e no YouTube, MP4/M4A na DASH) é finalizada com FFmpeg no formato escolhido. Em MP4 é um remux sem recodificar (`-c copy`), rápido mesmo para gravações longas. Se o FFmpeg falhar, o TS bruto fica em `.incompletos`.

**Cancelar** a fila descarta a gravação em andamento (o TS fica em `.incompletos`). **Pausar download** não se aplica a gravações ao vivo.

## Limitações conhecidas

- Numa playlist com limite de downloads simultâneos, a live só começa a gravar quando chega a sua vez na fila; selecione só a live para gravá-la desde já.
- Uma falha (403, 404, live sem dados) aparece na coluna Situação como "Falhou: motivo", com as últimas linhas do motor; o texto completo fica no tooltip (Windows).
- Ao recomeçar, os segmentos de tentativas anteriores em `tmp` são apagados.
- A consulta do YouTube (`live_status`) leva alguns segundos antes de a gravação começar.
- O limite de velocidade não é aplicado a gravações ao vivo.
- Lives DASH com DRM (ContentProtection/Widevine) não são suportadas.
- Lives do YouTube com DRM, restritas por login ou membros não são suportadas (o Studio não envia cookies).

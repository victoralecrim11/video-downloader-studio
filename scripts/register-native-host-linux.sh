#!/usr/bin/env bash
set -euo pipefail
[[ $# == 3 ]] || { echo "Uso: $0 chrome|chromium|edge|firefox ID_EXTENSAO /caminho/absoluto/CourseDownloaderStudio.Avalonia"; exit 2; }
browser="$1"; id="$2"; exe="$3"
[[ "$exe" == /* && -x "$exe" && -f "$exe" ]] || { echo "Executavel invalido." >&2; exit 2; }
if [[ "$browser" == firefox ]]; then
 [[ "$id" == video-downloader-capture@victoralecrim11.github.io ]] || { echo "ID Firefox invalido." >&2; exit 2; }
else
 [[ "$id" =~ ^[a-p]{32}$ ]] || { echo "ID Chromium invalido." >&2; exit 2; }
fi
case "$browser" in
 chrome) dir="$HOME/.config/google-chrome/NativeMessagingHosts";;
 chromium) dir="$HOME/.config/chromium/NativeMessagingHosts";;
 edge) dir="$HOME/.config/microsoft-edge/NativeMessagingHosts";;
 firefox) dir="$HOME/.mozilla/native-messaging-hosts";;
 *) exit 2;;
esac
command -v jq >/dev/null || { echo "Instale jq pelo gerenciador de pacotes." >&2; exit 2; }
umask 077
mkdir -p -- "$dir"
manifest="$dir/com.coursestudio.capture.json"
tmp="$(mktemp "$dir/.capture.XXXXXX")"; trap 'rm -f -- "$tmp"' EXIT
if [[ "$browser" == firefox ]]; then
 jq -n --arg path "$exe" --arg id "$id" '{name:"com.coursestudio.capture",description:"Video Downloader Studio",path:$path,type:"stdio",allowed_extensions:[$id]}' > "$tmp"
else
 jq -n --arg path "$exe" --arg origin "chrome-extension://$id/" '{name:"com.coursestudio.capture",description:"Video Downloader Studio",path:$path,type:"stdio",allowed_origins:[$origin]}' > "$tmp"
fi
mv -f -- "$tmp" "$manifest"
echo "Host registrado em $manifest. Permissoes do navegador continuam aplicaveis."

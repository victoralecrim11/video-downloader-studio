#!/usr/bin/env bash
set -euo pipefail
[[ $# == 1 ]] || exit 2
package="$(realpath -- "$1")"
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
tar -xzf "$package" -C "$work"
export TEST_STUDIO="$work/CourseDownloaderStudio-linux-x64-preview/CourseDownloaderStudio.Avalonia"
export HOME="$work/home" XDG_DATA_HOME="$work/data" XDG_CONFIG_HOME="$work/config" XDG_RUNTIME_DIR="$work/runtime"
mkdir -m 700 "$HOME" "$XDG_DATA_HOME" "$XDG_CONFIG_HOME" "$XDG_RUNTIME_DIR"
dbus-run-session -- bash -eu -o pipefail -c '
  printf "%s" "synthetic-ci-keyring-password" | gnome-keyring-daemon --unlock --components=secrets >/dev/null
  node <<'"'"'JS'"'"'
const {spawnSync}=require("node:child_process");
const fs=require("node:fs");
const path=require("node:path");
function call(message){
 const bytes=Buffer.from(JSON.stringify(message)),header=Buffer.alloc(4);header.writeUInt32LE(bytes.length);
 const r=spawnSync(process.env.TEST_STUDIO,["chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/"],{input:Buffer.concat([header,bytes]),timeout:45000});
 if(r.status!==0||r.stdout.length<4)throw Error("Native host failed");
 const len=r.stdout.readUInt32LE(0),body=JSON.parse(r.stdout.subarray(4,4+len).toString());
 if(!body.ok)throw Error("Native host declined synthetic message");
}
call({type:"ping"});
call({type:"import",manifest:{curso:"Synthetic",aulas:[{ordem:1,titulo:"Aula",url:"https://example.com/synthetic.m3u8"}]}});
call({type:"ping"});
const folder=path.join(process.env.XDG_DATA_HOME,"CourseDownloaderStudio","avalonia-linux","inbox");
const files=fs.readdirSync(folder).filter(x=>x.endsWith(".bin"));
if(files.length!==1||fs.readFileSync(path.join(folder,files[0])).includes(Buffer.from("example.com")))throw Error("Inbox not encrypted");
if((fs.statSync(path.join(folder,files[0])).mode&0o077)!==0)throw Error("Inbox permission unsafe");
console.log("PASS: Secret Service key persisted across host processes; native inbox encrypted");
JS
  "$TEST_STUDIO" --verify-vault
  # Real extension scripts (popup + worker) against the packaged host, through a Chrome-style bridge.
  bash scripts/register-native-host-linux.sh chromium abcdefghijklmnopabcdefghijklmnop "$TEST_STUDIO" >/dev/null
  bash scripts/register-native-host-linux.sh firefox video-downloader-capture@victoralecrim11.github.io "$TEST_STUDIO" >/dev/null
  node <<'"'"'JS'"'"'
const {spawnSync}=require("node:child_process");
const fs=require("node:fs"),path=require("node:path");
const host=path.join(process.env.HOME,".mozilla/native-messaging-hosts/com.coursestudio.capture.json");
const manifest=JSON.parse(fs.readFileSync(host,"utf8"));
const id="video-downloader-capture@victoralecrim11.github.io";
if(manifest.allowed_extensions?.length!==1||manifest.allowed_extensions[0]!==id||manifest.allowed_origins)throw Error("Firefox host allowlist");
const message=Buffer.from(JSON.stringify({type:"ping"})),header=Buffer.alloc(4);header.writeUInt32LE(message.length);
const response=spawnSync(manifest.path,[host,id],{input:Buffer.concat([header,message]),timeout:45000});
if(response.status!==0||response.stdout.length<4||!JSON.parse(response.stdout.subarray(4,4+response.stdout.readUInt32LE(0))).ok)throw Error("Firefox native host ping failed");
console.log("PASS: Firefox native messaging invocation");
JS
  STUDIO_EXTRA_MEDIA="http://127.0.0.3:9000/aula-2/video.mp4 http://127.0.0.3:9000/aula-3/podcast.mp3" node tests/browser/extension-native-host.cjs
'

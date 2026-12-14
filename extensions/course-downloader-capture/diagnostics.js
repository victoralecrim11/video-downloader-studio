// Read-only, origin-only discovery. Never return URLs, query tokens or page source.
function inspectMediaOrigins() {
  const origins = new Map();
  let playlists = 0, dash = 0, blobs = 0, frames = 0;
  function inspect(raw, kind) {
    if (typeof raw !== "string" || !raw) return;
    if (raw.startsWith("blob:")) { blobs++; return; }
    let url;
    try { url = new URL(raw, document.baseURI); } catch { return; }
    if (!["https:", "http:"].includes(url.protocol) || url.username || url.password) return;
    const pathname = url.pathname.toLowerCase();
    const hls = pathname.endsWith(".m3u8");
    const mpd = pathname.endsWith(".mpd");
    if (hls) playlists++;
    if (mpd) dash++;
    // Timing entries can include analytics, images, fonts and scripts.
    // Only report media manifests from generic resource timing to avoid noisy origin suggestions.
    if (kind === "resource" && !hls && !mpd) return;
    const existing = origins.get(url.origin) || new Set();
    existing.add(hls ? "M3U8/HLS" : mpd ? "MPD/DASH" : kind);
    origins.set(url.origin, existing);
  }
  for (const node of document.querySelectorAll("iframe[src], video, video source[src], audio, audio source[src], video track[src]")) {
    const kind = node.tagName === "IFRAME" ? "iframe" : "mídia";
    if (kind === "iframe") frames++;
    inspect(node.currentSrc || node.getAttribute("src"), kind);
  }
  for (const entry of performance.getEntriesByType("resource")) inspect(entry.name, "resource");
  return { origins: [...origins].slice(0,40).map(([origin,kinds])=>({origin,kinds:[...kinds]})), playlists, dash, blobs, frames };
}

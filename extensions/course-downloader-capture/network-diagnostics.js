// Session origins are exact (https://cdn.example) or one-level wildcards for CDNs that use a host per
// customer (https://*.b-cdn.net matches https://vz-123.b-cdn.net, never b-cdn.net itself or http).
function originAllowed(origins, origin) {
  if (typeof origin !== "string" || !Array.isArray(origins)) return false;
  return origins.some(o => {
    if (o === origin) return true;
    const m = /^(https?):\/\/\*\.([a-z0-9.-]+\.[a-z]{2,})$/i.exec(o);
    if (!m) return false;
    let u; try { u = new URL(origin); } catch { return false; }
    return u.protocol === m[1].toLowerCase() + ":" && u.hostname.toLowerCase().endsWith("." + m[2].toLowerCase());
  });
}
// Bounded, origin-only summaries of requests already visible to webRequest.
// Do not attribute background/worker requests without a tab to the monitored page.
function summarizeObservedRequest(previous, details, session, destination, outcome) {
  if (!session?.active || details.tabId < 0 || details.tabId !== session.tabId) return previous;
  if (!originAllowed(session.origins, destination)) return previous;
  const initiator = details.initiator || null;
  if (initiator && !originAllowed(session.origins, initiator)) return previous;
  const frameId = Number.isInteger(details.frameId) ? details.frameId : null;
  const cached=details.fromCache===true;
  const key=JSON.stringify([frameId,initiator,destination,outcome,cached]);
  const rows=Array.isArray(previous)?previous.slice():[];
  const index=rows.findIndex(r=>r.key===key);
  const row={key,frameId,initiator,destination,outcome,cached,count:1};
  if(index>=0){row.count=rows[index].count+1;rows.splice(index,1);}
  rows.unshift(row);
  return rows.slice(0,40);
}
if(typeof module!=="undefined")module.exports={summarizeObservedRequest,originAllowed};

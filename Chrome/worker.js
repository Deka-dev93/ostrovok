const sites = {
  "music.youtube.com": "@youtube-music",
  "open.spotify.com": "@spotify",
  "music.yandex.ru": "@yandex",
  "music.yandex.com": "@yandex",
  "music.yandex.kz": "@yandex",
  "music.yandex.by": "@yandex"
};
const tabs = new Map();
let socket, active, selected, retry;
function send(data) {
  if (selected && socket?.readyState === WebSocket.OPEN)
    socket.send(JSON.stringify({...data,source:selected}));
}
function refresh() {
  try { active?.postMessage({action:'refresh'}); } catch {}
}
function choose() {
  const available = [...tabs.keys()].filter(p => tabs.get(p).site === selected);
  active = available.find(p => tabs.get(p).state?.playing) || available[0];
  if (active) refresh(); else send({});
}
function connect() {
  if (!tabs.size || socket && socket.readyState <= WebSocket.OPEN) return;
  const ws = socket = new WebSocket('ws://127.0.0.1:39761/music');
  let heartbeat;
  ws.onopen = () => { heartbeat = setInterval(() => active ? refresh() : send({}), 20000); };
  ws.onmessage = e => {
    if (ws !== socket) return;
    try {
      const cmd = JSON.parse(e.data);
      if (cmd.action === 'select') {
        selected = cmd.source;
        choose();
      } else if (cmd.source === selected) active?.postMessage(cmd);
    } catch {}
  };
  ws.onclose = () => {
    clearInterval(heartbeat);
    if (ws !== socket) return;
    socket = active = selected = null;
    clearTimeout(retry);
    if (tabs.size) retry = setTimeout(() => { retry = null; connect(); }, 6000);
  };
}
chrome.runtime.onConnect.addListener(port => {
  if (port.name !== 'ostrovok' || port.sender?.frameId !== 0) return;
  const site = Object.entries(sites).find(([host]) => port.sender.origin === 'https://' + host)?.[1];
  if (!site) return;
  const entry = {site};
  tabs.set(port,entry);
  port.onMessage.addListener(data => {
    const prev = entry.state;
    entry.state = data;
    if (selected === site && (!active || active === port ||
        data.playing && (!prev?.playing || !tabs.get(active)?.state?.playing))) {
      active = port;
      send(data);
    }
    if (!socket && !retry) connect();
  });
  port.onDisconnect.addListener(() => {
    tabs.delete(port);
    if (active === port) choose();
    if (!tabs.size) {
      clearTimeout(retry);
      retry = null;
      socket?.close();
    }
  });
  connect();
});

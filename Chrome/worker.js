// Only matching music origins expose their URLs. Other tabs contribute a sound flag, not titles or URLs.
const sites = new Map([
  ['open.spotify.com', 2], ['music.yandex.ru', 3], ['music.yandex.com', 3],
  ['music.yandex.kz', 3], ['music.yandex.by', 3]
]);
function provider(tab) {
  if (!tab.url?.startsWith('https://')) return 0;
  return sites.get(new URL(tab.url).hostname) || 0;
}
let socket, source = 0, target = 0, factor = 1, polling = false, faultUntil = 0;
const endpoint = 'ws://127.0.0.1:39761/hush/';
function restore(id) {
  if (id) chrome.tabs.sendMessage(id, { action: 'Reset' }).catch(e => console.debug('Hush: tab closed', e.message));
}
async function update() {
  if (polling || !source) return;
  polling = true;
  const connection = socket;
  try {
    const tabs = await chrome.tabs.query({});
    if (connection !== socket || !source) return;
    const players = tabs.filter(t => provider(t) === source && !t.discarded);
    const current = players.find(t => t.id === target);
    const chosen = current?.audible ? current : players.find(t => t.audible) || current || players.find(t => t.active) || players[0];
    const id = chosen?.id || 0;
    if (id !== target) { restore(target); target = id; faultUntil = 0; }
    const other = tabs.some(t => t.audible && !t.mutedInfo?.muted && !provider(t));
    const state = { Source: source, Tab: id, Other: other, Playing: false, Paused: false, Volume: -1, Title: '', Artist: '', Error: null };
    if (id) {
      try {
        const info = await chrome.tabs.sendMessage(id, { action: 'Read', factor });
        if (!info) throw Error('No response from music page');
        state.Playing = Boolean(info.playing ?? chosen.audible);
        state.Paused = Boolean(info.paused);
        state.Volume = Number.isInteger(info.volume) && info.volume >= 0 && info.volume <= 100 ? info.volume : -1;
        state.Title = String(info.title || '').slice(0, 256);
        state.Artist = String(info.artist || '').slice(0, 256);
        if (state.Volume < 0) state.Error = 'Нет доступа к громкости страницы. Включите трек на этом устройстве или выберите «Пауза».';
        if (info.failed || Date.now() < faultUntil) state.Error = 'Плеер не принял команду. Проверьте воспроизведение во вкладке.';
      } catch (e) {
        state.Tab = 0;
        state.Error = 'Обновите вкладку плеера после установки расширения.';
        console.warn('Hush:', e.message);
      }
    }
    if (connection === socket && connection.readyState === WebSocket.OPEN) connection.send(JSON.stringify(state));
  } catch (e) { console.error('Hush: tab status', e); }
  finally { polling = false; }
}
async function receive(connection, event) {
  if (socket !== connection) return;
  const msg = JSON.parse(event.data);
  if (![2, 3].includes(msg.source)) return;
  if (msg.action === 'Select') source = msg.source;
  if (msg.source !== source || !Number.isFinite(msg.factor)) return;
  factor = Math.min(1, Math.max(0, msg.factor));
  if (msg.action === 'Select') return update();
  if (!target || msg.tab !== target || !['Pause','Release','Next','Previous','PlayPause','Level','Volume'].includes(msg.action)) return;
  const tab = await chrome.tabs.get(msg.tab);
  if (socket !== connection || target !== tab.id || provider(tab) !== source) return;
  const ok = await chrome.tabs.sendMessage(tab.id, {action: msg.action, factor, volume: msg.volume});
  if (!ok) faultUntil = Date.now() + 5000;
  if (msg.action !== 'Level') update();
}
async function connect(force = false) {
  if (socket || (!force && !(await chrome.tabs.query({})).some(provider)) || socket) return;
  const connection = socket = new WebSocket(endpoint);
  connection.onmessage = event => receive(connection, event).catch(e => { faultUntil = Date.now() + 5000; console.warn('Hush: command', e); });
  connection.onclose = () => {
    restore(target);
    target = source = 0;
    factor = 1;
    socket = null;
    setTimeout(connect, 3000);
  };
}
chrome.runtime.onMessage.addListener((message, sender) => { if (message === 'ready' && sender.tab) connect(); });
chrome.tabs.onUpdated.addListener((id, change) => { if ('audible' in change || 'mutedInfo' in change) source ? update() : connect(); });
chrome.alarms.onAlarm.addListener(() => connect(true));
chrome.runtime.onInstalled?.addListener(() => connect(true));
chrome.alarms.create('reconnect', { periodInMinutes: 0.5 });
setInterval(update, 500);
connect();

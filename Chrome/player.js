(() => {
  // Some players use new Audio() without ever inserting the element into the DOM.
  const proto = HTMLMediaElement.prototype;
  const play = proto.play;
  let recent, current, base, written, pausedByUs = false, lease, errorUntil = 0;
  proto.play = function (...args) {
    recent = this;
    return play.apply(this, args);
  };
  const handlers = new Map();
  const session = navigator.mediaSession;
  if (session) {
    const set = session.setActionHandler;
    session.setActionHandler = function (action, handler) {
      const result = set.call(this, action, handler);
      if (handler) handlers.set(action, handler); else handlers.delete(action);
      return result;
    };
  }
  const active = m => m && !m.paused && !m.ended;
  function pick() {
    const elements = [...document.querySelectorAll('audio,video')];
    return (active(recent) && recent) || elements.find(active) || recent || elements[0];
  }
  function restoreVolume() {
    if (current && written != null && Math.abs(current.volume - written) < .001) current.volume = base;
    written = undefined;
  }
  function apply(factor, volume) {
    const media = pick();
    if (media !== current) {
      restoreVolume();
      current = media;
      pausedByUs = false;
    }
    if (!media) return;
    if (written == null || Math.abs(media.volume - written) > .001) base = media.volume;
    if (Number.isInteger(volume) && volume >= 0 && volume <= 100) base = volume / 100;
    const value = base * factor;
    if (media.volume !== value) media.volume = value;
    written = factor === 1 ? undefined : value;
  }
  function fail(e) {
    errorUntil = Date.now() + 5000;
    console.warn('Hush: player command', e);
  }
  function transport(action) {
    const handler = handlers.get(action);
    if (handler) {
      Promise.resolve(handler({action})).catch(fail);
      return true;
    }
    const selectors = {
      nexttrack: '[data-testid="control-button-skip-forward"],button[aria-label*="Следующ" i],button[aria-label*="Next track" i],.player-controls__btn_next',
      previoustrack: '[data-testid="control-button-skip-back"],button[aria-label*="Предыдущ" i],button[aria-label*="Previous track" i],.player-controls__btn_prev',
      play: '[data-testid="control-button-playpause"],button[aria-label="Воспроизвести" i],.player-controls__btn_play',
      pause: '[data-testid="control-button-playpause"],button[aria-label="Пауза" i],.player-controls__btn_pause'
    };
    const control = [...document.querySelectorAll(selectors[action])].find(b => !b.disabled && b.getClientRects().length);
    if (control) { control.click(); return true; }
    if (!current) return false;
    if (action === 'play') { current.play().catch(fail); return true; }
    if (action === 'pause') { current.pause(); return true; }
    return false;
  }
  function playing() {
    if (current) return active(current);
    if (session?.playbackState === 'playing') return true;
    if (session?.playbackState === 'paused') return false;
    return null;
  }
  function release() {
    if (!pausedByUs) return true;
    pausedByUs = false;
    return playing() !== false || transport('play');
  }
  function reset() {
    clearTimeout(lease);
    restoreVolume();
    if (!release()) fail('Could not resume playback');
  }
  function execute(msg) {
    if (msg.action === 'Reset') { reset(); return true; }
    if (!Number.isFinite(msg.factor) || msg.factor < 0 || msg.factor > 1) return false;
    clearTimeout(lease);
    lease = setTimeout(reset, 5000); // recover even if Chrome terminates the worker
    apply(msg.factor, msg.action === 'Volume' ? msg.volume : undefined);
    const on = playing();
    switch (msg.action) {
      case 'Pause':
        if (on !== true) return false;
        pausedByUs = transport('pause');
        return pausedByUs;
      case 'Release': return release();
      case 'PlayPause': pausedByUs = false; return transport(on ? 'pause' : 'play');
      case 'Next': return transport('nexttrack');
      case 'Previous': return transport('previoustrack');
      case 'Volume': return !!current;
      case 'Level': return true;
      case 'Read': {
        const info = session?.metadata;
        return { playing: on, paused: pausedByUs && on === false,
          volume: current ? Math.round(base * 100) : -1,
          title: info?.title || document.title, artist: info?.artist || '',
          failed: Date.now() < errorUntil };
      }
      default: return false;
    }
  }
  document.addEventListener('hush:request', event => {
    let result = false;
    try { result = execute(JSON.parse(event.detail)); }
    catch (e) { fail(e); }
    document.dispatchEvent(new CustomEvent('hush:reply', { detail: JSON.stringify(result) }));
  });
  window.addEventListener('pagehide', reset);
})();

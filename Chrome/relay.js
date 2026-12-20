// Only extension messages can request actions. Page replies carry no privileges.
chrome.runtime.onMessage.addListener((message, sender, reply) => {
  if (sender.id !== chrome.runtime.id) return;
  let response;
  const receive = event => { response = event.detail; };
  document.addEventListener('hush:reply', receive, { once: true });
  document.dispatchEvent(new CustomEvent('hush:request', { detail: JSON.stringify(message) }));
  document.removeEventListener('hush:reply', receive);
  if (typeof response === 'string') reply(JSON.parse(response));
  else reply(null);
});
chrome.runtime.sendMessage('ready');

const {test} = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const crypto = require('node:crypto');
const read = file => fs.readFileSync(`${__dirname}/../${file}`, 'utf8');
const script = name => read(`Chrome/${name}.js`);

test('extension key is the only allowed browser origin', () => {
  const key = Buffer.from(JSON.parse(read('Chrome/manifest.json')).key, 'base64');
  const id = crypto.createHash('sha256').update(key).digest('hex').slice(0,32).replace(/./g, c => String.fromCharCode(97+parseInt(c,16)));
  assert.ok(read('WebBridge.cs').includes(`chrome-extension://${id}"`));
});

for (const [source, url] of [[2,'https://open.spotify.com/album/1'], [3,'https://music.yandex.ru/home']]) {
  test(`source ${source}: worker + isolated relay + page`, async () => {
    class Audio {
      volume = .8;
      paused = true;
      play() { this.paused = false; return Promise.resolve(); }
      pause() { this.paused = true; }
    }
    const document = new EventTarget();
    document.querySelectorAll = () => []; // detached audio
    let listener, next = 0, timeout;
    const session = {metadata:{title:'Track',artist:'Artist'}, setActionHandler() {}};
    const ctx = { document, window:new EventTarget(), CustomEvent, HTMLMediaElement: Audio,
      navigator:{mediaSession:session}, setTimeout:cb => timeout=cb, clearTimeout(){}, console };
    vm.runInNewContext(script('player'), ctx);
    const audio = new Audio();
    await audio.play();
    session.setActionHandler('nexttrack', () => next++);
    vm.runInNewContext(script('relay'), {document, CustomEvent, chrome:{runtime:{ id:'id', sendMessage(){}, onMessage:{addListener:cb=>listener=cb} }}});
    let socket, refresh, state;
    class Socket {
      static OPEN = 1;
      readyState = 1;
      constructor(){socket=this;}
      send(data){state=JSON.parse(data);}
    }
    const event = {addListener(){}};
    const tabs = [{id:12, url, audible:true}, {id:34, audible:false}, {id:55, url:'https://music.yandex.com/',audible:true}];
    const chrome = {runtime:{onMessage:event},alarms:{onAlarm:event,create(){}},tabs:{onUpdated:event,
      query:async()=>tabs, get:async id=>tabs.find(t=>t.id===id),
      sendMessage:async(id,msg)=>{
        assert.equal(id,12);
        let result;
        listener(msg,{id:'id'}, response=>result=response);
        return result;
      }}};
    vm.runInNewContext(script('worker'), {chrome, WebSocket: Socket, URL, console, setInterval:cb=>refresh=cb, setTimeout(){}});
    await new Promise(setImmediate);
    const command = (action, factor=1, tab=12) => socket.onmessage({data:JSON.stringify({action,source,factor,tab})});
    await command('Select');
    assert.equal(state.Tab,12);
    assert.equal(state.Other,false);
    assert.equal(state.Title,'Track');
    tabs[1].audible=true;
    await refresh();
    assert.equal(state.Other,true);
    await command('Level',.25);
    assert.equal(audio.volume,.2);
    await refresh();
    assert.equal(state.Volume,80);
    await command('Level');
    assert.equal(audio.volume,.8);
    await command('Next',1,34);
    await command('Next');
    assert.equal(next,1);
    await command('Pause');
    assert.ok(audio.paused);
    await command('Release');
    assert.ok(!audio.paused);
    audio.pause();
    await command('Release');
    assert.ok(audio.paused);
    await audio.play();
    await command('Level',0);
    timeout();
    assert.equal(audio.volume,.8);
    await command('Level',.25);
    socket.onclose();
    assert.equal(audio.volume,.8);
  });
}

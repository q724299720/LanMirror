// Runs the actual desktop pointer handlers with a deterministic clock; no phone input is sent.
const fs = require('fs');
const path = require('path');
const vm = require('vm');
const assert = require('assert');
const root = path.resolve(__dirname, '..');
const source = fs.readFileSync(path.join(root, 'windows/LanMirror/MainForm.cs'), 'utf8');
const marker = 'AddScriptToExecuteOnDocumentCreatedAsync("""';
const start = source.indexOf(marker) + marker.length;
if (start < marker.length) throw new Error('Desktop pointer script not found');
const script = source.slice(start, source.indexOf('""");', start));
function setup() {
  let clock = 0;
  const events = {}, windowEvents = {}, messages = [];
  const video = {
    style: {}, videoWidth: 576, videoHeight: 1280,
    getBoundingClientRect: () => ({left:0,top:0,width:576,height:1280}),
    setPointerCapture: () => {}, addEventListener: (name, action) => { events[name] = action; }
  };
  vm.runInNewContext(script, {
    document: {querySelector: () => video}, performance: {now: () => clock},
    window: {addEventListener: (name, handler) => {windowEvents[name] = handler;}, chrome: {webview: {postMessage: command => messages.push({sentAtMs:clock,command})}}}
  });
  windowEvents.DOMContentLoaded();
  return {messages, windowEvents, fire: (name, time, y, pointerId) => {
    clock = time;
    if (events[name]) events[name]({button:0,pointerId:pointerId || 1,clientX:288,clientY:y,preventDefault:()=>{}});
  }};
}
const samples = [100,300,600,1000].map(holdMs => {
  const h = setup();
  h.fire('pointerdown',0,900);
  for (let t = 10; t < holdMs; t += 10) h.fire('pointermove',t,900-600*t/holdMs);
  const held = h.messages.length;
  h.fire('pointerup',holdMs,300);
  return {holdMs,messagesWhileHeld:held,firstSentAtMs:h.messages[0].sentAtMs,
    actions:h.messages.map(m=>m.command.action),messages:h.messages};
});
console.log(JSON.stringify(samples,null,2));
samples.forEach(s => {
  assert.strictEqual(s.firstSentAtMs,0,'pointerdown must be sent immediately');
  assert(s.messagesWhileHeld > 1,'moves must be sent while held');
  assert.strictEqual(s.actions[0],'down');
  assert.strictEqual(s.actions[s.actions.length-1],'up');
  const moves = s.messages.filter(m=>m.command.action === 'move');
  assert(moves.length <= Math.ceil(s.holdMs/32),'move rate is bounded');
  s.messages.forEach(m=>assert.strictEqual(m.command.touchId,s.messages[0].command.touchId));
});
['pointercancel','lostpointercapture','blur','beforeunload'].forEach(name => {
  const h=setup(); h.fire('pointerdown',0,900);
  if(h.windowEvents[name]) h.windowEvents[name](); else h.fire(name,30,800);
  h.fire('pointerup',60,700);
  assert.deepStrictEqual(h.messages.map(m=>m.command.action),['down','cancel'],name+' releases touch exactly once');
});
{
  const h=setup(); h.fire('pointerdown',0,900); h.fire('pointerup',10,600,2);
  assert.strictEqual(h.messages.length,1,'another pointer must not end this touch');
  h.fire('pointerup',20,-20);
  assert.strictEqual(h.messages[1].command.action,'cancel','release outside video cancels touch');
  h.fire('pointerdown',30,-20);
  assert.strictEqual(h.messages.length,2,'black bars cannot start a touch');
}
fs.mkdirSync(path.join(root,'artifacts'),{recursive:true});
fs.writeFileSync(path.join(root,'artifacts/drag-latency-fixed.json'),JSON.stringify(samples,null,2));
console.log('PASS: immediate down, live bounded moves, up and cancellation');

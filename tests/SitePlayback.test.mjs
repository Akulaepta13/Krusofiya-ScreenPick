import {test} from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {Script} from 'node:vm';

const source = readFileSync(new URL('../site/demo.js', import.meta.url), 'utf8');
const handlers = new Script(source.slice(source.indexOf('dialog.onclose =')));
const lesson = 'https://screenpick.test/media/en/translate.mp4';

function close(shot, src = lesson) {
  const video = {
    src, paused:true, ended:false, currentTime:4.1, readyState:4,
    pause() { this.paused = true; }, removeAttribute() {}, load() {}
  };
  const motion = {dataset:{resume:'Resume', replay:'Replay'}};
  const dialog = {};
  const context = {dialog, shot, video, motion, enlarge:{href:lesson},
    requested:!shot.ended && !!shot.src, syncPlayback() {}};
  handlers.runInNewContext(context);
  dialog.onclose();
  return [shot.src, shot.currentTime, context.requested, motion.textContent];
}

test('Closing a paused lesson keeps its position and pause in the inline player', () => {
  for (const shot of [
    {src:lesson, currentTime:1},
    {src:'', currentTime:0}, // Reduced motion, inline video never loaded.
    {src:lesson, currentTime:10.6, ended:true}
  ]) assert.deepEqual(close(shot), [lesson, 4.1, false, 'Resume']);
});

test('Closing the main demo does not seek or pause the active lesson', () => {
  assert.deepEqual(close({src:lesson, currentTime:1}, 'ScreenPick.mp4'), [lesson, 1, true, undefined]);
});

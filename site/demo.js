const shot = document.querySelector('#shot');
const motion = document.querySelector('#motion');
const action = document.querySelector('#action');
const dialog = document.querySelector('dialog');
const video = dialog.querySelector('video');
const choices = document.querySelectorAll('[data-demo]');
let paused = matchMedia('(prefers-reduced-motion: reduce)').matches;
let active = choices[0];

function select(button) {
  active.setAttribute('aria-pressed', 'false');
  active = button;
  active.setAttribute('aria-pressed', 'true');
  const key = document.createElement('strong');
  key.textContent = button.querySelector('.shortcut').textContent;
  const text = button.querySelector('.explain').textContent;
  action.replaceChildren(key, text);
  document.querySelector('#lesson-link').hash = button.dataset.demo;
  shot.alt = text;
  shot.src = '/media/' + button.dataset.demo + '.webp';
  motion.textContent = motion.dataset.off;
  paused = false;
}

for (const button of choices) button.onclick = () => select(button);
motion.hidden = false;
motion.textContent = motion.dataset.on;
motion.onclick = () => {
  if (paused) return select(active);
  if (!shot.naturalWidth) return;
  const frame = document.createElement('canvas');
  frame.width = shot.naturalWidth;
  frame.height = shot.naturalHeight;
  frame.getContext('2d').drawImage(shot, 0, 0);
  shot.src = frame.toDataURL();
  paused = true;
  motion.textContent = motion.dataset.on;
};
function openSection() {
  const id = location.hash.slice(1);
  const target = document.getElementById(id);
  if (target?.matches('summary')) {
    target.parentElement.open = true;
    target.scrollIntoView();
  }
  const lesson = Array.from(choices).find(button => button.dataset.demo === id);
  if (lesson) {
    if (active !== lesson || !paused) select(lesson);
    document.querySelector('#in-action').scrollIntoView();
  }
  return !!lesson;
}
window.addEventListener('hashchange', openSection);
if (!openSection() && !paused) select(active);

document.querySelector('.watch').onclick = event => {
  if (!dialog.showModal || event.ctrlKey || event.metaKey || event.shiftKey) return;
  event.preventDefault();
  dialog.showModal();
  if (!video.src) video.src = event.currentTarget.href;
  video.play().catch(() => {});
};
dialog.onclose = () => video.pause();
dialog.onclick = event => {
  if (event.target === dialog) dialog.close();
};

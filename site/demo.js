const shot = document.querySelector('#shot');
const motion = document.querySelector('#motion');
const action = document.querySelector('#action');
const dialog = document.querySelector('dialog');
const video = dialog.querySelector('video');
const choices = document.querySelectorAll('[data-demo]');
const reduce = matchMedia('(prefers-reduced-motion: reduce)');
const media = new URL('.', shot.poster);
const enlarge = document.querySelector('#enlarge');
const language = document.querySelector('.language');
const alternate = new URL(language.href);
if (location.protocol === 'file:') alternate.pathname += 'index.html';
alternate.search = location.search;
alternate.searchParams.set('lang', language.hreflang);
language.href = alternate;
document.querySelector('.choices').hidden = false;
document.querySelector('figcaption').hidden = false;
let active = choices[0];
let inView = false;
let requested = !reduce.matches;

function syncPlayback() {
  if (!requested || !inView || document.hidden || dialog.open) {
    shot.pause();
    return;
  }
  if (!shot.hasAttribute('src')) shot.src = enlarge.href;
  shot.play().catch(error => {
    if (error.name !== 'AbortError') {
      requested = false;
      motion.textContent = motion.dataset.on;
    }
  });
}

function select(button) {
  active.setAttribute('aria-pressed', 'false');
  active = button;
  active.setAttribute('aria-pressed', 'true');
  const key = document.createElement('strong');
  key.textContent = button.querySelector('.shortcut').textContent;
  const text = button.querySelector('.explain').textContent;
  action.replaceChildren(key, text);
  document.querySelector('#lesson-link').hash = button.dataset.demo;
  enlarge.href = new URL(button.dataset.demo + '.mp4', media);
  shot.setAttribute('aria-label', text);
  shot.poster = new URL(button.dataset.demo + '.jpg', media);
  shot.removeAttribute('src');
  shot.load();
  motion.textContent = motion.dataset.on;
  requested = !reduce.matches;
  syncPlayback();
}

function markSection(id) {
  language.hash = id;
  history.replaceState(null, '', '#' + id);
}
for (const button of choices) button.onclick = () => {
  select(button);
  markSection(button.dataset.demo);
};
for (const summary of document.querySelectorAll('summary')) summary.onclick = event => {
  if (!event.target.closest('a')) markSection(summary.parentElement.open ? 'getting-started' : summary.id);
};
motion.onclick = () => {
  requested = shot.paused;
  if (requested && !inView) shot.scrollIntoView({block:'nearest'});
  syncPlayback();
};
shot.onplay = () => { motion.textContent = motion.dataset.off; };
shot.onpause = () => {
  if (!shot.ended && shot.currentTime > 0) motion.textContent = motion.dataset.resume;
};
shot.onended = () => {
  requested = false;
  motion.textContent = motion.dataset.replay;
};
new IntersectionObserver(([entry]) => {
  inView = entry.intersectionRatio >= .15;
  syncPlayback();
}, {threshold: .15}).observe(shot);
document.addEventListener('visibilitychange', syncPlayback);
reduce.addEventListener('change', () => {
  if (reduce.matches) {
    requested = false;
    syncPlayback();
  }
});

function openSection() {
  language.hash = location.hash;
  const id = location.hash.slice(1);
  const target = document.getElementById(id);
  if (target?.matches('summary')) {
    target.parentElement.open = true;
    target.scrollIntoView();
  }
  const lesson = Array.from(choices).find(button => button.dataset.demo === id);
  if (lesson) {
    select(lesson);
    document.querySelector('#in-action').scrollIntoView();
  }
  return !!lesson;
}
window.addEventListener('hashchange', openSection);
if (!openSection()) select(active);

function playLarge(event) {
  if (!dialog.showModal || event.ctrlKey || event.metaKey || event.shiftKey) return;
  event.preventDefault();
  const lesson = event.currentTarget === enlarge;
  dialog.setAttribute('aria-label', lesson ? shot.getAttribute('aria-label') : event.currentTarget.textContent);
  dialog.showModal();
  syncPlayback();
  video.src = event.currentTarget.href;
  if (lesson && !shot.ended) video.currentTime = shot.currentTime;
  video.play().catch(() => {});
}
document.querySelector('.watch').onclick = enlarge.onclick = playLarge;
dialog.onclose = () => {
  if (video.src === enlarge.href && video.readyState > 0) {
    requested = requested && !video.paused && !video.ended;
    // Reduced motion can leave the inline player without a source until now.
    if (!shot.src) {
      shot.preload = 'metadata';
      shot.src = video.src;
    }
    shot.currentTime = video.currentTime;
    motion.textContent = video.ended ? motion.dataset.replay :
      video.currentTime > 0 ? motion.dataset.resume : motion.dataset.on;
  }
  video.pause();
  video.removeAttribute('src');
  video.load();
  syncPlayback();
};
dialog.onclick = event => {
  if (event.target === dialog) dialog.close();
};

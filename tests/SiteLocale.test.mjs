// Run with node --test tests/SiteLocale.test.mjs. No release assets are needed.
import {test} from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {Script} from 'node:vm';

const template = readFileSync(new URL('../site/page.html', import.meta.url), 'utf8');
const choose = new Script(template.match(/<script>([\s\S]+?)<\/script>/)[1]);

function open(path, locales, saved) {
  const location = new URL(path, 'https://screenpick.test/');
  const page = {lang: location.pathname === '/en/' ? 'en' : 'ru'};
  const localStorage = saved === false ? null : {
    getItem: () => saved,
    setItem: (_, value) => { saved = value; }
  };
  location.replace = value => { location.href = value; };
  choose.runInNewContext({
    URL, location, document: {documentElement: page}, localStorage,
    navigator: {languages: locales},
    history: {replaceState: (_, __, url) => { location.href = url.href; }}
  });
  assert.equal(Boolean(page.hidden), (location.pathname === '/en/') !== (page.lang === 'en'));
  return {path: location.pathname + location.search + location.hash, saved};
}

test('First visit uses the first supported browser language, preserving source and lesson', () => {
  const source = '/?from=test#lens';
  for (const lang of ['ru', 'ru-RU', 'RU-KZ']) assert.equal(open(source, [lang]).path, source);
  assert.equal(open(source, ['fr-CA', 'ru', 'en']).path, source);
  assert.equal(open(source, ['en-GB', 'ru']).path, '/en' + source);
  assert.equal(open(source, ['fr-CA', 'br']).path, '/en' + source);
  assert.equal(open(source, ['ru'], 'invalid').path, source);
  assert.equal(open('/', []).path, '/en/');
});

test('Manual switches persist and a direct English link always opens in English', () => {
  const ru = open('/?lang=ru&from=test#offline', ['en'], 'en');
  assert.deepEqual(ru, {path:'/?from=test#offline', saved:'ru'});
  assert.equal(open('/', ['en'], ru.saved).path, '/');
  assert.deepEqual(open('/en/#capture', ['ru'], ru.saved), {path:'/en/#capture', saved:'ru'});
  const en = open('/en/?lang=en#record', ['ru'], 'ru');
  assert.deepEqual(en, {path:'/en/#record', saved:'en'});
  assert.equal(open('/', ['ru'], en.saved).path, '/en/');
});

test('Storage denied keeps the explicit language and cannot cause a redirect loop', () => {
  for (const [start, end] of [['/?lang=en#edit', '/en/?lang=en#edit'], ['/en/?lang=ru#copy', '/?lang=ru#copy']]) {
    assert.equal(open(start, ['fr'], false).path, end);
    assert.equal(open(end, ['fr'], false).path, end);
  }
});

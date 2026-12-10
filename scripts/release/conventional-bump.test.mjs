import assert from 'node:assert/strict';
import test from 'node:test';
import { hasReleaseCommits, isConventionalHeader, nextVersion } from './conventional-bump.mjs';

const log = (...commits) => commits.map(([subject, body = '']) => subject + '\0' + body + '\0').join('');

test('only conventional fix, feat, and perf subjects trigger a beta', () => {
  for (const subject of ['fix: close stream', 'Feat(ui)!: change the menu', 'perf: reduce startup work']) {
    assert.equal(hasReleaseCommits('docs: update guide\n' + subject + '\nchore: tidy'), true, subject);
  }
  assert.equal(hasReleaseCommits('docs: describe perf: improvements\nchore: update tooling\nrefactor!: move code\nfix:'), false);
  assert.equal(hasReleaseCommits(''), false);
});

test('no commits, ordinary fixes, and chore-only commits use a patch', () => {
  assert.equal(nextVersion('1.0.4', ''), '1.0.5');
  assert.equal(nextVersion('1.0.4', log(['fix(ui): fix a typo'], ['chore: clean imports'])), '1.0.5');
});

test('one feature among fixes wins and resets the patch', () => {
  assert.equal(nextVersion('1.0.4', log(['fix: first'], ['Feat(ui): add filter'], ['fix: last'])), '1.1.0');
});

test('a breaking header or footer wins over features and resets minor and patch', () => {
  assert.equal(nextVersion('1.3.4', log(['feat: new option'], ['refactor(api)!: remove fallback'])), '2.0.0');
  assert.equal(nextVersion('1.3.4', log(['feat: new option'], ['fix: change default', 'Details.\n\nBREAKING CHANGE: clients must opt in.\n'])), '2.0.0');
  assert.equal(nextVersion('1.3.4', log(['fix: change default', 'BREAKING-CHANGE: clients must opt in.'])), '2.0.0');
  assert.equal(nextVersion('1.3.4', log(['feat: new option', 'Reason.\n\nRefs #26\nBREAKING CHANGE: clients must opt in.\n'])), '2.0.0');
  assert.equal(nextVersion('1.3.4', log(['fix: wording', 'A prose paragraph.\nBREAKING CHANGE: quoted in an example.'])), '1.3.5');
});

test('pre-1.0 breaking changes use a minor bump and reset the patch', () => {
  assert.equal(nextVersion('0.3.4', log(['refactor(api)!: remove fallback'])), '0.4.0');
  assert.equal(nextVersion('0.0.1', log(['fix: change default', 'BREAKING CHANGE: clients must opt in.'])), '0.1.0');
});

test('a breaking change at 1.0.0 still uses a major bump', () => {
  assert.equal(nextVersion('1.0.0', log(['fix!: change default'])), '2.0.0');
});

test('PR titles use the same conventional header format as release versioning', () => {
  for (const title of ['fix: close stream', 'Feat(cli): add a beta option', 'refactor(api)!: remove fallback']) {
    assert.equal(isConventionalHeader(title), true, title);
  }
  for (const title of ['Add lookup', 'fix(api):']) {
    assert.equal(isConventionalHeader(title), false, title);
  }
});

test('a nonconventional title or prose mention does not raise the bump', () => {
  assert.equal(nextVersion('1.0.4', log(['Add feature'], ['fix: edit docs', 'Mention BREAKING CHANGE: in prose.'])), '1.0.5');
});

test('breaking footers can continue across paragraphs', () => {
  assert.equal(nextVersion('1.3.4', log(['fix: remove the old flag', 'Migration notes.\n\nBREAKING CHANGE: the old flag was removed.\n\nUse the new option instead.'])), '2.0.0');
  assert.equal(nextVersion('1.3.4', log(['fix: remove the old flag', 'Migration notes.\r\n\r\nRefs #26\r\nBREAKING-CHANGE: the old flag was removed.\r\n\r\nUse the new option instead.\r\n\r\nRefs #45'])), '2.0.0');
  assert.equal(nextVersion('1.3.4', log(['fix: clarify docs', 'A prose paragraph.\nBREAKING CHANGE: quoted in an example.\n\nRefs #26'])), '1.3.5');
});

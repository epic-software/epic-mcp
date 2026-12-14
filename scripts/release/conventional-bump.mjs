import { readFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';

const header = /^([a-z][a-z0-9-]*)(?:\([^)\r\n]+\))?(!)?: +\S/i;
const footer = /^(?:BREAKING CHANGE|[a-z0-9-]+)(?::[ \t]+| #)\S/i;
const breakingFooter = /^BREAKING(?: |-)CHANGE:[ \t]+\S/m;

function hasBreakingFooter(body) {
  // A footer value can continue after a blank line.
  return body.trimEnd().split(/\r?\n[ \t]*\r?\n/)
    .some(block => footer.test(block) && breakingFooter.test(block));
}

export function isConventionalHeader(subject) {
  return header.test(subject);
}

export function hasReleaseCommits(subjects) {
  return subjects.split('\n').some(subject => {
    const type = header.exec(subject)?.[1].toLowerCase();
    return type === 'fix' || type === 'feat' || type === 'perf';
  });
}

export function nextVersion(stable, log) {
  const parts = stable.split('.').map(Number);
  let impact = 0;
  const fields = log.split('\0');

  for (let i = 0; i + 1 < fields.length; i += 2) {
    const [subject, body] = [fields[i], fields[i + 1]];
    const match = header.exec(subject);
    if (!match) continue;
    if (match[2] || hasBreakingFooter(body)) {
      impact = parts[0] === 0 ? 1 : 2;
      break;
    }
    if (match[1].toLowerCase() === 'feat') impact = 1;
  }

  return parts.map((value, i) => i === 2 - impact ? value + 1 : i > 2 - impact ? 0 : value).join('.');
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  if (process.argv[2] === '--check-pr-title') {
    const { pull_request: pr } = JSON.parse(readFileSync(process.env.GITHUB_EVENT_PATH, 'utf8'));
    if (!isConventionalHeader(pr.title)) {
      console.error('Use a Conventional Commit PR title, e.g. feat(scope): description or fix: description.');
      process.exitCode = 1;
    }
  } else if (process.argv[2] === '--has-release-commits') {
    console.log(hasReleaseCommits(readFileSync(0, 'utf8')));
  } else {
    console.log(nextVersion(process.argv[2], readFileSync(0, 'utf8')));
  }
}

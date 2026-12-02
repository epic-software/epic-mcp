import { readFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';

const header = /^[a-z][a-z0-9-]*(?:\([^)]+\))?(!)?: +\S/;
const breakingFooter = /\n[ \t]*\r?\nBREAKING(?: |-)CHANGE:[ \t]+\S/;

export function nextVersion(stable, log) {
  const parts = stable.split('.').map(Number);
  let impact = 0;
  const fields = log.split('\0');

  for (let i = 0; i + 1 < fields.length; i += 2) {
    const [subject, body] = [fields[i], fields[i + 1]];
    const match = header.exec(subject);
    if (!match) continue;
    if (match[1] || breakingFooter.test('\n\n' + body)) {
      impact = 2;
      break;
    }
    if (subject.startsWith('feat:') || subject.startsWith('feat(')) impact = 1;
  }

  return parts.map((value, i) => i === 2 - impact ? value + 1 : i > 2 - impact ? 0 : value).join('.');
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  console.log(nextVersion(process.argv[2], readFileSync(0, 'utf8')));
}

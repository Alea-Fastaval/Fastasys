import { readFileSync } from 'node:fs';

const escape = text =>
  String(text).replace(/[&<>]/g, character => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;' })[character]);
const percent = value => (Number.isFinite(value) ? `${value}%` : '—');
const folder = () => ({ subfolders: new Map(), files: [] });
const byName = (a, b) => a.localeCompare(b, 'en');

function renderFolder(name, { subfolders, files }) {
  const sections = [`<details><summary>${escape(name)}</summary>`];
  if (files.length > 0) {
    const rows = [...files]
      .sort((a, b) => byName(a.name, b.name))
      .map(
        file =>
          `<tr><td><code>${escape(file.name)}</code></td><td>${percent(file.coverage)}</td><td>${percent(file.branchcoverage)}</td></tr>`,
      );
    sections.push(
      '<table><thead><tr><th>File</th><th>Lines</th><th>Branches</th></tr></thead><tbody>',
      ...rows,
      '</tbody></table>',
    );
  }
  if (subfolders.size) {
    const children = [...subfolders].sort(([a], [b]) => byName(a, b));
    sections.push('<ul>', ...children.map(([child, node]) => `<li>${renderFolder(child, node)}</li>`), '</ul>');
  }
  return [...sections, '</details>'].join('\n');
}

export function renderCoverageTree({ summary, coverage }) {
  const root = folder();
  for (const assembly of coverage.assemblies) {
    // Istanbul's Cobertura reporter encodes folder paths as dot-separated packages.
    // ReportGenerator preserves these as assembly names in its JSON summary.
    let current = root;
    for (const name of assembly.name.split('.').filter(Boolean)) {
      if (!current.subfolders.has(name)) current.subfolders.set(name, folder());
      current = current.subfolders.get(name);
    }
    current.files.push(...assembly.classesinassembly);
  }

  return [
    '## Frontend code coverage',
    '',
    '| Metric | Covered / total | Coverage |',
    '| --- | ---: | ---: |',
    `| Lines | ${summary.coveredlines} / ${summary.coverablelines} | ${percent(summary.linecoverage)} |`,
    `| Branches | ${summary.coveredbranches} / ${summary.totalbranches} | ${percent(summary.branchcoverage)} |`,
    '',
    ...[...root.subfolders].sort(([a], [b]) => byName(a, b)).map(([name, node]) => renderFolder(name, node)),
    ...(root.files.length ? [renderFolder('Root files', { subfolders: new Map(), files: root.files })] : []),
    '',
    'Download `frontend-coverage` under **Artifacts** for the raw reports.',
    '',
  ].join('\n');
}

if (import.meta.main) {
  process.stdout.write(renderCoverageTree(JSON.parse(readFileSync(process.argv[2], 'utf8'))));
}

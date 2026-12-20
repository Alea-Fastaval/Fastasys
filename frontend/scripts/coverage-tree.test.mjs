import assert from 'node:assert/strict';
import test from 'node:test';
import { renderCoverageTree } from './coverage-tree.mjs';

test('groups ReportGenerator packages beneath one closed app folder', () => {
  const file = (name, coverage, branchcoverage) => ({ name, coverage, branchcoverage });
  const result = renderCoverageTree({
    summary: {
      coveredlines: 10,
      coverablelines: 16,
      linecoverage: 62.5,
      coveredbranches: 0,
      totalbranches: 3,
      branchcoverage: 0,
    },
    coverage: {
      assemblies: [
        { name: 'app.features.activities', classesinassembly: [file('activity.service.ts', 0, 0)] },
        { name: 'app', classesinassembly: [file('app.ts', 100, null)] },
        { name: 'app.shared', classesinassembly: [file('a<&>.ts', 75, null)] },
      ],
    },
  });

  assert.match(result, /\| Lines \| 10 \/ 16 \| 62.5% \|/);
  assert.equal(result.match(/<summary>app<\/summary>/g)?.length, 1);
  assert.match(
    result,
    /<summary>app<\/summary>[\s\S]*app\.ts[\s\S]*<summary>features<\/summary>\n<ul>\n<li><details><summary>activities<\/summary>/,
  );
  assert.match(result, /activity\.service\.ts<\/code><\/td><td>0%<\/td><td>0%/);
  assert.match(result, /<summary>shared<\/summary>[\s\S]*a&lt;&amp;&gt;\.ts<\/code><\/td><td>75%<\/td><td>—/);
  assert.doesNotMatch(result, /<details open|app\.features/);
});

import { readFileSync, readdirSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import {
  Binary,
  BindingPipe,
  Conditional,
  LiteralPrimitive,
  parseTemplate,
  TmplAstTextAttribute,
} from '@angular/compiler';
import ts from 'typescript';

const isPrefix = value =>
  typeof value === 'string' && /^[a-zA-Z0-9_-]+(?:\.[a-zA-Z0-9_-]+)*\.[a-zA-Z0-9_-]*$/.test(value);
const isKey = value => typeof value === 'string' && /^[a-zA-Z0-9_-]+(?:\.[a-zA-Z0-9_-]+)+$/.test(value);

export function flattenTranslations(value, parent = '') {
  if (typeof value === 'string' && parent) return [parent];
  if (!value || typeof value !== 'object' || Array.isArray(value)) {
    throw new TypeError(`Expected a translation string or object at "${parent || '<root>'}".`);
  }
  return Object.entries(value).flatMap(([name, child]) => {
    if (!/^[a-zA-Z0-9_-]+$/.test(name)) {
      throw new TypeError(`Invalid translation key segment "${name}" at "${parent || '<root>'}".`);
    }
    return flattenTranslations(child, parent ? `${parent}.${name}` : name);
  });
}

function collectTemplate(source, path, references, required, prefixes) {
  function collectPipeInput(input) {
    if (input instanceof LiteralPrimitive && isKey(input.value)) required.add(input.value);
    else if (input instanceof Conditional) {
      collectPipeInput(input.trueExp);
      collectPipeInput(input.falseExp);
    }
  }
  function visit(value) {
    if (Array.isArray(value)) {
      value.forEach(visit);
    } else if (value && typeof value === 'object') {
      if (
        value instanceof Binary &&
        value.operation === '+' &&
        value.left instanceof LiteralPrimitive &&
        isPrefix(value.left.value)
      )
        prefixes.add(value.left.value);
      if (value instanceof BindingPipe && value.name === 'translate') collectPipeInput(value.exp);
      if ((value instanceof LiteralPrimitive || value instanceof TmplAstTextAttribute) && isKey(value.value)) {
        references.add(value.value);
      }
      for (const [key, child] of Object.entries(value)) {
        if (!/span$/i.test(key) && key !== 'i18n') visit(child);
      }
    }
  }
  visit(parseTemplate(source, path).nodes);
}

export function scanTranslationSource(source, path) {
  const references = new Set();
  const required = new Set();
  const prefixes = new Set();
  if (path.endsWith('.html')) {
    collectTemplate(source, path, references, required, prefixes);
  } else {
    function collectCallInput(input) {
      if (!input) return;
      if (ts.isStringLiteralLike(input) && isKey(input.text)) required.add(input.text);
      else if (ts.isParenthesizedExpression(input)) collectCallInput(input.expression);
      else if (ts.isConditionalExpression(input)) {
        collectCallInput(input.whenTrue);
        collectCallInput(input.whenFalse);
      }
    }
    const root = ts.createSourceFile(path, source, ts.ScriptTarget.Latest, true);
    function visit(node) {
      if (ts.isStringLiteralLike(node) && !ts.isLiteralTypeNode(node.parent) && isKey(node.text))
        references.add(node.text);
      if (
        ts.isPropertyAssignment(node) &&
        (ts.isIdentifier(node.name) || ts.isStringLiteral(node.name)) &&
        node.name.text === 'template' &&
        ts.isStringLiteralLike(node.initializer)
      ) {
        collectTemplate(node.initializer.text, path, references, required, prefixes);
      }
      if (
        ts.isBinaryExpression(node) &&
        node.operatorToken.kind === ts.SyntaxKind.PlusToken &&
        ts.isStringLiteralLike(node.left) &&
        isPrefix(node.left.text)
      )
        prefixes.add(node.left.text);
      if (ts.isTemplateExpression(node) && isPrefix(node.head.text)) prefixes.add(node.head.text);
      if (ts.isCallExpression(node) && ts.isPropertyAccessExpression(node.expression)) {
        const method = node.expression.name.text;
        if (method === 'translate') collectCallInput(node.arguments[0]);
        if (method === 'showTranslated') collectCallInput(node.arguments[1]);
      }
      ts.forEachChild(node, visit);
    }
    visit(root);
  }
  return { references, required, prefixes };
}

function difference(left, right) {
  return [...left].filter(key => !right.has(key)).sort();
}

export function compareTranslations(da, en, references, required = new Set(), dynamic = new Set()) {
  const daKeys = new Set(flattenTranslations(da));
  const enKeys = new Set(flattenTranslations(en));
  const keys = new Set([...daKeys, ...enKeys]);
  return {
    missingInDa: difference(enKeys, daKeys),
    missingInEn: difference(daKeys, enKeys),
    missingInBoth: difference(required, keys),
    unused: difference(keys, new Set([...references, ...dynamic])),
    staleDynamic: difference(dynamic, keys),
  };
}

export function isProductionSource(path) {
  path = path.replaceAll('\\', '/');
  return (
    /\.(?:ts|html)$/.test(path) &&
    !/\.(?:spec|test|d)\.ts$/.test(path) &&
    !/(?:^|\/)(?:__tests__|__mocks__|fixtures|testing|test-data)(?:\/|\.)/.test(path) &&
    !/(?:^|\/)test-(?:setup|providers)\.ts$/.test(path)
  );
}

function listSources(dir) {
  return readdirSync(dir, { withFileTypes: true })
    .flatMap(entry => (entry.isDirectory() ? listSources(join(dir, entry.name)) : join(dir, entry.name)))
    .filter(isProductionSource);
}

function run() {
  const frontend = fileURLToPath(new URL('../', import.meta.url));
  const readJson = path => JSON.parse(readFileSync(join(frontend, path), 'utf8'));
  const ownedPrefixes = new Map();
  const sources = listSources(join(frontend, 'src'));
  const references = new Set();
  const required = new Set();
  for (const path of sources) {
    const scan = scanTranslationSource(readFileSync(path, 'utf8'), path);
    ownedPrefixes.set(path, scan.prefixes);
    for (const key of scan.references) references.add(key);
    for (const key of scan.required) required.add(key);
  }

  const dynamic = new Set();
  for (const { source, prefix, suffixes } of readJson('scripts/translation-dynamic-keys.json')) {
    // Keep an explicit list of exact keys, tied to the production expression that uses them.
    if (!ownedPrefixes.get(join(frontend, source))?.has(prefix)) {
      throw new Error(`Invalid dynamic translation mapping: ${prefix} in ${source}.`);
    }
    for (const suffix of suffixes) {
      const key = prefix + suffix;
      if (!/^[a-zA-Z0-9_-]+$/.test(suffix) || dynamic.has(key)) {
        throw new Error(`Invalid or duplicated dynamic translation key: ${key}.`);
      }
      dynamic.add(key);
    }
  }

  const findings = compareTranslations(
    readJson('public/assets/i18n/da.json'),
    readJson('public/assets/i18n/en.json'),
    references,
    required,
    dynamic,
  );
  for (const [type, keys] of Object.entries(findings)) {
    if (!keys.length) continue;
    console.error(`${type} (${keys.length}):\n  ${keys.join('\n  ')}`);
    process.exitCode = 1;
  }
  if (!process.exitCode) console.log('Translation keys: Danish and English match, with no unused keys.');
}

if (process.argv[1] === fileURLToPath(import.meta.url)) run();

// Writes src/api/types.ts from docs/openapi.json, so that the client and the server cannot drift apart.
//   node scripts/api-types.mjs           write the file
//   node scripts/api-types.mjs --check   fail when the file is old
import { readFileSync, writeFileSync } from 'node:fs';

const api = JSON.parse(readFileSync(new URL('../../docs/openapi.json', import.meta.url), 'utf8'));
const target = new URL('../src/api/types.ts', import.meta.url);

function type(schema) {
  if (!schema || Object.keys(schema).length === 0) return 'unknown';
  if (schema.$ref) return schema.$ref.split('/').pop();
  if (schema.oneOf || schema.anyOf) {
    return [...new Set((schema.oneOf ?? schema.anyOf).map(type))].sort((a, b) => (a === 'null') - (b === 'null')).join(' | ');
  }
  if (schema.enum) return schema.enum.map((value) => (value === null ? 'null' : `'${value}'`)).join(' | ');
  const types = [schema.type ?? 'object'].flat();
  // .NET describes numbers as "number or text", because it also reads numbers in quotes. It always writes numbers.
  const known = types.filter((name) => !(name === 'string' && (types.includes('integer') || types.includes('number'))));
  return known
    .map((name) => {
      if (name === 'integer' || name === 'number') return 'number';
      if (name === 'array') {
        const item = type(schema.items);
        return item.includes(' ') ? `(${item})[]` : `${item}[]`;
      }
      if (name !== 'object') return name;
      if (!schema.properties) return `Record<string, ${schema.additionalProperties ? type(schema.additionalProperties) : 'unknown'}>`;
      return 'object';
    })
    .sort((a, b) => (a === 'null') - (b === 'null'))
    .join(' | ');
}

let text = '// Written by scripts/api-types.mjs from docs/openapi.json. Do not edit.\n';
for (const [name, schema] of Object.entries(api.components.schemas).sort(([a], [b]) => (a < b ? -1 : 1))) {
  if (schema.properties) {
    const required = new Set(schema.required ?? []);
    const lines = Object.entries(schema.properties).map(([key, value]) => `  ${key}${required.has(key) ? '' : '?'}: ${type(value)};`);
    text += `\nexport interface ${name} {\n${lines.join('\n')}\n}\n`;
  } else {
    text += `\nexport type ${name} = ${type(schema)};\n`;
  }
}

if (process.argv.includes('--check')) {
  if (readFileSync(target, 'utf8') !== text) {
    console.error('src/api/types.ts is old. Run: npm run api-types');
    process.exit(1);
  }
} else {
  writeFileSync(target, text);
}

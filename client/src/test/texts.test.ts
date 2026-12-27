import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';
import { en } from '../i18n/en';
import { fi } from '../i18n/fi';
import { finnish, serverMessage } from '../i18n/server';

const root = join(import.meta.dirname, '../../../src/SecurityAudit');
const server = readdirSync(root, { recursive: true, encoding: 'utf8' })
  .filter((name) => name.endsWith('.cs') && !/^(bin|obj)\b/.test(name))
  .map((name) => readFileSync(join(root, name), 'utf8'))
  .join('\n');
const found = (pattern: RegExp) => [...new Set([...server.matchAll(pattern)].map((match) => match[1] ?? ''))];
const places = (text: string) => [...text.matchAll(/\{(\w+)\}/g)].map((match) => match[1]).sort();

describe('texts', () => {
  it('has the same places for values in both languages', () => {
    expect(Object.keys(fi).sort()).toEqual(Object.keys(en).sort());
    for (const key of Object.keys(en) as (keyof typeof en)[]) {
      expect(en[key], key).not.toBe('');
      expect(places(fi[key]), key).toEqual(places(en[key]));
      if (key.endsWith('_one')) expect(en, key).toHaveProperty([key.slice(0, -4)]);
    }
  });

  it('has a Finnish text for every field message of the server', () => {
    const messages = found(/Invalid\([\w"]+, "([^"]+)"\)/g);
    expect(messages.length).toBeGreaterThan(25);
    expect(messages.filter((message) => !(message in finnish))).toEqual([]);
    const composed = found(/Invalid\([\w"]+, \$"([^"]+)"\)/g).map((message) => message.replace(/\{[^}]+\}/g, '7'));
    expect(composed.length).toBeGreaterThan(3);
    expect(composed.filter((message) => serverMessage(message, 'fi') === message)).toEqual([]);
  });

  it('has a text for every error code and every event of the audit log', () => {
    const codes = [...found(/new AppException\([\w.]+, "(\w+)"/g), ...found(/Conflict\("(\w+)"/g)];
    expect(codes.length).toBeGreaterThan(25);
    expect(codes.filter((code) => code !== 'invalid' && !(`error.${code}` in en))).toEqual([]);
    const events = found(/audit\.Add\("([^"]+)"/g);
    expect(events.length).toBeGreaterThan(40);
    expect(events.filter((event) => !(`audit.${event}` in en))).toEqual([]);
  });
});

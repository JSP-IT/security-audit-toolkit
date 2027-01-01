import { cleanup, render, screen } from '@testing-library/react';
import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';
import { afterEach, describe, expect, it } from 'vitest';
import { ApiError } from '../api/client';
import { LanguageProvider, useText } from '../i18n';
import { en } from '../i18n/en';
import { fi } from '../i18n/fi';
import { finnish, serverMessage } from '../i18n/server';

const root = join(import.meta.dirname, '../../../src/SecurityAudit');
const files = readdirSync(root, { recursive: true, encoding: 'utf8' })
  .filter((name) => name.endsWith('.cs') && !/^(bin|obj)\b/.test(name))
  .map((name) => ({ name, text: readFileSync(join(root, name), 'utf8') }));
const server = files.map((file) => file.text).join('\n');
const all = (pattern: RegExp, text = server) => [...new Set([...text.matchAll(pattern)].map((match) => match[1] ?? ''))];
const places = (text: string) => [...text.matchAll(/\{(\w+)\}/g)].map((match) => match[1]).sort();
const missing = (keys: string[]) => keys.filter((key) => !(key in en) || !(key in fi));
const camel = (name: string) => name.charAt(0).toLowerCase() + name.slice(1);

/** What is wrong in a file: the code and the names of its values, from the place where the server refuses the file. */
const refusals = [...server.matchAll(/AppException\.File\("(\w+)", (.*)/g)].map((match) => ({
  code: match[1] ?? '',
  values: [...(match[2] ?? '').matchAll(/, \("(\w+)", /g)].map((value) => value[1] ?? '').sort(),
}));

function Failure({ error }: { error: ApiError }) {
  return <p role="alert">{useText().error(error)}</p>;
}

function said(language: 'en' | 'fi', error: ApiError): string {
  localStorage.setItem('language', language);
  render(
    <LanguageProvider>
      <Failure error={error} />
    </LanguageProvider>,
  );
  const text = screen.getByRole('alert').textContent;
  cleanup();
  return text;
}

afterEach(cleanup);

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
    const messages = all(/Invalid\([\w"]+, "([^"]+)"\)/g);
    expect(messages.length).toBeGreaterThan(25);
    expect(messages.filter((message) => !(message in finnish))).toEqual([]);
    const composed = all(/Invalid\([\w"]+, \$"([^"]+)"\)/g).map((message) => message.replace(/\{[^}]+\}/g, '7'));
    expect(composed.length).toBeGreaterThan(3);
    const unknown = serverMessage('A message of a newer server', 'fi');
    expect(unknown).toBe('Tiedoissa on virhe.');
    expect(composed.filter((message) => [message, unknown].includes(serverMessage(message, 'fi')))).toEqual([]);
  });

  it('has a text for every error code of the server', () => {
    const codes = all(/new AppException\([\w.]+, "(\w+)"/g).concat(all(/Conflict\("(\w+)"/g), refusals.map((r) => r.code));
    expect(codes.length).toBeGreaterThan(40);
    expect(missing(codes.filter((code) => code !== 'invalid').map((code) => `error.${code}`))).toEqual([]);
    // Every place that makes an error is one of the three above.
    expect(server.match(/new AppException\(/g)?.length).toBe(server.match(/new AppException\([\w.]+, "\w+"/g)?.length);
    expect(server.match(/AppException\.File\((?!string code)/g)?.length).toBe(refusals.length);
  });

  it('has a place in the text for exactly the values that the server sends with the code', () => {
    expect(refusals.length).toBeGreaterThan(18);
    for (const { code, values } of refusals) {
      expect(places(en[`error.${code}` as keyof typeof en]), code).toEqual(values);
    }
  });

  it('has a text for every event of the audit log and every name in its details', () => {
    const events = all(/audit\.Add\("([^"]+)"/g);
    expect(events.length).toBeGreaterThan(40);
    expect(missing([...events, 'assessment.completed', 'assessment.submitted', 'assessment.reopened', 'webhook.created', 'webhook.changed'].map((event) => `audit.${event}`))).toEqual([]);
    // Only one event has a name that is put together from parts: the three states above.
    expect(server.match(/audit\.Add\(\$"/g)?.length).toBe(1);
    const names = ['actor.system', 'actor.server', 'actor.sso', 'user.active', 'user.disabled', 'user.platformAdmin', 'report.notRedacted', 'redacted.value', 'redacted.key', 'redacted.token'];
    expect(missing(names)).toEqual([]);
    // An event without a detail in words: no "system", "server" or "disabled=True" of the program.
    expect(all(/actor: "([^"]+)"/g).filter((actor) => !/^\{actor\.\w+\}$/.test(actor))).toEqual([]);
  });

  it('has a text for every value of the server that the pages show', () => {
    const shown = { Role: 'role', Severity: 'severity', ControlResult: 'result', AssessmentStatus: 'assessmentStatus', RiskStatus: 'riskStatus', ActionStatus: 'actionStatus', FindingStatus: 'findingStatus', DeliveryStatus: 'deliveryStatus' };
    for (const [type, prefix] of Object.entries(shown)) {
      const body = new RegExp(`public enum ${type}\\s*\\{([^}]+)\\}`).exec(server)?.[1] ?? '';
      const values = all(/(\w+) = \d/g, body);
      expect(values.length, type).toBeGreaterThan(2);
      expect(missing(values.map((value) => `${prefix}.${camel(value)}`))).toEqual([]);
    }
    const adapters = files.filter((file) => /Imports.(Adapters|AssetInventory|PrivacyTools)\.cs$/.test(file.name)).map((file) => file.text).join('\n');
    const keys = all(/public string Key => "([^"]+)"/g, adapters);
    expect(keys.length).toBe(8);
    expect(missing(keys.flatMap((key) => [`adapter.${key}`, `adapterText.${key}`]))).toEqual([]);
    const facts = all(/\["(\w+)"\] = /g, adapters).concat(all(/Counts = \[([^\]]+)\]/g, adapters).flatMap((list) => all(/"(\w+)"/g, list)));
    expect(facts.length).toBeGreaterThan(20);
    expect(missing(facts.map((fact) => `fact.${fact}`))).toEqual([]);
    expect(missing(['pass', 'attention', 'fail'].map((outcome) => `outcome.${outcome}`))).toEqual([]);
  });

  it('has a text for every event of a webhook and every reason why it did not go', () => {
    const webhooks = files.filter((file) => file.name.includes('Webhook')).map((file) => file.text).join('\n');
    const events = all(/public const string \w+ = "([\w.]+)"/g, webhooks);
    expect(events.length).toBe(3);
    const reasons = all(/\("(\w+)", (?:true|false), /g, webhooks);
    expect(reasons.length).toBeGreaterThan(8);
    expect(missing([...events.map((event) => `webhookEvent.${event}`), ...reasons.map((reason) => `webhookError.${reason}`), 'webhookState.on', 'webhookState.off'])).toEqual([]);
  });

  it('has every text of the reports and the marks of hidden information in Finnish too', () => {
    const pairs = [...server.matchAll(/\["([\w.]+)"\] = \(\s*"([^"]+)",\s*"([^"]+)"\)/g)];
    expect(pairs.length).toBeGreaterThan(90);
    expect(pairs.filter(([, , english, suomeksi]) => english === suomeksi).map(([, key]) => key)).toEqual([]);
  });

  it('tells in Finnish why an imported file was refused, with nothing of the English message', () => {
    const values = { row: '3', column: 'encrypted', adapter: 'restore-evidence', version: '9', supported: '1', known: 'a, b', fields: '1', header: '2', max: '10' };
    for (const { code } of refusals) {
      const error = new ApiError(422, code, 'English from the server', {}, values);
      const [english, suomeksi] = [said('en', error), said('fi', error)];
      expect(suomeksi, code).not.toBe(english);
      expect(suomeksi, code).not.toMatch(/English|\{|\}|\b(the|is|row|file|value|not)\b/i);
    }
    expect(said('fi', new ApiError(422, 'import_row_flag', 'Row 3: encrypted must be yes or no.', {}, { row: '3', column: 'encrypted' }))).toBe('Rivi 3, sarake encrypted: arvon pitää olla kyllä tai ei.');
    expect(said('fi', new ApiError(422, 'import_version', 'x', {}, values))).toBe('Muoto on Palautustesti (restore-evidence), mutta sen versiota 9 ei tueta. Tuettu versio: 1.');
  });

  it('writes the names in the audit log in the language of the reader', () => {
    localStorage.setItem('language', 'fi');
    function Line() {
      return <p>{useText().named('Ville: {role.contributor}, R-1 {severity.low} {ei.ole} {x}')}</p>;
    }
    render(
      <LanguageProvider>
        <Line />
      </LanguageProvider>,
    );
    expect(screen.getByText('Ville: Osallistuja, R-1 Matala {ei.ole} {x}')).toBeTruthy();
  });
});

import { readFile } from 'node:fs/promises';
import { join } from 'node:path';
import AxeBuilder from '@axe-core/playwright';
import { expect, test, type BrowserContext, type Locator, type Page } from '@playwright/test';

/**
 * The acceptance path of the whole application, only with its pages: an empty installation, the first administrator, an
 * organisation, people, an assessment, an imported report as evidence, a risk, its remediation and verification, and the
 * management report. Every page on the way is also checked for accessibility and for errors in the browser.
 */
test.describe.configure({ mode: 'serial' });

const Examples = join(import.meta.dirname, '../../examples');
const Password = 'a long sentence for tests';
let admin: BrowserContext;
let auditor: BrowserContext;
let page: Page;
let auditorPage: Page;
let organization = '';
const problems: string[] = [];

function watch(p: Page) {
  p.on('pageerror', (error) => problems.push(String(error)));
  p.on('console', (message) => {
    // Refused requests are written to the console too; the test looks at them on the page.
    if (message.type() === 'error' && !message.text().startsWith('Failed to load resource')) problems.push(message.text());
  });
  return p;
}

async function accessible(p: Page) {
  await p.waitForLoadState('networkidle');
  // A button is pale while its request is on the way.
  await expect(p.locator('button[type=submit]:disabled')).toHaveCount(0);
  const { violations } = await new AxeBuilder({ page: p }).analyze();
  expect(violations.map((v) => `${v.id}: ${v.nodes.map((n) => `${n.target.join(' ')} ${n.any[0]?.message ?? ""}`).join(', ')}`)).toEqual([]);
}

async function open(p: Page, link: string, heading = link) {
  await p.getByRole('navigation', { name: 'Main menu' }).getByRole('link', { name: link, exact: true }).click();
  await expect(p.getByRole('heading', { level: 1, name: heading })).toBeVisible();
}

const inDays = (days: number) => new Date(Date.now() + days * 86_400_000).toISOString().slice(0, 10);
const button = (where: Page | Locator, name: string) => where.getByRole('button', { name, exact: true });

test.beforeAll(async ({ browser }) => {
  admin = await browser.newContext({ acceptDownloads: true });
  auditor = await browser.newContext({ acceptDownloads: true });
  page = watch(await admin.newPage());
  auditorPage = watch(await auditor.newPage());
});

test.afterAll(async () => {
  await admin.close();
  await auditor.close();
});

test('the first administrator needs the code of the server', async () => {
  await page.goto('/');
  await expect(page.getByRole('heading', { name: 'First administrator' })).toBeVisible();
  await accessible(page);
  await page.getByLabel('Setup code').fill('a wrong code');
  await page.getByLabel('Name').fill('Alex Admin');
  await page.getByLabel('Email address').fill('alex@example.com');
  await page.getByLabel('New password').fill(Password);
  await button(page, 'Create the account').click();
  await expect(page.getByRole('alert')).toHaveText('The setup code is wrong.');
  await expect(page.getByLabel('Setup code')).toBeFocused();
  await page.getByLabel('Setup code').fill(process.env.E2E_SETUP_CODE ?? '');
  await page.getByLabel('New password').fill(Password);
  await button(page, 'Create the account').click();
  await expect(page.getByRole('heading', { name: 'Organisations', level: 1 })).toBeVisible();
});

test('an organisation is created and guides the first steps', async () => {
  await button(page.getByRole('main'), 'New organisation').first().click();
  const dialog = page.getByRole('dialog');
  await accessible(page);
  await dialog.getByLabel('Name').fill('Example Works Ltd');
  await dialog.getByLabel('Language of the content').selectOption('en');
  await button(dialog, 'Create').click();
  await expect(page.getByRole('heading', { name: 'Dashboard' })).toBeVisible();
  organization = new URL(page.url()).pathname;
  expect(organization).toMatch(/^\/o\/[0-9a-f-]{36}$/);
  await expect(page.getByText('First steps')).toBeVisible();
  await accessible(page);
});

test('an auditor joins with a link that works once', async ({ browser }) => {
  await page.getByRole('link', { name: 'Add the people' }).click();
  await button(page, 'Add a person').click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Name').fill('Andrea Auditor');
  await dialog.getByLabel('Email address').fill('andrea@example.com');
  await dialog.getByLabel('Role').selectOption({ label: 'Auditor' });
  await button(dialog, 'Add').click();
  const link = await page.getByRole('dialog', { name: 'Password link' }).getByRole('textbox').inputValue();
  await button(page.getByRole('dialog'), 'Close').last().click();
  await expect(page.getByText('Has no password yet')).toBeVisible();
  await accessible(page);

  await auditorPage.goto(link);
  await expect(auditorPage.getByText('Welcome, Andrea Auditor.')).toBeVisible();
  await auditorPage.getByLabel('New password').fill(Password);
  await button(auditorPage, 'Save and sign in').click();
  await expect(auditorPage.getByRole('heading', { name: 'Dashboard' })).toBeVisible();
  await expect(auditorPage.getByRole('link', { name: 'Users' })).toHaveCount(0);

  const other = await browser.newContext();
  const again = await other.newPage();
  await again.goto(link);
  await expect(again.getByRole('alert')).toBeVisible();
  await other.close();
});

test('an assessment is made from a template', async () => {
  await open(auditorPage, 'Assessments');
  await expect(auditorPage.getByText('No assessments yet')).toBeVisible();
  await button(auditorPage.getByRole('main'), 'New assessment').first().click();
  const dialog = auditorPage.getByRole('dialog');
  await dialog.getByLabel('Title').fill('Recovery check');
  await dialog.getByLabel('Template').selectOption({ label: await dialog.getByLabel('Template').locator('option', { hasText: 'Recovery readiness' }).innerText() });
  await dialog.getByLabel('Lead').selectOption({ label: 'Andrea Auditor' });
  await dialog.getByLabel('Due').fill(inDays(30));
  await dialog.getByLabel('Scope').fill('All servers');
  await button(dialog, 'Create').click();
  await expect(auditorPage.getByRole('heading', { name: 'Recovery check' })).toBeVisible();
  await accessible(auditorPage);
});

test('a report is checked, imported and linked to a control as evidence', async () => {
  await open(auditorPage, 'Imports');
  await auditorPage.getByRole('main').getByRole('link', { name: 'Import a report' }).first().click();
  await auditorPage.getByLabel('File').setInputFiles({ name: 'notes.json', mimeType: 'application/json', buffer: Buffer.from('{"something":"else"}') });
  await button(auditorPage, 'Check the file').click();
  await expect(auditorPage.getByRole('alert')).toBeVisible();
  await auditorPage.getByLabel('File').setInputFiles(join(Examples, 'imports/restore-evidence.json'));
  await button(auditorPage, 'Check the file').click();
  await expect(auditorPage.getByRole('table', { name: 'Findings' })).toBeVisible();
  await auditorPage.getByLabel('Link to an assessment').selectOption({ label: 'Recovery check' });
  await auditorPage.getByRole('checkbox').first().check();
  await accessible(auditorPage);
  await button(auditorPage, 'Import').click();
  await expect(auditorPage.getByText('Saved as evidence:')).toBeVisible();
  await accessible(auditorPage);
});

test('a finding becomes a risk with an owner and a due date', async () => {
  await auditorPage.getByRole('button', { name: /^Create a risk of:/ }).first().click();
  const dialog = auditorPage.getByRole('dialog');
  await dialog.getByLabel('Title').fill('The database cannot be restored');
  await dialog.getByLabel('Likelihood').selectOption('4');
  await dialog.getByLabel('Impact').selectOption('5');
  await expect(dialog.getByText('Risk score 20:')).toBeVisible();
  await dialog.getByLabel('Owner').selectOption({ label: 'Alex Admin' });
  await dialog.getByLabel('Due').fill(inDays(14));
  await dialog.getByLabel('Remediation').fill('Repair the job and repeat the test.');
  await accessible(auditorPage);
  await button(dialog, 'Create').click();
  await expect(dialog).toHaveCount(0);

  await open(auditorPage, 'Risks');
  await expect(auditorPage.getByRole('link', { name: '1 open risk, likelihood 4, impact 5: Critical' })).toBeVisible();
  await auditorPage.getByLabel('Severity').selectOption('critical');
  await auditorPage.getByLabel('Status').selectOption('inTreatment');
  await expect(auditorPage.getByRole('heading', { name: 'Nothing found' })).toBeVisible();
  await auditorPage.getByLabel('Status').selectOption('open');
  await auditorPage.getByRole('link', { name: 'The database cannot be restored' }).click();
  await expect(auditorPage.getByRole('heading', { name: 'R-1 The database cannot be restored' })).toBeVisible();
});

test('an action is assigned, done, and the risk is verified by another person', async () => {
  await button(auditorPage, 'New action').click();
  const dialog = auditorPage.getByRole('dialog');
  await dialog.getByLabel('Title').fill('Repair the backup job');
  await dialog.getByLabel('Assignee').selectOption({ label: 'Alex Admin' });
  await dialog.getByLabel('Due').fill(inDays(7));
  await button(dialog, 'Save').click();
  await expect(dialog).toHaveCount(0);
  await accessible(auditorPage);

  // The dialog shows what goes to the file before it is saved.
  await button(auditorPage, 'Take to another application').click();
  await expect(button(dialog, 'Save a file (0)')).toBeDisabled();
  await dialog.getByRole('checkbox', { name: 'Repair the backup job' }).check();
  await accessible(auditorPage);
  const saving = auditorPage.waitForEvent('download');
  await button(dialog, 'Save a file (1)').click();
  const file = JSON.parse(await readFile(await (await saving).path(), 'utf8')) as { format: string; actions: { title: string; dueOn: string; risk: { number: number } }[] };
  expect(file.format).toBe('business-suite/corrective-actions');
  expect(file.actions).toMatchObject([{ title: 'Repair the backup job', dueOn: inDays(7), risk: { number: 1 } }]);
  expect(JSON.stringify(file)).not.toContain('Alex');
  await expect(dialog).toHaveCount(0);

  // The report shows the action that is still open.
  const report = await makeReport(auditorPage, 'Executive summary', 'json');
  expect(JSON.stringify(report)).toContain('Repair the backup job');

  await open(page, 'Actions');
  await page.getByRole('button', { name: /^Start/ }).click();
  await expect(page.getByRole('cell', { name: 'In progress' })).toBeVisible();
  await accessible(page);
  await page.getByRole('button', { name: /^Mark as done/ }).click();
  await expect(page.getByRole('cell', { name: 'Done', exact: true })).toBeVisible();
  await page.getByRole('link', { name: /The database cannot be restored/ }).click();
  await button(page, 'Send to verification').click();
  await button(page.getByRole('dialog'), 'Send to verification').click();
  await expect(page.getByText('The work is done and waits for an auditor to verify it.')).toBeVisible();

  await open(auditorPage, 'Risks');
  await auditorPage.getByRole('link', { name: 'The database cannot be restored' }).click();
  await button(auditorPage, 'Verify and close').click();
  await auditorPage.getByRole('dialog').getByLabel('How was it verified?').fill('The new restore test succeeded.');
  await button(auditorPage.getByRole('dialog'), 'Verify and close').click();
  await expect(auditorPage.getByText('Verified and closed by Andrea Auditor')).toBeVisible();
});

test('a webhook is set up, and a failed test tells the reason', async () => {
  await page.goto(`${organization}/settings/webhook`);
  await expect(page.getByLabel('Send events')).not.toBeChecked();
  await expect(page.getByRole('heading', { name: 'Sent events' })).toHaveCount(0);
  const address = page.getByLabel('Address of the receiver');
  await page.getByRole('textbox', { name: 'Name' }).fill('Ticket system');
  await address.fill('https://127.0.0.1/hook');
  await page.getByLabel('Send events').check();
  await page.getByLabel('An assessment is completed').check();
  await button(page, 'Save').click();
  await expect(address).toBeFocused();
  await expect(page.getByText('The server does not allow connections to this address.').first()).toBeVisible();
  await accessible(page);
  // A name that nothing ever has: this test sends nothing to anyone.
  await address.fill('https://receiver.invalid/hook');
  await button(page, 'Save').click();
  const dialog = page.getByRole('dialog', { name: 'The new secret' });
  expect(await dialog.getByRole('textbox').inputValue()).toMatch(/^[A-Za-z0-9+/]{43}=$/);
  await accessible(page);
  await button(dialog, 'Close').last().click();
  await expect(page.getByText('No events yet')).toBeVisible();
  await button(page, 'Send a test').click();
  await expect(page.getByRole('alert')).toHaveText('No connection to the receiver.');
  await expect(page.getByRole('cell', { name: 'Failed' })).toBeVisible();
  await accessible(page);
  await page.getByLabel('Any status').selectOption('delivered');
  await expect(page.getByText('Nothing found')).toBeVisible();
  await page.getByRole('link', { name: '← Webhooks' }).click();
  await expect(page.getByRole('link', { name: 'Ticket system' })).toBeVisible();
  await accessible(page);
});

test('the auditor reads the audit log but not the other settings', async () => {
  await open(auditorPage, 'Settings');
  await expect(auditorPage.getByRole('link', { name: 'People' })).toHaveCount(0);
  await auditorPage.getByRole('link', { name: 'Audit log' }).click();
  await expect(auditorPage.getByRole('cell', { name: 'Webhook tested' })).toBeVisible();
  await accessible(auditorPage);
  await auditorPage.goto(`${organization}/settings/members`);
  await expect(auditorPage.getByRole('heading', { name: 'Categories' })).toBeVisible();
});

test('every control is assessed and the assessment is completed', async () => {
  await open(auditorPage, 'Assessments');
  await auditorPage.getByRole('link', { name: 'Recovery check' }).click();
  const controls = auditorPage.locator('.control');
  await expect(controls.first()).toBeVisible();
  const count = await controls.count();
  expect(count).toBeGreaterThan(5);
  for (let i = 0; i < count; i++) {
    const control = controls.nth(i);
    const head = control.locator('.control-head');
    await head.click();
    await control.getByRole('radio', { name: i === 1 ? 'Partly met' : 'Met', exact: true }).check({ force: true });
    await control.getByLabel('Notes').fill(`Checked ${i + 1}`);
    await button(control, 'Save').click();
    await expect(head).toContainText(i === 1 ? 'Partly met' : 'Met');
    await expect(head).not.toContainText('Not assessed');
    if (i === 0) await accessible(auditorPage);
    await head.click();
  }
  await button(auditorPage, 'Complete').click();
  await button(auditorPage.getByRole('dialog'), 'Complete').click();
  await expect(auditorPage.getByText('The assessment is complete.')).toBeVisible();
  await expect(button(auditorPage, 'Save')).toHaveCount(0);

  await page.getByRole('link', { name: 'Ticket system' }).click();
  await button(page, 'Refresh').click();
  await expect(page.getByRole('cell', { name: 'An assessment is completed Recovery check' })).toBeVisible();
});

async function makeReport(p: Page, kind: string, format: 'pdf' | 'csv' | 'json') {
  await open(p, 'Reports');
  await p.getByRole('radio', { name: kind }).check();
  await p.getByLabel('Format', { exact: true }).selectOption(format);
  const download = p.waitForEvent('download');
  await button(p, 'Download the report').click();
  const file = await download;
  expect(file.suggestedFilename()).toMatch(new RegExp(`\\.${format}$`));
  const content = await readFile(await file.path());
  return format === 'json' ? (JSON.parse(content.toString('utf8')) as unknown) : content.toString('latin1');
}

test('the management report is downloaded in every format', async () => {
  const pdf = await makeReport(page, 'Executive summary', 'pdf');
  expect(String(pdf).startsWith('%PDF-')).toBe(true);
  expect(String(pdf).length).toBeGreaterThan(10_000);
  await accessible(page);
  expect(JSON.stringify(await makeReport(page, 'Technical assessment report', 'json'))).toContain('Checked 1');
  expect(await makeReport(page, 'Remediation action plan', 'csv')).toBeTruthy();
  await open(page, 'Dashboard');
  await expect(page.getByText('Latest result')).toBeVisible();
  await accessible(page);
});

test('an organisation is hidden from people outside it', async () => {
  await open(page, 'Organisations');
  await button(page.getByRole('main'), 'New organisation').first().click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Name').fill('Another Company Ltd');
  await button(dialog, 'Create').click();
  await expect(page.getByRole('heading', { name: 'Dashboard' })).toBeVisible();
  const other = new URL(page.url()).pathname;
  expect(other).not.toBe(organization);
  await expect(page.getByLabel('Organisation')).toHaveValue(other.slice(3));
  await open(page, 'Risks');
  await expect(page.getByText('No risks yet')).toBeVisible();

  await auditorPage.goto(`${other}/risks`);
  await expect(auditorPage.getByRole('heading', { level: 1, name: 'This page does not exist' })).toBeVisible();
  expect((await auditor.request.get(`/api/v1/organizations/${other.slice(3)}/risks`)).status()).toBe(404);
});

test('the pages work in Finnish, in the dark and on a phone', async () => {
  await page.goto('/account');
  await page.getByLabel('Language').selectOption('fi');
  await button(page, 'Save').click();
  await expect(page.locator('html')).toHaveAttribute('lang', 'fi');
  await page.setViewportSize({ width: 390, height: 800 });
  await page.emulateMedia({ colorScheme: 'dark' });
  for (const [path, heading] of [['', 'Yleiskuva'], ['/assessments', 'Katselmukset'], ['/evidence', 'Näyttö'], ['/risks', 'Riskit'], ['/reports', 'Raportit'], ['/settings/webhook', 'Asetukset'], ['/settings/audit', 'Asetukset']] as const) {
    await page.goto(organization + path);
    await expect(page.getByRole('heading', { level: 1, name: heading })).toBeVisible();
    await accessible(page);
    expect(await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)).toBeLessThanOrEqual(0);
  }
  await button(page, 'Avaa valikko').click();
  await page.getByRole('navigation', { name: 'Päävalikko' }).getByRole('link', { name: 'Tuonnit' }).click();
  await expect(page.getByRole('heading', { level: 1, name: 'Tuonnit' })).toBeVisible();
});

test('a rejected import is explained in Finnish', async () => {
  await page.goto(`${organization}/imports/new`);
  const refused = async (name: string, content: string, text: string) => {
    await page.getByLabel('Tiedosto').setInputFiles({ name, mimeType: 'application/octet-stream', buffer: Buffer.from(content) });
    await button(page, 'Tarkista tiedosto').click();
    // The whole text: nothing of the server's English message is beside it.
    await expect(page.getByRole('alert')).toHaveText(text);
  };
  await refused('laitteet.csv', 'asset_v1;encrypted\nKone;ehkä\n', 'Rivi 2, sarake encrypted: arvon pitää olla kyllä tai ei.');
  await refused('raportti.json', '{"format":"security-audit-findings","version":9}', 'Muoto on Muun työkalun havainnot (JSON), mutta sen versiota 9 ei tueta. Tuettu versio: 1.');
  await refused('raportti.json', '{', 'Tiedosto ei ole kelvollista JSONia.');
  await accessible(page);
});

test('the language and the theme follow the cookie of the start page', async () => {
  const host = new URL(page.url()).hostname;
  const given = (language: string, theme: string) => admin.addCookies([{ name: 'workbench_preferences', value: `language=${language}&theme=${theme}&domain=${host}`, domain: host, path: '/' }]);
  await page.setViewportSize({ width: 1200, height: 800 });
  expect((await admin.cookies()).map((cookie) => cookie.name)).not.toContain('workbench_preferences');
  await given('en', 'dark');
  await page.goto(organization);
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark');
  await expect(page.getByRole('heading', { level: 1, name: 'Dashboard' })).toBeVisible();
  await button(page, 'Use the light theme').click();
  expect((await admin.cookies()).find((cookie) => cookie.name === 'workbench_preferences')?.value).toBe(`language=en&theme=light&domain=${host}`);
  await given('fi', 'dark');
  await page.evaluate(() => window.dispatchEvent(new Event('focus')));
  await expect(page.getByRole('heading', { level: 1, name: 'Yleiskuva' })).toBeVisible();
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark');
});

test('signing out ends the session, and the browser reported no errors', async () => {
  await button(auditorPage, 'Sign out').click();
  await expect(auditorPage.getByRole('heading', { name: 'Sign in' })).toBeVisible();
  expect((await auditor.request.get('/api/v1/me')).status()).toBe(401);
  await auditorPage.getByLabel('Email address').fill('andrea@example.com');
  await auditorPage.getByLabel('Password').fill('not the password');
  await button(auditorPage, 'Sign in').click();
  await expect(auditorPage.getByRole('alert')).toBeVisible();
  await auditorPage.getByLabel('Password').fill(Password);
  await button(auditorPage, 'Sign in').click();
  await expect(auditorPage.getByRole('heading', { name: 'Dashboard' })).toBeVisible();
  expect(problems).toEqual([]);
});

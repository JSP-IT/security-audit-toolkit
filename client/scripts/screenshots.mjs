// Takes the pictures of the README from an installation with demonstration data. Used by scripts/screenshots.sh:
//   node scripts/screenshots.mjs http://127.0.0.1:8511 en|fi <folder>
import { writeFileSync } from 'node:fs';
import { chromium } from '@playwright/test';

const [base, language, folder] = process.argv.slice(2);
if (!base || !['en', 'fi'].includes(language) || !folder) throw new Error('Usage: node scripts/screenshots.mjs <address> en|fi <folder>');
const header = { 'X-Requested-With': 'security-audit-toolkit' };
const browser = await chromium.launch({ channel: 'chrome' });
try {
  const context = await browser.newContext({ locale: language === 'fi' ? 'fi-FI' : 'en-GB', timezoneId: 'Europe/Helsinki', reducedMotion: 'reduce', viewport: { width: 1280, height: 860 } });
  const api = async (path) => {
    const response = await context.request.get(`${base}/api/v1/${path}`);
    if (!response.ok()) throw new Error(`${path}: ${response.status()}`);
    return response;
  };
  const signIn = await context.request.post(`${base}/api/v1/sign-in`, { headers: header, data: { email: 'auditor@example.com', password: 'demo-password-1234' } });
  if (!signIn.ok()) throw new Error(`Sign-in: ${signIn.status()}`);
  const me = await (await api('me')).json();
  if (me.language !== language) throw new Error(`The demonstration data is not in ${language}`);
  const org = me.organizations[0].id;
  // Only an administrator can hide the first steps.
  const admin = await browser.newContext();
  await admin.request.post(`${base}/api/v1/sign-in`, { headers: header, data: { email: 'admin@example.com', password: 'demo-password-1234' } });
  const hidden = await admin.request.post(`${base}/api/v1/organizations/${org}/onboarding/dismiss`, { headers: header });
  if (!hidden.ok()) throw new Error(`First steps: ${hidden.status()}`);
  const first = async (path) => (await (await api(`organizations/${org}/${path}`)).json()).items[0].id;
  const assessment = await first('assessments?status=inProgress');
  const risk = await first('risks?status=inTreatment');
  const page = await context.newPage();
  const picture = async (name, path, { height = 860, width = 1280, scheme = 'light', before } = {}) => {
    await page.setViewportSize({ width, height });
    await page.emulateMedia({ colorScheme: scheme });
    await page.goto(`${base}/o/${org}${path}`);
    await page.waitForLoadState('networkidle');
    if ((await page.locator('html').getAttribute('lang')) !== language) throw new Error('The page is in the wrong language');
    await before?.();
    await page.screenshot({ path: `${folder}/${name}.png` });
    console.log(`${folder}/${name}.png`);
  };
  await picture('dashboard', '', { height: 1180 });
  await picture('assessment', `/assessments/${assessment}`, {
    before: async () => {
      await page.locator('.control-head').nth(1).click();
      await page.waitForLoadState('networkidle');
    },
  });
  await picture('risks', '/risks', { height: 900 });
  await picture('risk', `/risks/${risk}`);
  await picture('corrective-actions', '/actions', {
    before: async () => {
      await page.getByRole('button', { name: language === 'fi' ? 'Vie toiseen sovellukseen' : 'Take to another application' }).click();
      await page.getByRole('dialog').getByRole('checkbox').first().check();
    },
  });
  await picture('import', `/imports/${await first('imports')}`);
  await picture('reports', '/reports', { height: 760 });
  await picture('dashboard-dark', '', { scheme: 'dark' });
  await picture('phone', '', { width: 390, height: 844 });
  const completed = await first('assessments?status=completed');
  writeFileSync(`${folder}/report.pdf`, await (await api(`organizations/${org}/reports/executive?format=pdf&language=${language}&assessmentId=${completed}`)).body());
} finally {
  await browser.close();
}

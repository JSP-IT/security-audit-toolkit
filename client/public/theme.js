// The theme before the first paint, so that a dark page does not flash white. The same rules are in src/preferences.ts and
// src/theme.ts, and a test compares them. This is a file of its own because the Content Security Policy allows no inline scripts.
{
  const cookie = document.cookie.split('; ').find((part) => part.startsWith('workbench_preferences='));
  const shared = new URLSearchParams(cookie ? cookie.slice(cookie.indexOf('=') + 1) : '');
  const domain = shared.get('domain');
  const ours = domain && (location.hostname === domain || location.hostname.endsWith(`.${domain}`));
  const known = (value) => ['system', 'light', 'dark'].includes(value);
  const theme = ours && known(shared.get('theme')) ? shared.get('theme') : localStorage.getItem('theme');
  if (theme === 'light' || theme === 'dark') document.documentElement.dataset.theme = theme;
}

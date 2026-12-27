/** Where single sign-on starts. The person comes back to the same page, and the provider's page is in the same language. */
export const signInAddress = (language: string) =>
  `/auth/oidc/login?${new URLSearchParams({ next: window.location.pathname + window.location.search + window.location.hash, ui: language })}`;

/** Leaves the application. The page that is left does not stay in the browser's history. */
export const leave = (address: string) => {
  window.location.replace(address);
};

/**
 * The code of a message that the server put in the page when single sign-on did not succeed, such as sso_no_access. Its address
 * was that of the provider's answer, which works only once, so the front page takes its place.
 */
export function takeNotice(root: HTMLElement): string | null {
  const { notice } = root.dataset;
  if (!notice) return null;
  delete root.dataset.notice;
  window.history.replaceState(null, '', '/');
  return notice;
}

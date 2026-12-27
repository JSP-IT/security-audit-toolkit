import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { lazy, Suspense, useEffect, useState } from 'react';
import { BrowserRouter, Navigate, Outlet, Route, Routes, useLocation } from 'react-router';
import { ApiError, useApi } from './api/client';
import type { Info, Me } from './api/types';
import { LanguageProvider, useSetLanguage, useText } from './i18n';
import { Layout } from './Layout';
import { Setup, SetPassword, SignIn } from './pages/Entrance';
import { MeContext, OrgProvider, useMe } from './session';
import { Alert, Empty, Loaded, ToastProvider } from './ui';

// The entrance is small; each part of the application is loaded when it is opened.
const Dashboard = lazy(() => import('./pages/Dashboard'));
const Assessments = lazy(() => import('./pages/Assessments'));
const Assessment = lazy(() => import('./pages/Assessment'));
const Evidence = lazy(() => import('./pages/Evidence'));
const EvidenceDetail = lazy(() => import('./pages/EvidenceDetail'));
const Imports = lazy(() => import('./pages/Imports'));
const ImportNew = lazy(() => import('./pages/ImportNew'));
const ImportDetail = lazy(() => import('./pages/ImportDetail'));
const Risks = lazy(() => import('./pages/Risks'));
const Risk = lazy(() => import('./pages/Risk'));
const Actions = lazy(() => import('./pages/Actions'));
const Reports = lazy(() => import('./pages/Reports'));
const Templates = lazy(() => import('./pages/Templates'));
const Template = lazy(() => import('./pages/Template'));
const Schedules = lazy(() => import('./pages/Schedules'));
const Settings = lazy(() => import('./pages/Settings'));
const Account = lazy(() => import('./pages/Account'));
const Platform = lazy(() => import('./pages/Platform'));

function NotFound() {
  const { t } = useText();
  return (
    <Empty icon="search" title={t('notFound.title')}>
      {t('notFound.text')}
    </Empty>
  );
}

function Home() {
  const me = useMe();
  const { t } = useText();
  const last = me.organizations.find((o) => o.id === localStorage.getItem('organization')) ?? me.organizations[0];
  if (last) return <Navigate to={`/o/${last.id}`} replace />;
  if (me.isPlatformAdmin) return <Navigate to="/platform" replace />;
  return (
    <Empty icon="building" title={t('home.none')}>
      {t('home.noneText')}
    </Empty>
  );
}

function Frame() {
  const { t } = useText();
  return (
    <Layout>
      <Suspense fallback={<p className="loading">{t('common.loading')}</p>}>
        <Outlet />
      </Suspense>
    </Layout>
  );
}

function OrgFrame() {
  return (
    <OrgProvider missing={<NotFound />}>
      <Outlet />
    </OrgProvider>
  );
}

function Gate() {
  const info = useApi<Info>('info');
  const me = useApi<Me>('me');
  const setLanguage = useSetLanguage();
  const { error } = useText();
  const location = useLocation();
  const language = me.data?.language;
  useEffect(() => {
    if (language === 'fi' || language === 'en') setLanguage(language);
  }, [language, setLanguage]);

  if (location.pathname === '/set-password') return <SetPassword />;
  if (info.data?.needsSetup) return <Setup />;
  if (me.error?.status === 401) return <Loaded query={info}>{(data) => <SignIn info={data} />}</Loaded>;
  if (me.error) return <Alert>{error(me.error)}</Alert>;
  if (!me.data) return null;
  return (
    <MeContext value={me.data}>
      <Routes>
        <Route element={<Frame />}>
          <Route index element={<Home />} />
          <Route path="account" element={<Account />} />
          <Route path="platform/*" element={<Platform />} />
          <Route path="o/:org" element={<OrgFrame />}>
            <Route index element={<Dashboard />} />
            <Route path="assessments" element={<Assessments />} />
            <Route path="assessments/:id" element={<Assessment />} />
            <Route path="evidence" element={<Evidence />} />
            <Route path="evidence/:id" element={<EvidenceDetail />} />
            <Route path="imports" element={<Imports />} />
            <Route path="imports/new" element={<ImportNew />} />
            <Route path="imports/:id" element={<ImportDetail />} />
            <Route path="risks" element={<Risks />} />
            <Route path="risks/:id" element={<Risk />} />
            <Route path="actions" element={<Actions />} />
            <Route path="reports" element={<Reports />} />
            <Route path="templates" element={<Templates />} />
            <Route path="templates/:id" element={<Template />} />
            <Route path="schedules" element={<Schedules />} />
            <Route path="settings/*" element={<Settings />} />
          </Route>
          <Route path="*" element={<NotFound />} />
        </Route>
      </Routes>
    </MeContext>
  );
}

export function App() {
  const [client] = useState(
    () =>
      new QueryClient({
        defaultOptions: { queries: { staleTime: 10_000, retry: (count, error) => count < 2 && error instanceof ApiError && (error.status === 0 || error.status >= 500) } },
      }),
  );
  return (
    <QueryClientProvider client={client}>
      <LanguageProvider>
        <ToastProvider>
          <BrowserRouter>
            <Gate />
          </BrowserRouter>
        </ToastProvider>
      </LanguageProvider>
    </QueryClientProvider>
  );
}

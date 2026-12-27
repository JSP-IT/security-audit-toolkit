import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { App } from './App';
import { follow, subscribe } from './preferences';
import { takeNotice } from './singleSignOn';
import { applyTheme } from './theme';
import './styles.css';

applyTheme();
subscribe(applyTheme);
follow();
const root = document.getElementById('root');
if (root) {
  const notice = takeNotice(root);
  createRoot(root).render(
    <StrictMode>
      <App notice={notice} />
    </StrictMode>,
  );
}

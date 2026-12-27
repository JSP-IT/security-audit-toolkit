import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { App } from './App';
import { follow, subscribe } from './preferences';
import { applyTheme } from './theme';
import './styles.css';

applyTheme();
subscribe(applyTheme);
follow();
const root = document.getElementById('root');
if (root) {
  createRoot(root).render(
    <StrictMode>
      <App />
    </StrictMode>,
  );
}

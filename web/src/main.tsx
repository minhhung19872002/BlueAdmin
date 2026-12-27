import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import './i18n';
import './styles.css';
import { App } from './app/App';
import { watchPartNames } from './lib/listboxNames';
import { registerServiceWorker } from './components/InstallApp';
import { letTabLeaveMultiSelects } from './lib/tabInMultiSelect';
import { takePartnerCode } from './lib/partnerCode';

takePartnerCode();
letTabLeaveMultiSelects();

watchPartNames();
registerServiceWorker();

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
);

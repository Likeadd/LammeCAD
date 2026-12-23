import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import '@fontsource-variable/manrope';
import App from './App';
import './styles.css';
import './motion.css';
import './refresh.css';

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>
);

// Onglet resté ouvert pendant une mise à jour : ses modules à la demande n'existent plus, la page se recharge.
window.addEventListener('vite:preloadError', () => window.location.reload());

// Atelier utilisable hors ligne une fois visité (pas en développement : Vite sert les fichiers à la volée).
if (import.meta.env.PROD && 'serviceWorker' in navigator) {
  window.addEventListener('load', () => {
    navigator.serviceWorker.register('/sw.js').catch(() => {
      // Sans service worker, le site fonctionne normalement en ligne.
    });
  });
}

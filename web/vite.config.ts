import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

export default defineConfig({
  plugins: [react()],
  server: {
    host: '127.0.0.1',
    port: 5173,
    proxy: {
      // Serveur de développement des comptes et des projets partagés (npm run server).
      '/api': 'http://127.0.0.1:8787'
    }
  },
  preview: {
    host: '127.0.0.1',
    port: 4173
  }
});

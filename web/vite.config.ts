/// <reference types="vitest/config" />
import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

const api = 'https://localhost:5301';
const proxied = ['/api', '/signin', '/signin-oidc', '/signout-callback-oidc', '/backchannel-logout', '/blueid'];

export default defineConfig({
  plugins: [react()],
  build: {
    outDir: '../src/BlueAdmin.Api/wwwroot',
    emptyOutDir: true,
    sourcemap: false,
    rollupOptions: {
      output: {
        manualChunks: {
          react: ['react', 'react-dom', 'react-router-dom'],
          antd: ['antd', '@ant-design/icons'],
          query: ['@tanstack/react-query', 'i18next', 'react-i18next'],
        },
      },
    },
    chunkSizeWarningLimit: 1500,
  },
  server: {
    port: 5302,
    proxy: Object.fromEntries(proxied.map((p) => [p, { target: api, secure: false, changeOrigin: false }])),
  },
  test: { environment: 'jsdom', globals: true, environmentOptions: { jsdom: { url: 'https://localhost/' } } },
});

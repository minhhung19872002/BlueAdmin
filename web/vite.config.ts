/// <reference types="vitest/config" />
import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

const api = 'https://localhost:5301';
const proxied = ['/api', '/signin', '/signin-oidc', '/signout-callback-oidc', '/backchannel-logout', '/blueid', '/partner/'];

export default defineConfig({
  plugins: [react()],
  build: {
    outDir: '../src/BlueAdmin.Api/wwwroot',
    emptyOutDir: true,
    sourcemap: false,
    rolldownOptions: {
      output: {
        // Vendor code split by package, as before (Rolldown's chunk groups; higher priority wins).
        codeSplitting: {
          groups: [
            { name: 'react', test: /[\/]node_modules[\/](react|react-dom|react-router|react-router-dom|scheduler)[\/]/, priority: 30 },
            { name: 'query', test: /[\/]node_modules[\/](@tanstack|i18next|react-i18next)[\/]/, priority: 20 },
            { name: 'antd', test: /[\/]node_modules[\/](antd|@ant-design|@rc-component|rc-[^\/]+)[\/]/, priority: 10 },
          ],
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

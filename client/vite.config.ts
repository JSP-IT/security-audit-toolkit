import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

const server = process.env.API_URL ?? 'http://127.0.0.1:5090';

export default defineConfig({
  plugins: [react()],
  server: { port: 5173, strictPort: true, proxy: { '/api': server } },
  build: {
    outDir: '../src/SecurityAudit/wwwroot',
    emptyOutDir: true,
    // The Content Security Policy allows no data: scripts or styles, so nothing is put inline.
    assetsInlineLimit: 0,
  },
  test: { environment: 'jsdom', include: ['src/**/*.test.{ts,tsx}'], setupFiles: ['src/test/setup.ts'], testTimeout: 20_000 },
});

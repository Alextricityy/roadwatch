import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

// Under Aspire the API's address arrives as an environment variable (WithReference(api) in the AppHost).
// Run alone, Vite assumes the API on its default port.
const api = process.env.API_HTTP ?? process.env.services__api__http__0 ?? 'http://localhost:5000';

export default defineConfig({
  plugins: [react()],
  server: {
    port: Number(process.env.PORT) || 5173,
    proxy: { '/api': { target: api, changeOrigin: true } },
  },
  build: {
    sourcemap: true,
    // MapLibre is most of the weight and changes far less often than the app, so it gets its own long-cached file.
    rolldownOptions: { output: { codeSplitting: { groups: [{ name: 'maplibre', test: /node_modules[\/]maplibre-gl/ }] } } },
    chunkSizeWarningLimit: 1100,
  },
  test: { environment: 'node', include: ['src/**/*.test.ts'] },
});

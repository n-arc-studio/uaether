import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// https://vite.dev/config/
export default defineConfig({
  // B3: Vite 出力を Host の wwwroot/spa に配信（dotnet run 一本で SPA 込み起動、→ Issue #53）
  base: '/spa/',
  plugins: [react()],
  build: {
    outDir: '../../src/Uaether.Host/wwwroot/spa',
    emptyOutDir: true,
  },
});

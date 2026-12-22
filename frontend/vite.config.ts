import tailwindcss from '@tailwindcss/vite';
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

// O resultado vai para a pasta que o WebView2 serve; nada é baixado da internet em execução.
export default defineConfig({
  plugins: [react(), tailwindcss()],
  base: './',
  build: { outDir: '../src/MiniScada.Desktop/wwwroot', emptyOutDir: true, chunkSizeWarningLimit: 1500 },
});

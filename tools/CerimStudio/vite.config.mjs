import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';
import { fileURLToPath } from 'node:url';
import { archivePlugin } from './scripts/archive.mjs';

const local = (path) => fileURLToPath(new URL(path, import.meta.url));
export default defineConfig({
  plugins: [react(), archivePlugin(local('.'))],
  cacheDir: local('./work/vite-cache'),
  optimizeDeps: { include: ['@gltf-transform/core','@mediapipe/tasks-vision'] },
  publicDir: local('./work/runtime'),
  build: { copyPublicDir: false, outDir: local('./dist'), emptyOutDir: true },
  server: {
    host:'127.0.0.1', port:5218, strictPort:true,
    fs: {
      strict:true,
      allow:[local('./web'),local('./node_modules'),local('./work/runtime'),local('./work/vite-cache'),local('./work/render-cache')],
      deny:['**/.env*','**/.git/**','**/*.cerimal*','**/*.local.json','**/wardrobe.json'],
    },
  },
});

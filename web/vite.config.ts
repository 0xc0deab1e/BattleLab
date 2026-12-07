import { fileURLToPath } from 'node:url';
import { defineConfig, searchForWorkspaceRoot } from 'vite';
import tailwindcss from '@tailwindcss/vite';

export default defineConfig({
    plugins: [tailwindcss()],
    server: { fs: { allow: [searchForWorkspaceRoot(import.meta.dirname), fileURLToPath(new URL('../contracts', import.meta.url))] } },
    build: { rollupOptions: { output: { manualChunks: { editor: ['codemirror', '@codemirror/lint'] } } } }
});

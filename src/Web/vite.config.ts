import { defineConfig } from 'vitest/config'
import react from '@vitejs/plugin-react'

export default defineConfig(({ mode }) => ({
  // Direct navigation to nested screen URLs must load assets from the same origin's root.
  base: '/',
  plugins: [react()],
  build: {
    outDir: mode === 'operator' ? '../Operator/wwwroot' : '../Server/wwwroot',
    emptyOutDir: true,
    manifest: mode !== 'operator',
    rollupOptions: mode === 'operator' ? { input: 'operator.html' } : {
      output: {
        // The MT server only caches generated JS/CSS from this reserved namespace.
        entryFileNames: 'assets/mt-static-[name]-[hash].js',
        chunkFileNames: 'assets/mt-static-[name]-[hash].js',
        assetFileNames: asset => asset.names.some(name => name.endsWith('.css'))
          ? 'assets/mt-static-[name]-[hash][extname]' : 'assets/[name]-[hash][extname]',
      },
    },
  },
  test: {
    setupFiles: ['./src/testSetup.ts'],
    include: ['src/**/*.test.tsx'],
  },
}))

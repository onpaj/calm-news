import tailwindcss from '@tailwindcss/vite'
import react from '@vitejs/plugin-react'
import { VitePWA } from 'vite-plugin-pwa'
import { defineConfig } from 'vitest/config'
import { displayVersion } from './src/version'

const SERVER_PATHS = [/^\/api\//, /^\/feed\.xml/, /^\/mcp/, /^\/health/, /^\/version/]

export default defineConfig({
  plugins: [
    react(),
    tailwindcss(),
    VitePWA({
      registerType: 'autoUpdate',
      // A separate file, because the content security policy forbids inline scripts.
      injectRegister: 'script-defer',
      manifest: {
        name: 'calm-news',
        short_name: 'calm-news',
        description: 'Denní přehled zpráv bez senzací',
        lang: 'cs',
        display: 'standalone',
        start_url: '/',
        background_color: '#e8edef',
        theme_color: '#e8edef',
        icons: [
          { src: '/icon-192.png', sizes: '192x192', type: 'image/png' },
          { src: '/icon-512.png', sizes: '512x512', type: 'image/png', purpose: 'any maskable' },
        ],
      },
      workbox: {
        globPatterns: ['**/*.{js,css,html,svg,png,woff2}'],
        navigateFallbackDenylist: SERVER_PATHS,
        runtimeCaching: [
          {
            // Fresh when online, the last loaded overview when not.
            urlPattern: ({ url }) => url.pathname.startsWith('/api/events'),
            handler: 'NetworkFirst',
            options: {
              cacheName: 'events',
              networkTimeoutSeconds: 8,
              expiration: { maxEntries: 60, maxAgeSeconds: 7 * 24 * 60 * 60 },
              cacheableResponse: { statuses: [200] },
            },
          },
        ],
      },
    }),
  ],
  // Without the commit, so that the bundle stays the same when only the commit changes.
  define: { __APP_VERSION__: JSON.stringify(displayVersion(process.env.APP_VERSION)) },
  // No data: URLs, the content security policy allows fonts only from this server.
  build: { assetsInlineLimit: 0 },
  server: { proxy: { '/api': 'http://localhost:5080', '/feed.xml': 'http://localhost:5080' } },
  test: { environment: 'jsdom', include: ['src/**/*.test.{ts,tsx}'] },
})

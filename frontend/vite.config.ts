import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

// https://vite.dev/config/
export default defineConfig({
  plugins: [react()],
  server: {
    proxy: {
      "/api": { target: "http://127.0.0.1:43120", changeOrigin: true, configure: (proxy) => {
        proxy.on("proxyReq", (request) => {
          request.setHeader("Origin", "http://127.0.0.1:43120");
          request.setHeader("Sec-Fetch-Site", "same-origin");
        });
      } },
      "/runtime/blackbox-runs": "http://127.0.0.1:43120",
    },
  },
})

import { fileURLToPath } from "node:url"
import { defineConfig } from "vite"
import react from "@vitejs/plugin-react"
import tailwindcss from "@tailwindcss/vite"

export default defineConfig({
  root: fileURLToPath(new URL(".", import.meta.url)),
  plugins: [react(), tailwindcss()],
  cacheDir: fileURLToPath(new URL("../../../../artifacts/browser-vite", import.meta.url)),
  resolve: {
    alias: { "@": fileURLToPath(new URL("../../src", import.meta.url)),
      "@epic/web-ui": fileURLToPath(new URL("../../node_modules/@epic/web-ui", import.meta.url)) },
    dedupe: ["react", "react-dom", "highlight.js", "lowlight"],
  },
  optimizeDeps: { include: ["highlight.js/lib/core"] },
  server: { fs: { allow: [fileURLToPath(new URL("../../../..", import.meta.url))] } },
})

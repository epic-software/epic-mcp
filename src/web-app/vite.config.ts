import { fileURLToPath, URL } from "node:url"
import { defineConfig } from "vite"
import react from "@vitejs/plugin-react"
import tailwindcss from "@tailwindcss/vite"
import { createApiHandler } from "./server/api.ts"
import { ModelStore } from "./server/store.ts"

function modelApi() {
  let store: ModelStore | undefined
  const configure = (server: import("vite").ViteDevServer | import("vite").PreviewServer) => {
    store = new ModelStore()
    server.middlewares.use("/api", (request, response) => {
      // Connect strips the mount path before calling this middleware.
      request.url = `/api${request.url}`
      void createApiHandler(store!)(request, response)
    })
    server.httpServer?.once("close", () => { store?.close(); store = undefined })
  }
  return { name: "ddd-model-api", configureServer: configure, configurePreviewServer: configure }
}

export default defineConfig({
  plugins: [react(), tailwindcss(), modelApi()],
  resolve: {
    alias: { "@": fileURLToPath(new URL("./src", import.meta.url)) },
  },
})

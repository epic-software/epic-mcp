import { fileURLToPath, URL } from "node:url"
import { defineConfig, type Plugin } from "vite"
import react from "@vitejs/plugin-react"
import tailwindcss from "@tailwindcss/vite"
import { viteSingleFile } from "vite-plugin-singlefile"

function verifyEpicAsset(): Plugin {
  return {
    name: "epic-app-asset",
    apply: "build",
    enforce: "post",
    generateBundle: {
      order: "post",
      handler(_options, bundle) {
        const html = bundle["epic.html"]
        if (Object.keys(bundle).length !== 1 || html?.type !== "asset" || typeof html.source !== "string") {
          this.error("Epic must build to one self-contained HTML resource.")
        }
        html.source = html.source.replace(/\r\n|\r|\n/g, "\r\n")
      },
    },
  }
}

export default defineConfig({
  plugins: [react(), tailwindcss(), viteSingleFile({ outputFileName: "epic.html", removeViteModuleLoader: true }), verifyEpicAsset()],
  build: { outDir: "dist-mcp" },
  resolve: {
    alias: { "@": fileURLToPath(new URL("./src", import.meta.url)) },
  },
})

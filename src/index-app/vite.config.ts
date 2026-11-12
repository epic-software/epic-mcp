import { defineConfig } from "vite"
import react from "@vitejs/plugin-react"
import tailwindcss from "@tailwindcss/vite"
import { viteSingleFile } from "vite-plugin-singlefile"

export default defineConfig({
  plugins: [
    react(),
    tailwindcss(),
    viteSingleFile({ outputFileName: "index.html", removeViteModuleLoader: true }),
    {
      name: "epic-index-asset",
      enforce: "post",
      generateBundle: {
        order: "post",
        handler(_options, bundle) {
          const html = bundle["index.html"]
          if (Object.keys(bundle).length !== 1 || html?.type !== "asset" || typeof html.source !== "string") {
            this.error("Epic Index must build to one self-contained HTML resource.")
          }
          html.source = html.source.replace(/\r\n|\r|\n/g, "\r\n")
        },
      },
    },
  ],
})

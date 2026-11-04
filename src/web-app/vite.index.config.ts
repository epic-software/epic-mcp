import { fileURLToPath, URL } from "node:url"
import { defineConfig } from "vite"
import react from "@vitejs/plugin-react"
import tailwindcss from "@tailwindcss/vite"
import { viteSingleFile } from "vite-plugin-singlefile"

const workspace = fileURLToPath(new URL("./", import.meta.url))
const root = fileURLToPath(new URL("../Epic.Labs.Index/Ui/", import.meta.url))

export default defineConfig({
  root,
  build: { outDir: "../obj/index-ui", emptyOutDir: true },
  resolve: { alias: { "@": fileURLToPath(new URL("./src", import.meta.url)) } },
  plugins: [
    {
      name: "epic-index-shared-dependencies",
      enforce: "pre",
      resolveId(source, importer) {
        if (importer && source.match(/^(react(?:-dom)?|lucide-react|marked|dompurify)(?:\/|$)/)) {
          return this.resolve(source, workspace + "package.json", { skipSelf: true })
        }
      },
    },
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

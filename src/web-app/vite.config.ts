import { readFileSync } from "node:fs"
import { defaultClientConditions, defineConfig, type Plugin } from "vite"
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
        // The MCP host distributes the fonts inside the HTML, so the license must travel with it.
        const license = readFileSync(new URL("../web-features/backlog/assets/open-sans-OFL.txt", import.meta.url), "utf8")
        html.source = html.source.replace("</head>", "<!--\n" + license + "-->\n</head>").replace(/\r\n|\r|\n/g, "\r\n")
      },
    },
  }
}

export default defineConfig({
  plugins: [react(), tailwindcss(), viteSingleFile({ outputFileName: "epic.html", removeViteModuleLoader: true }), verifyEpicAsset()],
  // The app reads the shared packages from source, so an edit shows without a package build.
  resolve: { conditions: ["epic-source", ...defaultClientConditions] },
  build: { outDir: "dist-mcp" },
})

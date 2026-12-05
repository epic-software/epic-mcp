import { externalHttpUrl } from "@epic/web-ui/links"
import type { App } from "@modelcontextprotocol/ext-apps"

export async function openProviderLink(app: Pick<App, "openLink">, url: string) {
  const target = externalHttpUrl(url)
  if (!target) throw new Error("Only HTTP and HTTPS links can be opened.")
  const result = await app.openLink({ url: target })
  if (result.isError) throw new Error("The host could not open this link.")
}

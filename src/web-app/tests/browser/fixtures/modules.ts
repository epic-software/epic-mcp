import { expect, type FrameLocator, type Page } from "@playwright/test"

const titles = { workspace: "Workspace", index: "Index", designer: "Designer" } as const
export type ModuleId = keyof typeof titles

/** "EPIC Index" in the header. With two or more modules it is a button that opens the module menu. */
export const moduleTitle = (app: FrameLocator | Page) => app.getByRole("banner").getByRole("button", { name: /^Epic / })

export const moduleMenu = (app: FrameLocator | Page) => app.getByRole("menu", { name: /^Epic / })

/** Opens another module from the title menu. The open module would go to its start page instead, so it is refused here. */
export async function switchModule(app: FrameLocator | Page, id: ModuleId) {
  await moduleTitle(app).click()
  const item = moduleMenu(app).getByRole("menuitemradio", { name: titles[id], exact: true })
  await expect(item).not.toBeChecked()
  await item.click()
}

/** Opens the module unless it is open already. */
export async function showModule(app: FrameLocator | Page, id: ModuleId) {
  if (await moduleTitle(app).getAttribute("aria-label") !== `Epic ${titles[id]}`) await switchModule(app, id)
}

/** Chooses the open module in the title menu, which opens its start page like the title link of a single module. */
export async function openModuleHome(app: FrameLocator | Page) {
  await moduleTitle(app).click()
  await moduleMenu(app).getByRole("menuitemradio", { checked: true }).click()
}

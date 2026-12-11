import { expect, test, type Page } from "@playwright/test"

test.describe("Index Mermaid preview", {
  tag: "@requirement:epic-shell-browser-index-diagram-bounds",
}, () => {
  function diagram(page: Page) {
    return page.locator(".index-mermaid svg")
  }

  async function openFixture(page: Page, shape?: string) {
    await page.goto("/?mode=index-diagram" + (shape ? "&shape=" + shape : ""))
    await expect(page.getByRole("button", { name: "Full size" })).toBeVisible()
  }

  for (const width of [420, 1120]) {
    test("fits the real Mermaid drawing and thick strokes after staging shifts at " + width + "px", async ({ page }) => {
      await page.setViewportSize({ width, height: 820 })
      await page.addInitScript(() => {
        document.addEventListener("DOMContentLoaded", () => {
          const style = document.createElement("style")
          // The staging context sees this rule. The mounted diagram is inside a shadow root.
          style.textContent = "[data-mermaid-staging] svg > g:first-of-type { transform: translate(-110px, -113px) }"
          document.head.append(style)
        })
      })
      await openFixture(page)
      const bounds = await diagram(page).evaluate((svg: SVGSVGElement) => {
        const { x, y, width, height } = svg.viewBox.baseVal
        const original = svg.ownerDocument.body.dataset.stagingViewBox?.split(/\s+/).map(Number) ?? []
        const screenToSvg = svg.getScreenCTM()?.inverse()
        if (!screenToSvg) throw new Error("Missing diagram transform.")
        const paint = [...svg.querySelectorAll<SVGRectElement>("g.node rect")].flatMap(rect => {
          if (getComputedStyle(rect).strokeWidth !== "40px") return []
          const box = rect.getBBox()
          const radius = 20
          const rectToScreen = rect.getScreenCTM()
          if (!rectToScreen) throw new Error("Missing rectangle transform.")
          const toSvg = screenToSvg.multiply(rectToScreen)
          const start = new DOMPoint(box.x - radius, box.y - radius).matrixTransform(toSvg)
          const end = new DOMPoint(box.x + box.width + radius, box.y + box.height + radius).matrixTransform(toSvg)
          return [{ left: start.x, top: start.y, right: end.x, bottom: end.y }]
        })
        return { x, y, right: x + width, bottom: y + height, original, paint, cssWidth: svg.getBoundingClientRect().width }
      })
      expect(bounds.paint).toHaveLength(2)
      expect(bounds.original[0]).toBeLessThan(-80)
      for (const { left, top, right, bottom } of bounds.paint) {
        expect(left).toBeGreaterThanOrEqual(bounds.x - 0.02)
        expect(top).toBeGreaterThanOrEqual(bounds.y - 0.02)
        expect(right).toBeLessThanOrEqual(bounds.right + 0.02)
        expect(bottom).toBeLessThanOrEqual(bounds.bottom + 0.02)
      }
      expect(bounds.cssWidth).toBeLessThanOrEqual(width)
    })
  }

  test("keeps Mermaid's original padding when it covers the paint", async ({ page }) => {
    await openFixture(page, "padded")
    await expect(diagram(page)).toHaveAttribute("viewBox", "-20 -20 140 140")
  })

  test("fits a horizontal stroke, its marker and its shadow inside a transformed pane", async ({ page }) => {
    await openFixture(page, "line")
    const box = () => diagram(page).evaluate((svg: SVGSVGElement) => {
      const { x, y, width, height } = svg.viewBox.baseVal
      return { x, y, right: x + width, bottom: y + height }
    })
    const initial = await box()
    expect(initial.right).toBeGreaterThanOrEqual(174)
    expect(initial.bottom).toBeGreaterThanOrEqual(114)
    await page.locator(".index-mermaid").evaluate(element => { element.style.transform = "rotate(45deg)" })
    await diagram(page).locator("line").evaluate(line => line.setAttribute("x2", "180"))
    await expect.poll(async () => (await box()).right).toBeGreaterThanOrEqual(204)
    expect((await box()).bottom).toBeGreaterThanOrEqual(114)
  })

  test("refits when text metrics grow after the initial render", async ({ page }) => {
    await openFixture(page, "text")
    await expect(diagram(page)).toHaveAttribute("viewBox", "0 0 100 100")
    await diagram(page).locator("text").evaluate(text => text.setAttribute("font-size", "52"))
    await expect.poll(() => diagram(page).evaluate((svg: SVGSVGElement) => {
      const label = svg.querySelector("text")?.getBBox()
      if (!label) throw new Error("Missing diagram label.")
      const box = svg.viewBox.baseVal
      return box.x + box.width - label.x - label.width
    })).toBeGreaterThanOrEqual(0)
  })

  test("preserves the source disclosure and keyboard focus when the theme changes", async ({ page }) => {
    await page.emulateMedia({ colorScheme: "light" })
    await openFixture(page)
    const source = page.getByText("Diagram source", { exact: true })
    await source.press("Enter")
    const original = await diagram(page).getAttribute("id")
    await page.emulateMedia({ colorScheme: "dark" })
    if (!original) throw new Error("Missing diagram ID.")
    await expect(diagram(page)).not.toHaveAttribute("id", original)
    await expect(page.locator(".index-mermaid pre")).toBeVisible()
    await expect(source).toBeFocused()
    await expect(page.locator("details")).toHaveAttribute("open", "")
  })

  test("shows the error and raw source if preview measurement throws", async ({ page }) => {
    await page.addInitScript(() => {
      const getBBox = SVGGraphicsElement.prototype.getBBox
      SVGGraphicsElement.prototype.getBBox = function () {
        if (this instanceof SVGSVGElement && this.getRootNode() instanceof ShadowRoot) throw new Error("Cannot measure SVG")
        return getBBox.call(this)
      }
    })
    await page.goto("/?mode=index-diagram")
    await expect(page.getByRole("alert")).toHaveText("Mermaid preview unavailable.")
    await expect(page.locator(".index-mermaid pre")).toBeVisible()
    await expect(diagram(page)).toHaveCount(0)
  })

  test("offers full-size viewing and native keyboard scrolling in a narrow pane", async ({ page }) => {
    await page.setViewportSize({ width: 420, height: 820 })
    await openFixture(page)
    const standardWidth = await diagram(page).evaluate(svg => svg.getBoundingClientRect().width)
    const toggle = page.getByRole("button", { name: "Full size" })
    await toggle.press("Enter")
    await expect(toggle).toHaveAttribute("aria-pressed", "true")
    const viewer = page.getByRole("region", { name: "Full-size Mermaid diagram" })
    await page.keyboard.press("Tab")
    await expect(viewer).toBeFocused()
    expect(await diagram(page).evaluate(svg => svg.getBoundingClientRect().width)).toBeGreaterThan(standardWidth)
    await viewer.press("ArrowRight")
    await expect.poll(() => viewer.evaluate(element => element.scrollLeft)).toBeGreaterThan(0)
  })
})

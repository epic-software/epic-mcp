import { expect, test, type Page } from "@playwright/test"

test.describe("Index Mermaid preview", {
  tag: "@requirement:epic-shell-browser-index-diagram-bounds",
}, () => {
  function diagram(page: Page) {
    return page.locator(".index-mermaid svg")
  }

  async function openFixture(page: Page, shape?: string) {
    await page.goto("/?mode=index-diagram" + (shape ? "&shape=" + shape : ""))
    await expect(diagram(page)).toHaveCSS("opacity", "1")
  }

  function dimensions(page: Page) {
    return diagram(page).evaluate((svg: SVGSVGElement) => {
      const { width, height } = svg.viewBox.baseVal
      const [, , stagedWidth, stagedHeight] = (document.body.dataset.stagingViewBox ?? "").split(/\s+/).map(Number)
      return { width, height, stagedWidth, stagedHeight }
    })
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

  for (const shape of ["class", "sankey"]) {
    test("keeps the " + shape + " drawing readable in a narrow pane", async ({ page }) => {
      await page.setViewportSize({ width: 420, height: 820 })
      await openFixture(page, shape)
      const { width, height, stagedWidth, stagedHeight } = await dimensions(page)
      expect(width).toBeLessThanOrEqual(stagedWidth * 1.12)
      expect(height).toBeLessThanOrEqual(stagedHeight * 1.12)
    })
  }

  test("keeps an off-range today marker from shrinking Gantt tasks", async ({ page }) => {
    await page.setViewportSize({ width: 420, height: 820 })
    const gantt = () => diagram(page).evaluate((svg: SVGSVGElement) => {
      const task = svg.querySelector("rect.task")
      const today = svg.querySelector<SVGLineElement>("g.today line")
      if (!task || !today) throw new Error("Missing Gantt task or today marker.")
      const { x, width } = svg.viewBox.baseVal
      return { taskWidth: task.getBoundingClientRect().width, todayInside: today.x1.baseVal.value >= x && today.x1.baseVal.value <= x + width }
    })
    await page.clock.setFixedTime(new Date("2026-12-11T12:00:00Z"))
    await openFixture(page, "gantt")
    const outside = await gantt()
    expect(outside.todayInside).toBe(false)
    await page.clock.setFixedTime(new Date("2025-03-15T12:00:00Z"))
    await openFixture(page, "gantt")
    const inside = await gantt()
    expect(inside.todayInside).toBe(true)
    expect(outside.taskWidth).toBeCloseTo(inside.taskWidth, 0)
  })

  test("keeps a thick flowchart link's user-space marker at its own scale", async ({ page }) => {
    await openFixture(page, "userMarker")
    const { height, stagedHeight } = await dimensions(page)
    expect(height).toBeLessThanOrEqual(stagedHeight + 4)
  })

  test("fits a stroke-width marker scaled by its link stroke", async ({ page }) => {
    await openFixture(page, "strokeMarker")
    const right = await diagram(page).evaluate((svg: SVGSVGElement) => {
      const { x, width } = svg.viewBox.baseVal
      return x + width
    })
    expect(right).toBeGreaterThanOrEqual(198)
    expect(right).toBeLessThanOrEqual(208)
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
    expect(initial.bottom).toBeLessThanOrEqual(142)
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

  test("stops refitting a percentage-sized node that grows with the viewBox", async ({ page }) => {
    await page.setViewportSize({ width: 420, height: 820 })
    await page.addInitScript(() => {
      const setAttribute = Element.prototype.setAttribute
      Element.prototype.setAttribute = function (name, value) {
        if (name === "viewBox" && this instanceof SVGSVGElement && this.getRootNode() instanceof ShadowRoot) {
          document.body.dataset.viewBoxWrites = String(Number(document.body.dataset.viewBoxWrites ?? 0) + 1)
        }
        return setAttribute.call(this, name, value)
      }
    })
    await openFixture(page, "percentage")
    const afterFrames = () => page.evaluate(() => new Promise<number>(resolve => {
      let remaining = 20
      function next() {
        if (--remaining > 0) requestAnimationFrame(next)
        else resolve(Number(document.body.dataset.viewBoxWrites))
      }
      requestAnimationFrame(next)
    }))
    const writes = await afterFrames()
    expect(writes).toBeGreaterThan(0)
    expect(writes).toBeLessThanOrEqual(5)
    expect(await afterFrames()).toBe(writes)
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

  test("recovers the preview after the first renderer call fails", async ({ page }) => {
    await page.emulateMedia({ colorScheme: "light" })
    await page.goto("/?mode=index-diagram&failOnce")
    await expect(page.getByRole("alert")).toBeVisible()
    await expect(page.locator(".index-mermaid pre")).toBeVisible()
    await page.emulateMedia({ colorScheme: "dark" })
    await expect(diagram(page)).toHaveCSS("opacity", "1")
    await expect(page.getByRole("alert")).toHaveCount(0)
  })

  test("disconnects the mounted diagram observers on unmount", async ({ page }) => {
    await page.addInitScript(() => {
      const active = new Set<ResizeObserver | MutationObserver>()
      function watch(observer: ResizeObserver | MutationObserver, target: Node) {
        if (!(target instanceof SVGSVGElement) || !(target.getRootNode() instanceof ShadowRoot)) return
        active.add(observer)
        document.body.dataset.diagramObservers = String(active.size)
      }
      function unwatch(observer: ResizeObserver | MutationObserver) {
        if (active.delete(observer)) document.body.dataset.diagramObservers = String(active.size)
      }
      window.ResizeObserver = class extends window.ResizeObserver {
        observe(target: Element, options?: ResizeObserverOptions) {
          watch(this, target)
          super.observe(target, options)
        }
        disconnect() {
          unwatch(this)
          super.disconnect()
        }
      }
      window.MutationObserver = class extends window.MutationObserver {
        observe(target: Node, options?: MutationObserverInit) {
          watch(this, target)
          super.observe(target, options)
        }
        disconnect() {
          unwatch(this)
          super.disconnect()
        }
      }
    })
    await page.goto("/?mode=index-diagram&unmount")
    await expect(diagram(page)).toHaveCSS("opacity", "1")
    await expect(page.locator("body")).toHaveAttribute("data-diagram-observers", "2")
    await page.getByRole("button", { name: "Unmount diagram" }).click()
    await expect(page.locator("body")).toHaveAttribute("data-diagram-observers", "0")
    await expect(diagram(page)).toHaveCount(0)
  })

  test("offers full size only when the drawing outgrows the pane", async ({ page }) => {
    await page.setViewportSize({ width: 420, height: 820 })
    await openFixture(page, "padded")
    const toggle = page.getByRole("button", { name: "Full size" })
    await expect(toggle).toHaveCount(0)
    await page.setViewportSize({ width: 120, height: 820 })
    await expect(toggle).toBeVisible()
    await page.setViewportSize({ width: 420, height: 820 })
    await expect(toggle).toHaveCount(0)
  })

  test("offers full-size viewing and native keyboard scrolling in a narrow pane", async ({ page }) => {
    await page.setViewportSize({ width: 420, height: 820 })
    await openFixture(page)
    const standardWidth = await diagram(page).evaluate(svg => svg.getBoundingClientRect().width)
    const toggle = page.getByRole("button", { name: "Full size" })
    await expect(toggle).toBeVisible()
    const background = await toggle.evaluate(button => getComputedStyle(button).backgroundColor)
    await toggle.press("Enter")
    await expect(toggle).toHaveAttribute("aria-pressed", "true")
    await expect(toggle).not.toHaveCSS("background-color", background)
    const viewer = page.getByRole("region", { name: "Full-size Mermaid diagram" })
    await page.keyboard.press("Tab")
    await expect(viewer).toBeFocused()
    expect(await diagram(page).evaluate(svg => svg.getBoundingClientRect().width)).toBeGreaterThan(standardWidth)
    await viewer.press("ArrowRight")
    await expect.poll(() => viewer.evaluate(element => element.scrollLeft)).toBeGreaterThan(0)
  })
})

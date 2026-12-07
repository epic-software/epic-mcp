import { useMemo, useSyncExternalStore } from "react"

/** What a prompt or a draft list shows of one unsaved draft. */
export interface OpenDraft {
  readonly key: string
  readonly label: string
  readonly href?: string
}

export interface DraftOptions<T> {
  /** The name a prompt shows for the draft. */
  label: string
  /** The value while nothing is held, and the baseline a rule compares with. */
  initial: T
  /** Says whether a held value is unsaved input. Without a rule, a held value is a draft by presence. */
  dirty?: (value: T, initial: T) => boolean
  /** Carries an edited value from its prior baseline to a newly read baseline. */
  rebaseValue?: (value: T, previous: T, next: T) => T
  /** The page that shows the draft. A page link that leaves this page asks about it. */
  href?: string
}

/** One draft of a scope. The scope holds the value, so no unmount, remount or hidden view can lose it. */
export interface Draft<T> {
  get(): T
  set(next: T | ((current: T) => T)): void
  /** Moves the baseline and rebases dirty input through the draft's merge rule, when supplied. */
  rebase(initial: T): void
  dirty(): boolean
  /** Drops the held value. Every intended discard calls it: Cancel, a save, leaving for good. */
  clear(): void
  subscribe(listener: () => void): () => void
  /** Changes with every change of the value or the baseline. `useDraft` renders from it. */
  version(): number
}

/** A draft that holds its own content, such as a store with phases. */
export interface AdoptedDraft {
  label: string
  dirty: () => boolean
  /** Called on a discard and at the end of the scope. The adopter decides what it clears: the store only calls it. */
  clear: () => void
  href?: string
}

export interface DraftStore {
  /** A value draft. The first open of a key sets its label, rule and baseline. Opening the key again returns the same draft. */
  open<T>(key: string, options: DraftOptions<T>): Draft<T>
  /** Lists a draft that holds its own content. Returns its release. */
  adopt(key: string, draft: AdoptedDraft): () => void
  /** The unsaved drafts at the moment of the call. No render or effect has to run first. */
  dirty(): readonly OpenDraft[]
  /**
   * What a confirmed discard does to one draft: a held value goes, and an adopted draft gets its `clear` called.
   * The entry stays. An adopted draft is listed for as long as its own `dirty` says so, whatever its `clear` did.
   */
  discard(key: string): void
}

/** A lifetime with a name and an owner. It lives outside React, so no key, Activity or route ends it. */
export interface Scope {
  /** Aborted when the scope ends: start nothing new and ignore late results. */
  readonly signal: AbortSignal
  /** One instance per key for the life of the scope. */
  store<T>(key: string, create: (scope: Scope) => T): T
  readonly drafts: DraftStore
  /** Discards the drafts, aborts the signal and ends every scope made from this one. Its owner calls it from an event handler, never from an effect. */
  end(): void
}

type Entry = { label: string; href?: string; dirty: () => boolean; discard: () => void; draft?: unknown }

function createDraftStore(ended: () => boolean) {
  const entries = new Map<string, Entry>()

  function open<T>(key: string, { label, initial, dirty: differs, rebaseValue, href }: DraftOptions<T>): Draft<T> {
    const existing = entries.get(key)
    if (existing?.draft) return existing.draft as Draft<T>
    if (existing) throw new Error(`The draft key "${key}" belongs to an adopted draft.`)
    let baseline = initial
    let held: { value: T } | undefined
    let version = 0
    const listeners = new Set<() => void>()
    const changed = () => {
      version++
      for (const listener of [...listeners]) listener()
    }
    const dirty = () => held !== undefined && (differs ? differs(held.value, baseline) : true)
    const get = () => held ? held.value : baseline
    const draft: Draft<T> = {
      get,
      set(next) {
        if (ended()) return
        held = { value: typeof next === "function" ? (next as (current: T) => T)(get()) : next }
        changed()
      },
      rebase(next) {
        if (ended()) return
        if (held && dirty()) {
          if (rebaseValue) held = { value: rebaseValue(held.value, baseline, next) }
        } else held = undefined
        baseline = next
        if (!dirty()) held = undefined
        changed()
      },
      dirty,
      clear() {
        if (!held) return
        held = undefined
        changed()
      },
      subscribe(listener) {
        listeners.add(listener)
        return () => { listeners.delete(listener) }
      },
      version: () => version,
    }
    // A draft opened after the end is held by nothing: it reads its initial value and ignores writes.
    if (!ended()) entries.set(key, { label, href, dirty, discard: draft.clear, draft })
    return draft
  }

  const store: DraftStore = {
    open,
    adopt(key, { label, dirty, clear, href }) {
      if (ended()) return () => {}
      if (entries.get(key)?.draft) throw new Error(`The draft key "${key}" belongs to a value draft.`)
      const entry: Entry = { label, href, dirty, discard: clear }
      entries.set(key, entry)
      return () => { if (entries.get(key) === entry) entries.delete(key) }
    },
    dirty: () => [...entries].flatMap(([key, { label, href, dirty }]) => dirty() ? [{ key, label, ...(href !== undefined && { href }) }] : []),
    discard(key) { entries.get(key)?.discard() },
  }
  return {
    store,
    empty() {
      for (const entry of [...entries.values()]) entry.discard()
      entries.clear()
    },
  }
}

/** Makes a scope. A scope made from a parent ends with it. */
export function createScope(parent?: Scope): Scope {
  const controller = new AbortController()
  const stores = new Map<string, unknown>()
  const drafts = createDraftStore(() => controller.signal.aborted)
  const scope: Scope = {
    signal: controller.signal,
    drafts: drafts.store,
    store<T>(key: string, create: (scope: Scope) => T) {
      // An ended scope keeps nothing, so a late caller gets an instance that nobody else sees.
      if (controller.signal.aborted) return create(scope)
      if (!stores.has(key)) stores.set(key, create(scope))
      return stores.get(key) as T
    },
    end() {
      if (controller.signal.aborted) return
      parent?.signal.removeEventListener("abort", scope.end)
      controller.abort()
      stores.clear()
      drafts.empty()
    },
  }
  if (parent?.signal.aborted) scope.end()
  else parent?.signal.addEventListener("abort", scope.end, { once: true })
  return scope
}

/** A drop-in for `useState` whose value lives in the scope. Holding the draft is registering it. */
export function useDraft<T>(scope: Scope, key: string, options: DraftOptions<T>) {
  // biome-ignore lint/correctness/useExhaustiveDependencies(options): The first open of a key sets its label, rule and baseline.
  const draft = useMemo(() => scope.drafts.open(key, options), [scope, key])
  useSyncExternalStore(draft.subscribe, draft.version)
  return [draft.get(), draft.set, draft] as const
}

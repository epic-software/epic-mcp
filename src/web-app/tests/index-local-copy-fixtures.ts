import type { IndexComparison, IndexTransfer, PairedThing, TransferStep } from "../src/features/index/local-copy/local-copy.ts"

// One index of a connected installation, in the shapes the three tools of a local copy answer with.

export const index = { workspaceId: "10000000-0000-0000-0000-000000000001", shortKey: "guide" }

export function thing(kind: PairedThing["kind"], id: string, state: PairedThing["state"], rest: Partial<PairedThing> = {}): PairedThing {
  return { kind, id, name: id, state, localRevision: null, hostRevision: null, folder: null, note: null, clashKey: null, title: null, description: null, ...rest }
}

export function step(kind: TransferStep["kind"], id: string, fate: TransferStep["fate"] = "done", reason: string | null = null): TransferStep {
  return { kind, id, name: id, fate, reason, previousRevision: null, revision: null, folder: null }
}

export function comparison(rest: Partial<IndexComparison> = {}): IndexComparison {
  return {
    index, dossierId: null, onThisPc: true, onTheHost: true, workspaceOnThisPc: true, workspaceOnTheHost: true,
    things: [], plan: null, wouldSend: [], wouldLeave: [], ...rest,
  }
}

export function transfer(rest: Partial<IndexTransfer> = {}): IndexTransfer {
  return { index, dossierId: null, steps: [], complete: true, stopped: null, requiresConfirmation: false, question: null, ...rest }
}

/** An answer that a test gives later, for a call that the person can leave behind. */
export function later<T>() {
  let settle: (value: T) => void = () => {}
  const promise = new Promise<T>(resolve => { settle = resolve })
  return { promise, give: (value: T) => settle(value) }
}

/** Answers a tool from a list, one answer for each call, and keeps what each call was given. */
export function answering<A extends unknown[], R>(...answers: (R | Error | Promise<R>)[]) {
  const calls: A[] = []
  return {
    calls,
    async answer(...args: A): Promise<R> {
      calls.push(args)
      if (!answers.length) throw new Error("Unexpected call " + JSON.stringify(args))
      const next = await (answers.shift() as R | Error | Promise<R>)
      if (next instanceof Error) throw next
      return next
    },
  }
}

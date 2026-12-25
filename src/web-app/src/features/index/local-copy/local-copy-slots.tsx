import type { LocalCopyPageProps, LocalCopySlots } from "@epic/web-features/host"
import type { NamedStorage } from "../index-storage"
import { LocalCopyAction } from "./local-copy-action"
import { LocalCopyMark } from "./local-copy-mark"
import { LocalCopyNotice } from "./local-copy-notice"
import { LocalCopy } from "./local-copy-page"

const parts = { Mark: LocalCopyMark, Action: LocalCopyAction, Notice: LocalCopyNotice }

/** The parts of a local copy for the Index view, by the storage of the page. Each keeps its identity, so the page around the view stays mounted. */
export const localCopySlots: Readonly<Record<NamedStorage, LocalCopySlots>> = {
  connected: { ...parts, Page: (props: LocalCopyPageProps) => <LocalCopy {...props} storage="connected" /> },
  local: { ...parts, Page: (props: LocalCopyPageProps) => <LocalCopy {...props} storage="local" /> },
}

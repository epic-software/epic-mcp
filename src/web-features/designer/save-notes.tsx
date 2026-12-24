/** What the person has to know about a save besides the reason that it failed. */
export function SaveNotes({ allowed, uncertain }: { allowed: boolean; uncertain: boolean }) {
  return <>
    {!allowed && <p role="status" className="text-sm">You can no longer save here. Copy what you need before you close.</p>}
    {uncertain && <p className="text-sm">The save may have succeeded. Retry the same request or refresh Designer before you make another edit.</p>}
  </>
}

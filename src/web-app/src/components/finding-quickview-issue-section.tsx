import { FindingQuickviewIssue } from "@/components/finding-quickview-issue"
import { useFindingIssueDraft } from "@/hooks/use-finding-issue-draft"
import type { FindingIssueReceipt, FindingIssueTarget, OpenFindingIssue } from "@/lib/review-contracts"
import type { ReviewRowViewModel } from "@/viewmodels/findings"

/**
 * Gives the "open issue" view its draft for one Finding row. The view itself only renders.
 */
export function FindingQuickviewIssueSection({ row, openLink, onReadIssueTarget, onOpenIssue }: {
  row: ReviewRowViewModel
  openLink: (url: string) => Promise<void>
  onReadIssueTarget: (findingId: string) => Promise<FindingIssueTarget>
  onOpenIssue: (command: OpenFindingIssue) => Promise<FindingIssueReceipt>
}) {
  const draft = useFindingIssueDraft(row, row.content, { readIssueTarget: onReadIssueTarget, openIssue: onOpenIssue })
  return <FindingQuickviewIssue draft={draft} openLink={openLink} />
}

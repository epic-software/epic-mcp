import { useEffect, useState } from "react"
import type { WorkspaceGateway, WorkspaceReviewRepository } from "@/lib/workspace-gateway"

export function RepositoryReviews({ gateway }: { gateway: WorkspaceGateway }) {
  const [repositories, setRepositories] = useState<WorkspaceReviewRepository[]>()
  const [error, setError] = useState("")

  useEffect(() => {
    const controller = new AbortController()
    gateway.readReviewCatalog(controller.signal).then(result => {
      if (!controller.signal.aborted) setRepositories(result)
    }, () => {
      if (!controller.signal.aborted) setError("Could not load repository reviews.")
    })
    return () => controller.abort()
  }, [gateway])

  return <section className="mx-auto w-full max-w-5xl space-y-6 px-4 py-8 sm:px-8">
    <h1 className="text-2xl font-semibold tracking-tight">Repositories</h1>
    {error ? <p role="alert">{error}</p>
      : !repositories ? <p role="status">Loading repository reviews...</p>
      : repositories.length === 0 ? <p>No repositories are registered in this Workspace.</p>
      : repositories.map(repository => <article key={JSON.stringify([repository.workspaceName, repository.repositoryName, repository.checkoutPath])} className="space-y-4 rounded-xl border p-4">
        <header>
          <h2 className="text-xl font-semibold">{repository.workspaceName}</h2>
          <p>{repository.shortName ?? repository.repositoryName}</p>
          {repository.shortName && repository.shortName !== repository.repositoryName && <p className="text-sm text-muted-foreground">{repository.repositoryName}</p>}
          {repository.checkoutPath && <p className="break-all text-sm text-muted-foreground">{repository.checkoutPath}</p>}
        </header>
        {repository.pullRequests.length === 0 && <p>No linked pull requests.</p>}
        {repository.pullRequests.map(pull => <section key={pull.number !== null ? `number:${pull.number}` : `external:${pull.externalReference}`} className="space-y-2 border-t pt-4">
          <h3 className="font-semibold">
            {pull.webUrl ? <a className="underline" href={pull.webUrl} target="_blank" rel="noreferrer">{pull.title ?? "Pull request"}</a> : pull.title ?? "Pull request"}{" "}
            <span>{pull.number === null ? pull.externalReference : `#${pull.number}`}</span>
          </h3>
          <p className="text-sm text-muted-foreground">{[pull.status, pull.isDraft ? "Draft" : null, `Observed ${pull.observedAtUtc.slice(0, 10)} UTC`].filter(Boolean).join(" · ")}</p>
          {pull.findings.length === 0 ? <p>No linked Findings.</p> : <ul className="space-y-2">
            {pull.findings.map(finding => <li key={finding.id} className="rounded-lg border p-3">
              <h4 className="font-medium">{finding.title}</h4>
              <p>{finding.description}</p>
              <p className="break-all text-sm text-muted-foreground">{finding.severity} · {finding.displayId}</p>
            </li>)}
          </ul>}
        </section>)}
      </article>)}
  </section>
}

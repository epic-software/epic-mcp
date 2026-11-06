import { useEffect, useState, type FormEvent } from "react"

import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card"
import { Input } from "@/components/ui/input"
import { Field, FieldDescription, FieldError, FieldGroup, FieldLabel, FieldSet } from "@/components/ui/field"
import { Textarea } from "@/components/ui/textarea"
import { COMMENT_WRITING_STYLE_MAX_LENGTH, type WorkspaceGateway, type WorkspaceSettings } from "@/lib/workspace-gateway"

export function SettingsPage({ gateway }: { gateway: Pick<WorkspaceGateway, "readSettings" | "saveSettings"> }) {
  const [settings, setSettings] = useState<WorkspaceSettings>()
  const [organizationUrl, setOrganizationUrl] = useState("")
  const [writingStyle, setWritingStyle] = useState("")
  const [loading, setLoading] = useState(true)
  const [saving, setSaving] = useState(false)
  const [saved, setSaved] = useState(false)
  const [error, setError] = useState("")
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    const controller = new AbortController()
    setLoading(true)
    setError("")
    gateway.readSettings(controller.signal).then(value => {
      if (controller.signal.aborted) return
      setSettings(value)
      setOrganizationUrl(value.azureDevOpsOrganizationUrl ?? "")
      setWritingStyle(value.azureDevOpsCommentWritingStyle)
      setLoading(false)
    }, failure => {
      if (controller.signal.aborted) return
      setError(failure instanceof Error ? failure.message : "Epic could not load settings.")
      setLoading(false)
    })
    return () => controller.abort()
  }, [gateway, attempt])

  const changed = settings && (organizationUrl.trim() !== (settings.azureDevOpsOrganizationUrl ?? "") || writingStyle !== settings.azureDevOpsCommentWritingStyle)

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (saving || !changed || writingStyle.length > COMMENT_WRITING_STYLE_MAX_LENGTH) return
    setSaving(true)
    setSaved(false)
    setError("")
    try {
      const value = await gateway.saveSettings({
        azureDevOpsOrganizationUrl: organizationUrl.trim() || null,
        azureDevOpsCommentWritingStyle: writingStyle,
      })
      setSettings(value)
      setOrganizationUrl(value.azureDevOpsOrganizationUrl ?? "")
      setWritingStyle(value.azureDevOpsCommentWritingStyle)
      setSaved(true)
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : "Epic could not save settings.")
    } finally {
      setSaving(false)
    }
  }

  return (
    <div className="mx-auto flex w-full max-w-3xl flex-1 flex-col gap-6 px-4 py-8 sm:px-8">
      <header><h1 className="text-2xl font-semibold tracking-tight">Settings</h1><p className="mt-2 text-sm text-muted-foreground">Preferences shared across your Epic workspaces.</p></header>
      {loading ? <p role="status" className="text-sm text-muted-foreground">Loading settings...</p>
        : !settings ? <div className="space-y-3"><p role="alert" className="text-sm text-destructive">{error}</p><Button variant="outline" onClick={() => setAttempt(value => value + 1)}>Try again</Button></div>
        : <Card className="shadow-none">
          <CardHeader><CardTitle>Azure DevOps</CardTitle><CardDescription>Choose the organization and how Epic writes comments.</CardDescription></CardHeader>
          <CardContent>
            <form className="space-y-6 sm:space-y-8" onSubmit={save}>
              <FieldSet disabled={saving}><FieldGroup>
              <Field>
                <FieldLabel htmlFor="ado-organization-url">Organization URL</FieldLabel>
                <Input id="ado-organization-url" type="url" pattern="https://.*" placeholder="https://dev.azure.com/your-organization"
                  value={organizationUrl} disabled={saving} onChange={event => { setOrganizationUrl(event.target.value); setSaved(false) }} />
              </Field>
              <Field>
                <FieldLabel htmlFor="ado-comment-writing-style">Comment writing style</FieldLabel>
                <Textarea id="ado-comment-writing-style" className="min-h-40 resize-y" rows={8} maxLength={COMMENT_WRITING_STYLE_MAX_LENGTH}
                  aria-describedby="ado-writing-style-hint ado-writing-style-count" placeholder="Use short sentences. Explain the consequence, then suggest a fix."
                  value={writingStyle} disabled={saving} onChange={event => { setWritingStyle(event.target.value); setSaved(false) }} />
                <div className="flex flex-wrap justify-between gap-2 text-xs text-muted-foreground">
                  <FieldDescription id="ado-writing-style-hint" className="text-xs">Instructions for comments written by Epic.</FieldDescription>
                  <p id="ado-writing-style-count">{writingStyle.length} / {COMMENT_WRITING_STYLE_MAX_LENGTH} characters</p>
                </div>
              </Field>
              </FieldGroup></FieldSet>
              <div className="flex flex-wrap items-center gap-3 rounded-lg border border-border bg-muted/30 p-3">
                <Badge variant="outline">{settings.azureDevOpsPatConfigured ? "Access token configured" : "Access token not configured"}</Badge>
                <p className="text-xs text-muted-foreground">The access token comes from EPIC_ADO_PAT in the MCP environment.</p>
              </div>
              {error && <FieldError>{error}</FieldError>}
              <div className="flex items-center gap-4">
                <Button type="submit" disabled={saving || !changed} className="bg-action text-action-foreground hover:bg-action/90">{saving ? "Saving..." : "Save settings"}</Button>
                {saved && <p role="status" className="text-sm text-muted-foreground">Settings saved.</p>}
              </div>
            </form>
          </CardContent>
        </Card>}
    </div>
  )
}

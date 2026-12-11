import { Component, type ReactNode } from "react"
import { Page } from "../chrome/page.tsx"

export class ModuleErrorBoundary extends Component<{ name: string; control?: ReactNode; children: ReactNode }, { failed: boolean }> {
  state = { failed: false }

  static getDerivedStateFromError() {
    return { failed: true }
  }

  render() {
    if (!this.state.failed) return this.props.children
    return <Page title={this.props.name}>
      <div className="flex items-center gap-4 p-6">
        <p role="alert">{this.props.name} could not display this view.</p>
        {this.props.control}
        <button type="button" className="underline hover:decoration-2" onClick={() => this.setState({ failed: false })}>Reload view</button>
      </div>
    </Page>
  }
}

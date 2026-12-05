import { Component, type ReactNode } from "react"

export class ModuleErrorBoundary extends Component<{ name: string; control?: ReactNode; children: ReactNode }, { failed: boolean }> {
  state = { failed: false }

  static getDerivedStateFromError() {
    return { failed: true }
  }

  render() {
    if (!this.state.failed) return this.props.children
    return <div className="flex items-center gap-4 p-6">
      <p role="alert">{this.props.name} could not display this view.</p>
      {this.props.control}
      <button type="button" className="underline" onClick={() => this.setState({ failed: false })}>Reload view</button>
    </div>
  }
}

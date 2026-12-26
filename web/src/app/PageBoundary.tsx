import { Component, type ReactNode } from 'react';
import { ApiError } from '../api/client';
import { ErrorView } from '../components/Pages';

/**
 * A page that cannot be drawn shows an error instead of taking the whole app away. The usual case: BlueAdmin was upgraded while this
 * tab was open, so the page's script no longer exists; only a reload brings the new one. Another page starts afresh.
 */
export class PageBoundary extends Component<{ path: string; children: ReactNode }, { failed: boolean }> {
  override state = { failed: false };

  static getDerivedStateFromError() {
    return { failed: true };
  }

  override componentDidUpdate(before: { path: string }) {
    if (this.state.failed && before.path !== this.props.path) this.setState({ failed: false });
  }

  override render() {
    return this.state.failed ? <ErrorView error={new ApiError(0, 'page_failed')} onRetry={() => window.location.reload()} /> : this.props.children;
  }
}

// ============================================================
// AppErrorBoundary — catches an error thrown while rendering any page
// and shows AppErrorFallback instead of letting React unmount the
// whole app, which is what a user sees as a blank white page.
//
// It is a class on purpose — the one exception to this codebase's
// `export function` components: React only lets a class component
// catch render errors (getDerivedStateFromError); there is no hook.
//
// Recovery: once an error is showing, a change of the route path — the
// fallback's "Back to devices" link, or the browser's Back button —
// clears it and renders the app again. The check compares against the
// PREVIOUS state too, so the very update that caught the error (which
// may itself be a navigation) does not immediately retry it. It is NOT
// keyed by the path, which would remount every provider below it on
// each ordinary navigation.
//
// The error goes to the browser console and nowhere else: this app
// holds location data, and nothing about a crash is sent off the
// device.
// ============================================================

import { Component } from 'react'
import type { ErrorInfo, ReactNode } from 'react'
import { AppErrorFallback } from './AppErrorFallback'

type AppErrorBoundaryProps = {
  // The current route path, from App's useLocation(). A change clears a
  // caught error — see the banner.
  resetKey: string
  children: ReactNode
}

type AppErrorBoundaryState = {
  hasError: boolean
}

export class AppErrorBoundary extends Component<AppErrorBoundaryProps, AppErrorBoundaryState> {
  state: AppErrorBoundaryState = { hasError: false }

  static getDerivedStateFromError(): AppErrorBoundaryState {
    return { hasError: true }
  }

  componentDidCatch(error: Error, info: ErrorInfo): void {
    console.error('Render error caught by AppErrorBoundary:', error, info.componentStack)
  }

  componentDidUpdate(previousProps: AppErrorBoundaryProps, previousState: AppErrorBoundaryState): void {
    if (this.state.hasError && previousState.hasError && previousProps.resetKey !== this.props.resetKey) {
      this.setState({ hasError: false })
    }
  }

  render(): ReactNode {
    if (this.state.hasError) {
      return <AppErrorFallback />
    }
    return this.props.children
  }
}

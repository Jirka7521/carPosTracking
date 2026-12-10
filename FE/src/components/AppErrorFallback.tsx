// ============================================================
// AppErrorFallback — what AppErrorBoundary shows in place of the app
// after a render error, instead of a blank white page.
//
// It says what happened in one sentence, names the one cause we know
// of (the browser's own page translation, see README "Browser page
// translation"), and offers the two ways out: a full reload, which
// rebuilds everything from scratch, and the device list, which is a
// route change — AppErrorBoundary clears itself when the path changes,
// so that one recovers without a reload.
//
// It renders outside AppLayout on purpose: the header is part of what
// may have just failed, so it relies on nothing but i18n and the router.
// ============================================================

import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'

export function AppErrorFallback() {
  const { t } = useTranslation('common')

  return (
    <div className="error-state" style={{ minHeight: '100svh' }} role="alert">
      <h2>{t('errorBoundary.title')}</h2>
      <p>{t('errorBoundary.body')}</p>
      <p>{t('errorBoundary.translationHint')}</p>
      <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', justifyContent: 'center' }}>
        <button type="button" className="btn btn-primary" onClick={() => window.location.reload()}>
          {t('errorBoundary.reload')}
        </button>
        <Link to="/home" className="btn btn-secondary">
          {t('errorBoundary.home')}
        </Link>
      </div>
    </div>
  )
}

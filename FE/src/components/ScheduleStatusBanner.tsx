// ---------------------------------------------------------------------------
// ScheduleStatusBanner — what is in force, why, and what happens next.
//
//    Now: Night · since Thu 22:00 → switches to Day at Fri 06:00 (in 3 h 12 m)
//
// One line, always true, always answerable without reading the rules. It has two
// forms:
//
//   NORMAL   green — the schedule is in charge and this is what it decided.
//   OVERRIDE amber — somebody saved settings by hand and they hold until the
//                    stated moment, with a button to end that early.
//
// The amber form is the one that earns the component. Without it, a device
// quietly ignoring its own schedule for the next six hours looks exactly like
// one obeying it, and the only way to find out is to remember having saved.
//
// Every instant comes from the SERVER's evaluation. The browser's clock is used
// only for the "(in 3 h 12 m)" gloss, which is why that is the one part phrased
// loosely enough to be harmless if the two disagree by a minute.
// ---------------------------------------------------------------------------

import { Trans, useTranslation } from 'react-i18next'
import type { DeviceScheduleOverrideDto, DeviceScheduleStatusDto } from '../services/apiTypes'
import { parseApiTimestamp } from '../utils/dates'
import { describeTimeUntil, formatLocalDayTime } from '../utils/schedule'

export type ScheduleStatusBannerProps = {
  status: DeviceScheduleStatusDto
  // Present only while a manual save is holding the schedule off.
  override: DeviceScheduleOverrideDto | null
  // Null until the worker has completed a pass over this device.
  evaluatedAt: string | null
  isResuming: boolean
  onResume: () => void
}

export function ScheduleStatusBanner({
  status,
  override,
  evaluatedAt,
  isResuming,
  onResume,
}: ScheduleStatusBannerProps) {
  const { t } = useTranslation('schedule')

  if (override !== null) {
    return <OverrideBanner override={override} isResuming={isResuming} onResume={onResume} />
  }

  const since: Date | null = status.activeSince ? parseApiTimestamp(status.activeSince) : null
  const next: Date | null = status.nextChangeAt ? parseApiTimestamp(status.nextChangeAt) : null

  return (
    <div className="schedule-status schedule-status--active" role="status">
      <div className="schedule-status-main">
        <span className="schedule-status-label">{t('status.now')}</span>
        <span className="schedule-status-profile">
          {status.activeProfileName ?? t('status.noProfile')}
        </span>
        {status.activeRuleId === null ? (
          // Naming the fallback explicitly matters: "why is it on Day at
          // midnight?" is answered by "no rule covers this hour", and that is not
          // guessable from the profile name alone.
          <span className="schedule-status-tag">{t('status.fallback')}</span>
        ) : null}
        {since !== null ? (
          <span className="hint">{t('status.since', { when: formatLocalDayTime(since) })}</span>
        ) : null}
      </div>

      {/* Both branches are wrapped in a <span> so switching between them swaps
          elements, not bare text nodes, which browser page translation would
          have replaced (FE README, "Browser page translation"). */}
      <p className="schedule-status-next">
        {next === null || status.nextProfileName === null ? (
          // A schedule that resolves the same way all week. Saying so is better
          // than an empty space the reader reads as "still loading".
          <span>{t('status.neverSwitches')}</span>
        ) : (
          // <Trans> because the two emphasised values sit inside one sentence
          // whose word order differs between languages.
          <span>
            <Trans
              i18nKey="status.switchesTo"
              ns="schedule"
              values={{
                profile: status.nextProfileName,
                when: formatLocalDayTime(next),
                until: describeTimeUntil(next),
              }}
              components={{ strong: <strong />, quiet: <span className="hint" /> }}
            />
          </span>
        )}
      </p>

      <DeviceReport status={status} />

      {evaluatedAt === null ? (
        // An enabled schedule the worker has not reached yet. Distinguishing
        // "computed and acted on" from "computed for display only" is the whole
        // reason the API returns this timestamp.
        <p className="hint">{t('status.awaitingFirstPass')}</p>
      ) : null}
    </div>
  )
}

// What the tracker itself last said it was running.
//
// Worth its own line because the device switches profiles on its own, from a
// bundle cached on its SD card, and can therefore be somewhere the server did not
// put it — a clock that has drifted, a bundle that never arrived. Everything
// above this is what the rules SAY; this is what the hardware DID.
//
// Three states, and the quiet one matters most: a device that agrees gets a plain
// grey line, because the normal case must not look like a warning.
function DeviceReport({ status }: { status: DeviceScheduleStatusDto }) {
  const { t } = useTranslation('schedule')

  const reportedAt: Date | null = status.reportedAt ? parseApiTimestamp(status.reportedAt) : null

  if (status.reportedProfileName === null || reportedAt === null) {
    // Either firmware that does not switch itself — in which case the server is
    // driving it, exactly as it always did, and there is nothing to report — or a
    // device that has not been heard from since it gained a schedule.
    return null
  }

  // A bundle newer than the one the device holds is a delivery in flight, not a
  // fault, and says so rather than showing the profile difference as a problem.
  const isBehind: boolean =
    status.reportedScheduleVersion !== null &&
    status.reportedScheduleVersion < status.bundleVersion

  return (
    <p className={status.isDeviceInStep === false && !isBehind ? 'schedule-status-device is-adrift' : 'hint'}>
      <Trans
        i18nKey="status.deviceReports"
        ns="schedule"
        values={{ profile: status.reportedProfileName, when: formatLocalDayTime(reportedAt) }}
        components={{ strong: <strong /> }}
      />
      {/* <span>, not bare text: see FE README, "Browser page translation". */}
      {isBehind ? <span> {t('status.deviceBehind')}</span> : null}
      {!isBehind && status.isDeviceInStep === false ? <span> {t('status.deviceAdrift')}</span> : null}
    </p>
  )
}

function OverrideBanner({
  override,
  isResuming,
  onResume,
}: {
  override: DeviceScheduleOverrideDto
  isResuming: boolean
  onResume: () => void
}) {
  const { t } = useTranslation('schedule')

  const until: Date | null = parseApiTimestamp(override.until)

  return (
    <div className="schedule-status schedule-status--override" role="status">
      <div className="schedule-status-main">
        <span className="schedule-status-label">{t('override.label')}</span>
        <span className="schedule-status-profile">{t('override.manual')}</span>
      </div>

      {/* Both branches in a <span>, as in the status banner above. */}
      <p className="schedule-status-next">
        {until === null ? (
          <span>{t('override.resumesNextSwitch')}</span>
        ) : (
          <span>
            <Trans
              i18nKey="override.returnsAt"
              ns="schedule"
              values={{
                profile: override.resumingProfileName ?? t('override.scheduledProfile'),
                when: formatLocalDayTime(until),
                until: describeTimeUntil(until),
              }}
              components={{ strong: <strong />, quiet: <span className="hint" /> }}
            />
          </span>
        )}
      </p>

      <button
        type="button"
        className="btn btn-secondary btn-sm"
        onClick={onResume}
        disabled={isResuming}
        title={t('override.resumeHint')}
      >
        {isResuming ? t('override.resuming') : t('override.resume')}
      </button>
    </div>
  )
}

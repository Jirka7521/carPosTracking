// ---------------------------------------------------------------------------
// ScheduleSection — the "Settings schedule" panel on the device settings tab.
//
// Four parts, top to bottom, in the order somebody reads them:
//
//   1. STATUS   what is in force, since when, what it changes to and when —
//               or the amber override banner, if a manual save is holding the
//               schedule off. (ScheduleStatusBanner)
//   2. TIMELINE the whole week as coloured blocks, so a gap, an overlap or a
//               DST-shifted switch time is visible instead of deduced.
//               (ScheduleTimeline)
//   3. PROFILES the named value sets, each editable in place.
//   4. RULES    the weekly windows, in the order they are actually evaluated.
//
// STATE LIVES ABOVE THIS COMPONENT. DeviceSettingsTab owns the schedule and
// fetches it once, because the settings panel needs it too — for the override
// banner and the confirmation dialog — and two components polling the same
// endpoint would be one request too many every thirty seconds. Everything here
// reports a change by handing the parent the state the API returned.
//
// That is also why no mutation is followed by a re-read: every schedule endpoint
// answers with the whole recomputed state, so "add a rule" and "what is in force
// now" arrive together and can never be one render out of step.
//
// OFF IS ONE QUESTION. All four parts sit behind ScheduleModeSwitch — one set
// of settings, or different settings on a schedule — and its Save button:
// most trackers never need a schedule, and a disabled one used to fill the tab
// with empty profile and rule lists anyway. Switched off, the section is that
// question; the profiles and rules are kept on the server and come back with
// it. The choice is held unsaved until Save, like every other setting on the
// tab, because saving it changes what the tracker runs. The first switch-on
// needs no setup: the
// API will not run a schedule without a fallback profile, so the current
// settings are saved as one (see enableWithDefaultProfile). With no rules yet
// the fallback covers the whole week, so the device carries on exactly as it
// was until somebody adds a window.
//
// In Normal mode (uiMode/context.ts) the panel also says that settings now come
// from the profiles, since the tab hides the manual settings form beside it, and
// rule priorities are not shown.
// ---------------------------------------------------------------------------

import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import {
  createConfigProfile,
  createScheduleRule,
  deleteConfigProfile,
  deleteScheduleRule,
  fetchDeviceConfig,
  resumeDeviceSchedule,
  updateConfigProfile,
  updateDeviceSchedule,
  updateScheduleRule,
} from '../services/apiClient'
import type {
  DeviceConfigProfileDto,
  DeviceScheduleRuleDto,
  DeviceScheduleStateDto,
  SaveConfigProfileRequestDto,
  SaveScheduleRuleRequestDto,
} from '../services/apiTypes'
import { useUiMode } from '../uiMode/useUiMode'
import { CONFIG_FIELD_LABEL_KEYS, formatConfigValue } from '../utils/deviceConfig'
import { describeError } from '../utils/errors'
import {
  describeDaysMask,
  describeDuration,
  endMinuteOfDay,
  formatMinuteOfDay,
  utcWindowToLocal,
} from '../utils/schedule'
import { ScheduleModeSwitch } from './ScheduleModeSwitch'
import { ScheduleProfileEditor } from './ScheduleProfileEditor'
import { ScheduleRuleEditor } from './ScheduleRuleEditor'
import { ScheduleStatusBanner } from './ScheduleStatusBanner'
import { ScheduleTimeline } from './ScheduleTimeline'

// Which value differences are worth summarising on a collapsed profile row. The
// full set would wrap to three lines on every card; these three are what people
// actually distinguish profiles by.
const SUMMARY_KEYS = ['intervalSeconds', 'sleepBetween', 'fixTimeoutSeconds'] as const

// Where the tab's first read of the schedule got to. Tracked separately from the
// data because "no schedule yet" and "could not read the schedule" are different
// things to show a person, and conflating them into a null is what made this
// entire panel — profiles, rules, their Edit and Delete buttons — disappear
// without a word whenever the request failed.
export type ScheduleLoadStatus = 'loading' | 'ready' | 'error'

export type ScheduleSectionProps = {
  deviceId: string
  // Null until the first successful read. Kept across a failed refresh, which is
  // why it is independent of `status`.
  schedule: DeviceScheduleStateDto | null
  status: ScheduleLoadStatus
  error: string
  onRetry: () => void
  // Hands the parent the state an endpoint just returned, so the settings panel
  // beside this one updates in the same render.
  onScheduleChanged: (state: DeviceScheduleStateDto) => void
  // The tab's shared refresh counter, passed to the timeline so its "now" marker
  // follows the clock instead of freezing where the page was opened.
  refreshToken: number
}

/**
 * The section's chrome and its load states. The panel is always on screen —
 * that is the point — and it says which of the three states it is in rather
 * than rendering nothing and leaving the reader to conclude the feature was
 * never built.
 */
export function ScheduleSection({
  deviceId,
  schedule,
  status,
  error,
  onRetry,
  onScheduleChanged,
  refreshToken,
}: ScheduleSectionProps) {
  const { t } = useTranslation(['schedule', 'common'])

  return (
    <div className="settings-section">
      <div className="settings-section-header">
        <span className="settings-section-icon" aria-hidden="true">🗓</span>
        <h3>{t('schedule:title')}</h3>
      </div>

      <div className="settings-section-body">
        {/* The long explanation only once there is a schedule to explain; off,
            the switch's own hint says what it is for. */}
        {schedule?.enabled === true ? <p>{t('schedule:intro')}</p> : null}

        {status === 'loading' && schedule === null ? (
          <div className="loading-state" style={{ minHeight: 80 }}>
            <div className="spinner" />
            <span>{t('schedule:loading')}</span>
          </div>
        ) : null}

        {status === 'error' && schedule === null ? (
          <div className="banner banner--error" role="alert">
            <p style={{ margin: '0 0 8px' }}>{error}</p>
            <p className="hint" style={{ margin: '0 0 10px' }}>{t('schedule:loadErrorHint')}</p>
            <button type="button" className="btn btn-secondary btn-sm" onClick={onRetry}>
              {t('common:actions.retry')}
            </button>
          </div>
        ) : null}

        {schedule !== null ? (
          <ScheduleContent
            deviceId={deviceId}
            schedule={schedule}
            onScheduleChanged={onScheduleChanged}
            refreshToken={refreshToken}
          />
        ) : null}
      </div>
    </div>
  )
}

type ScheduleContentProps = {
  deviceId: string
  schedule: DeviceScheduleStateDto
  onScheduleChanged: (state: DeviceScheduleStateDto) => void
  refreshToken: number
}

/**
 * Everything below the intro paragraph, with the schedule known to be loaded.
 * Split out so the four parts below never have to reason about a null schedule
 * — the wrapper above has already settled that question.
 */
function ScheduleContent({
  deviceId,
  schedule,
  onScheduleChanged,
  refreshToken,
}: ScheduleContentProps) {
  // `settings` is in the list because a profile card names configuration
  // fields, whose label keys live in that namespace.
  const { t } = useTranslation(['schedule', 'common', 'errors', 'settings'])
  const { isExpert } = useUiMode()

  const [busy, setBusy] = useState<string>('')
  const [message, setMessage] = useState<string>('')
  const [isError, setIsError] = useState<boolean>(false)

  // The reader's unsaved answer to the on/off question; null when there is
  // none. Kept apart from the saved state rather than seeded from it, so a
  // background refresh moves the saved answer without overwriting a pick.
  const [chosenEnabled, setChosenEnabled] = useState<boolean | null>(null)

  // Which editor is open. 'new' creates; a Guid edits that row; null is closed.
  const [editingProfileId, setEditingProfileId] = useState<string | null>(null)
  const [editingRuleId, setEditingRuleId] = useState<string | null>(null)

  const activeProfileId: string | null = schedule.status?.activeProfileId ?? null
  const profileOrder: string[] = schedule.profiles.map((profile) => profile.id)

  // Every mutation goes through here: one place that runs the call, hands the
  // returned state up, closes the editor and reports the outcome. Without it,
  // eight handlers would each be five lines of the same error plumbing.
  async function run(
    key: string,
    action: () => Promise<DeviceScheduleStateDto>,
    successMessage: string,
    onDone?: () => void,
  ): Promise<void> {
    setBusy(key)
    setMessage('')
    try {
      onScheduleChanged(await action())
      setMessage(successMessage)
      setIsError(false)
      onDone?.()
    } catch (caught) {
      setMessage(describeError(caught, t('errors:scheduleChangeFailed')))
      setIsError(true)
    } finally {
      setBusy('')
    }
  }

  function handleSaveEnabled(enabled: boolean): void {
    const clearChoice = (): void => setChosenEnabled(null)

    if (enabled && schedule.fallbackProfileId === null) {
      const name: string = t('schedule:defaultProfileName')
      void run(
        'enabled',
        () => enableWithDefaultProfile(name),
        t('schedule:message.enabledWithDefault', { name }),
        clearChoice,
      )
      return
    }

    void run(
      'enabled',
      () => updateDeviceSchedule(deviceId, {
        enabled,
        fallbackProfileId: schedule.fallbackProfileId,
      }),
      enabled
        ? t('schedule:message.enabled')
        : t('schedule:message.disabled'),
      clearChoice,
    )
  }

  // The first switch-on, when there is no fallback yet: the device's current
  // settings become a profile under `name`, and that profile the fallback. A
  // profile already called that is reused rather than created again — the
  // API's names are unique regardless of case, and a retry after a create that
  // succeeded but an enable that did not would otherwise fail on the duplicate.
  async function enableWithDefaultProfile(name: string): Promise<DeviceScheduleStateDto> {
    const matches = (profile: DeviceConfigProfileDto): boolean =>
      profile.name.toLocaleLowerCase() === name.toLocaleLowerCase()

    let profile: DeviceConfigProfileDto | undefined = schedule.profiles.find(matches)
    if (profile === undefined) {
      const config = await fetchDeviceConfig(deviceId)
      const created: DeviceScheduleStateDto = await createConfigProfile(deviceId, {
        name,
        ...config.desired.values,
      })
      // Handed up now, not only at the end: if the enable below fails, the
      // profile is already on screen, and the retry finds it above.
      onScheduleChanged(created)
      profile = created.profiles.find(matches)
      if (profile === undefined) {
        // The create answered success without the profile in it; nothing sane
        // to enable. run() turns this into the generic failure message.
        throw new Error(t('errors:scheduleChangeFailed'))
      }
    }

    return updateDeviceSchedule(deviceId, { enabled: true, fallbackProfileId: profile.id })
  }

  function handleFallbackChange(fallbackProfileId: string): void {
    void run(
      'fallback',
      () => updateDeviceSchedule(deviceId, {
        enabled: schedule.enabled,
        fallbackProfileId: fallbackProfileId === '' ? null : fallbackProfileId,
      }),
      t('schedule:message.fallbackUpdated'),
    )
  }

  function handleResume(): void {
    void run('resume', () => resumeDeviceSchedule(deviceId), t('schedule:message.resumed'))
  }

  function handleProfileSubmit(profileId: string | null, payload: SaveConfigProfileRequestDto): void {
    void run(
      'profile',
      () => (profileId === null
        ? createConfigProfile(deviceId, payload)
        : updateConfigProfile(deviceId, profileId, payload)),
      profileId === null ? t('schedule:message.profileCreated') : t('schedule:message.profileSaved'),
      () => setEditingProfileId(null),
    )
  }

  function handleProfileDelete(profile: DeviceConfigProfileDto): void {
    // A profile is referenced by rules and possibly by the fallback, and the API
    // answers 409 rather than cascading — but the confirmation is still worth
    // having, because a profile nothing references is deleted without recourse.
    if (!window.confirm(t('schedule:confirm.deleteProfile', { name: profile.name }))) {
      return
    }
    void run(
      `profile-${profile.id}`,
      () => deleteConfigProfile(deviceId, profile.id),
      `Deleted "${profile.name}".`,
    )
  }

  function handleRuleSubmit(ruleId: string | null, payload: SaveScheduleRuleRequestDto): void {
    void run(
      'rule',
      () => (ruleId === null
        ? createScheduleRule(deviceId, payload)
        : updateScheduleRule(deviceId, ruleId, payload)),
      ruleId === null ? t('schedule:message.ruleAdded') : t('schedule:message.ruleSaved'),
      () => setEditingRuleId(null),
    )
  }

  function handleRuleDelete(rule: DeviceScheduleRuleDto): void {
    if (!window.confirm(t('schedule:confirm.deleteRule', { rule: describeRule(rule) }))) {
      return
    }
    void run(
      `rule-${rule.id}`,
      () => deleteScheduleRule(deviceId, rule.id),
      t('schedule:message.ruleDeleted'),
    )
  }

  // The rule's own isEnabled, flipped straight from the card. The editor carries
  // the same checkbox, but silencing a rule for an evening should not mean
  // opening a form and saving it back — and the card already shows the result,
  // so the round trip taught nothing. The API replaces the rule wholesale, hence
  // every other field is passed through untouched.
  function handleRuleToggleEnabled(rule: DeviceScheduleRuleDto): void {
    void run(
      `rule-${rule.id}`,
      () => updateScheduleRule(deviceId, rule.id, {
        profileId: rule.profileId,
        daysMaskUtc: rule.daysMaskUtc,
        startMinuteUtc: rule.startMinuteUtc,
        durationMinutes: rule.durationMinutes,
        priority: rule.priority,
        isEnabled: !rule.isEnabled,
      }),
      rule.isEnabled ? t('schedule:message.rulePaused') : t('schedule:message.ruleResumed'),
    )
  }

  // Why a profile cannot be deleted, or null when it can be.
  //
  // The API refuses with a 409 in exactly these two cases, and rightly so —
  // cascading would leave an hour of the week uncovered, with the tracker
  // quietly changing behaviour as the only evidence. But learning that only
  // AFTER pressing Delete, from a banner at the top of the panel, is a poor way
  // to be told. The answer is already in hand, so it is shown on the card.
  function describeDeleteBlock(profileId: string): string | null {
    if (schedule.fallbackProfileId === profileId) {
      return t('schedule:profile.isFallback')
    }
    const count: number = schedule.rules.filter((rule) => rule.profileId === profileId).length
    return count === 0 ? null : t('schedule:profile.usedByRules', { count })
  }

  const messageBanner = message ? (
    <div
      className={`banner ${isError ? 'banner--error' : 'banner--success'}`}
      role={isError ? 'alert' : 'status'}
    >
      {message}
    </div>
  ) : null

  const shownEnabled: boolean = chosenEnabled ?? schedule.enabled
  const isModeDirty: boolean = shownEnabled !== schedule.enabled

  // The on/off question with its own Save and Reset, styled like the settings
  // form's so the two read as one kind of control. The hint under them says
  // what Save is about to do when that is more than flipping a flag.
  const modeSwitch = (
    <>
      <ScheduleModeSwitch
        enabled={shownEnabled}
        onChange={(enabled) => { setChosenEnabled(enabled); setMessage('') }}
        disabled={busy !== ''}
      />

      {isModeDirty && shownEnabled && schedule.fallbackProfileId === null ? (
        <p className="hint">
          {t('schedule:modeSwitch.willCreateDefault', { name: t('schedule:defaultProfileName') })}
        </p>
      ) : null}

      <div className="config-actions">
        <button
          type="button"
          className="btn btn-primary"
          onClick={() => handleSaveEnabled(shownEnabled)}
          disabled={busy !== '' || !isModeDirty}
        >
          {busy === 'enabled' ? t('common:actions.saving') : t('common:actions.saveChanges')}
        </button>
        <button
          type="button"
          className="btn btn-secondary"
          onClick={() => setChosenEnabled(null)}
          disabled={busy !== '' || !isModeDirty}
        >
          {t('settings:save.reset')}
        </button>
        {isModeDirty ? <span className="hint">{t('settings:save.unsaved')}</span> : null}
      </div>
    </>
  )

  // Off: the question, and the outcome of the last save.
  if (!schedule.enabled) {
    return (
      <>
        {modeSwitch}
        {messageBanner}
      </>
    )
  }

  return (
    <>
      {modeSwitch}

      {/* -------- Fallback -------- */}
        <div className="schedule-controls">
          <div className="form-field">
            <label className="form-label" htmlFor="schedule-fallback">
              {t('schedule:fallback.label')}
            </label>
            <select
              id="schedule-fallback"
              className="form-input"
              value={schedule.fallbackProfileId ?? ''}
              disabled={busy !== '' || schedule.profiles.length === 0}
              onChange={(event) => handleFallbackChange(event.target.value)}
            >
              <option value="">{t('schedule:fallback.none')}</option>
              {schedule.profiles.map((profile) => (
                <option key={profile.id} value={profile.id}>{profile.name}</option>
              ))}
            </select>
            <span className="hint">{t('schedule:fallback.hint')}</span>
          </div>
        </div>

        {messageBanner}

        {/* -------- Status + timeline -------- */}
        {schedule.status !== null ? (
          <>
            <ScheduleStatusBanner
              status={schedule.status}
              override={schedule.override}
              evaluatedAt={schedule.evaluatedAt}
              isResuming={busy === 'resume'}
              onResume={handleResume}
            />

            <ScheduleTimeline
              rules={schedule.rules}
              fallbackProfileId={schedule.fallbackProfileId}
              fallbackProfileName={
                schedule.profiles.find((profile) => profile.id === schedule.fallbackProfileId)?.name
                ?? null
              }
              profileOrder={profileOrder}
              refreshToken={refreshToken}
            />
          </>
        ) : null}

        {/* Normal mode hides the manual settings form while a schedule runs,
            so say where the settings went. */}
        {!isExpert ? (
          <div className="banner banner--info" role="status">
            {t('schedule:fromProfilesNote')}
          </div>
        ) : null}

        {/* -------- Profiles -------- */}
        <div className="schedule-block">
          <h4 className="config-group-title">{t('schedule:profile.heading')}</h4>
          <p className="hint">{t('schedule:profile.intro')}</p>

          {schedule.profiles.length === 0 ? (
            <p className="hint">{t('schedule:profile.empty')}</p>
          ) : (
            <div className="schedule-list">
              {schedule.profiles.map((profile) => (
                <div className="schedule-card" key={profile.id}>
                  {editingProfileId === profile.id ? (
                    <ScheduleProfileEditor
                      key={profile.id}
                      profile={profile}
                      isActive={profile.id === activeProfileId}
                      isSaving={busy === 'profile'}
                      onSubmit={(payload) => handleProfileSubmit(profile.id, payload)}
                      onCancel={() => setEditingProfileId(null)}
                    />
                  ) : (
                    <div className="schedule-card-row">
                      <div className="schedule-card-main">
                        <div className="schedule-card-head">
                          <span className="schedule-card-name">{profile.name}</span>
                          {profile.id === activeProfileId ? (
                            <span className="config-sync-badge config-sync-badge--synced">
                              {t('schedule:profile.inForce')}
                            </span>
                          ) : null}
                          {profile.id === schedule.fallbackProfileId ? (
                            <span className="schedule-status-tag">{t('schedule:status.fallback')}</span>
                          ) : null}
                          {/* The mode decides how to read the summary below:
                              with motion wake on, those are only the parked
                              values, and the card should not pass them off as
                              the whole story. */}
                          {profile.values.motionEnabled ? (
                            <span className="schedule-status-tag">{t('schedule:profile.motionTag')}</span>
                          ) : null}
                        </div>

                        <p className="schedule-card-summary">
                          {SUMMARY_KEYS.map((key) =>
                            t('schedule:profile.summaryEntry', {
                              field: t(CONFIG_FIELD_LABEL_KEYS[key]),
                              value: formatConfigValue(key, profile.values),
                            }),
                          ).join(' · ')}
                        </p>
                      </div>

                      <div className="schedule-card-actions">
                        <div className="schedule-card-buttons">
                          <button
                            type="button"
                            className="btn btn-primary btn-sm"
                            onClick={() => { setEditingProfileId(profile.id); setMessage('') }}
                          >
                            {t('common:actions.edit')}
                          </button>
                          <button
                            type="button"
                            className="btn btn-danger btn-sm"
                            onClick={() => handleProfileDelete(profile)}
                            disabled={
                              busy === `profile-${profile.id}`
                              || describeDeleteBlock(profile.id) !== null
                            }
                          >
                            {t('common:actions.delete')}
                          </button>
                        </div>
                        {/* Under the button, not in a tooltip: the way out —
                            repoint those rules, or choose another fallback — has
                            to be readable without hovering or clicking. */}
                        {describeDeleteBlock(profile.id) !== null ? (
                          <span className="hint">{describeDeleteBlock(profile.id)}</span>
                        ) : null}
                      </div>
                    </div>
                  )}
                </div>
              ))}
            </div>
          )}

          {editingProfileId === 'new' ? (
            <div className="schedule-card">
              <ScheduleProfileEditor
                key="new-profile"
                profile={null}
                isActive={false}
                isSaving={busy === 'profile'}
                onSubmit={(payload) => handleProfileSubmit(null, payload)}
                onCancel={() => setEditingProfileId(null)}
              />
            </div>
          ) : (
            <button
              type="button"
              className="btn btn-secondary btn-sm"
              onClick={() => { setEditingProfileId('new'); setMessage('') }}
            >
              {t('schedule:profile.add')}
            </button>
          )}
        </div>

        {/* -------- Rules -------- */}
        <div className="schedule-block">
          <h4 className="config-group-title">{t('schedule:ruleList.heading')}</h4>
          <p className="hint">{t('schedule:ruleList.intro')}</p>

          {schedule.rules.length === 0 ? (
            <p className="hint">{t('schedule:ruleList.empty')}</p>
          ) : (
            <div className="schedule-list">
              {schedule.rules.map((rule) => (
                <div className="schedule-card" key={rule.id}>
                  {editingRuleId === rule.id ? (
                    <ScheduleRuleEditor
                      key={rule.id}
                      profiles={schedule.profiles}
                      rule={rule}
                      isSaving={busy === 'rule'}
                      onSubmit={(payload) => handleRuleSubmit(rule.id, payload)}
                      onCancel={() => setEditingRuleId(null)}
                    />
                  ) : (
                    <div className="schedule-card-row">
                      <div className="schedule-card-main">
                        <div className="schedule-card-head">
                          <span className="schedule-card-name">{describeRule(rule)}</span>
                          <span className="schedule-status-tag">→ {rule.profileName}</span>
                          {rule.id === schedule.status?.activeRuleId ? (
                            <span className="config-sync-badge config-sync-badge--synced">
                              {t('schedule:ruleList.matchingNow')}
                            </span>
                          ) : null}
                          {!rule.isEnabled ? (
                            <span className="config-sync-badge config-sync-badge--unknown">
                              {t('common:onOff.off')}
                            </span>
                          ) : null}
                        </div>

                        {/* Priority only where it can be edited: Expert mode. A
                            <span>, not a fragment of bare text, so browser page
                            translation cannot break the toggle (FE README,
                            "Browser page translation"). */}
                        <p className="schedule-card-summary">
                          {isExpert ? (
                            <span>{t('schedule:ruleList.prioritySummary', { priority: rule.priority })}{' '}· </span>
                          ) : null}
                          {describeDuration(rule.durationMinutes)}
                        </p>
                      </div>

                      <div className="schedule-card-actions">
                        <div className="schedule-card-buttons">
                          <button
                            type="button"
                            className="btn btn-primary btn-sm"
                            onClick={() => { setEditingRuleId(rule.id); setMessage('') }}
                          >
                            {t('common:actions.edit')}
                          </button>
                          {/* Beside Edit rather than inside it: pausing a rule
                              is the one change to it worth making in a hurry,
                              and it is reversible, so it does not need a form.
                              Shares Delete's busy key — one row, one change in
                              flight. */}
                          <button
                            type="button"
                            className="btn btn-secondary btn-sm"
                            onClick={() => handleRuleToggleEnabled(rule)}
                            disabled={busy === `rule-${rule.id}`}
                          >
                            {rule.isEnabled
                              ? t('schedule:ruleList.pause')
                              : t('schedule:ruleList.resume')}
                          </button>
                          {/* Unconditional, unlike a profile's: nothing
                              references a rule, so there is never a reason to
                              refuse. */}
                          <button
                            type="button"
                            className="btn btn-danger btn-sm"
                            onClick={() => handleRuleDelete(rule)}
                            disabled={busy === `rule-${rule.id}`}
                          >
                            {t('common:actions.delete')}
                          </button>
                        </div>
                      </div>
                    </div>
                  )}
                </div>
              ))}
            </div>
          )}

          {editingRuleId === 'new' ? (
            <div className="schedule-card">
              <ScheduleRuleEditor
                key="new-rule"
                profiles={schedule.profiles}
                rule={null}
                isSaving={busy === 'rule'}
                onSubmit={(payload) => handleRuleSubmit(null, payload)}
                onCancel={() => setEditingRuleId(null)}
              />
            </div>
          ) : (
            <button
              type="button"
              className="btn btn-secondary btn-sm"
              onClick={() => { setEditingRuleId('new'); setMessage('') }}
              disabled={schedule.profiles.length === 0}
              title={schedule.profiles.length === 0 ? t('schedule:ruleList.needProfile') : undefined}
            >
              {t('schedule:ruleList.add')}
            </button>
          )}
        </div>
    </>
  )
}

// A rule as its local weekdays and clock times — the form it was entered in, so
// a reader recognises the rule they wrote without converting anything.
function describeRule(rule: DeviceScheduleRuleDto): string {
  const local = utcWindowToLocal({
    daysMaskUtc: rule.daysMaskUtc,
    startMinuteUtc: rule.startMinuteUtc,
  })
  const start: string = formatMinuteOfDay(local.startMinuteLocal)
  const end: string = formatMinuteOfDay(
    endMinuteOfDay(local.startMinuteLocal, rule.durationMinutes),
  )
  return `${describeDaysMask(local.daysMaskLocal)} ${start}–${end}`
}

import { useId } from 'react'
import type { TicketSla } from '../../api/types'
import { useNow } from '../../components/useNow'
import {
  BUSINESS_HOURS_NOTE,
  chipContent,
  CLOCK_NAMES,
  clockDetail,
  namedClocks,
  staffLine,
  stateLabel,
  targetLabel,
} from './sla'
import './sla.css'

/**
 * The compact chip on an agent's list row for the ticket's most urgent unmet target: "Breached",
 * "At risk · 1h 20m" or "Due 3h". Colour always comes with words; screen readers hear the full sentence.
 */
export function SlaChip({ sla, now }: { sla: TicketSla | null | undefined; now: Date }) {
  const chip = chipContent(sla, now)
  if (!chip) return null
  return (
    <span className={`sla-chip sla-chip--${chip.tone}`} title={chip.title}>
      <span aria-hidden="true">{chip.text}</span>
      <span className="visually-hidden">{chip.spoken}</span>
    </span>
  )
}

/** Agents: both clocks with their state, due time and time left, ticking every 30 seconds. */
export function SlaPanel({ sla }: { sla: TicketSla | null | undefined }) {
  const id = useId()
  const now = useNow()
  const clocks = namedClocks(sla)
  if (clocks.length === 0) return null
  const businessHours = clocks.some(({ clock }) => clock.usesBusinessHours)

  return (
    <section className="sla-panel" aria-labelledby={`${id}-heading`}>
      <h2 id={`${id}-heading`} className="detail__section-title">
        Service targets
      </h2>
      <dl className="sla-panel__clocks">
        {clocks.map(({ kind, clock }) => {
          const target = targetLabel(clock)
          return (
            <div key={kind} className="sla-clock">
              <dt className="sla-clock__name">{CLOCK_NAMES[kind]}</dt>
              <dd className="sla-clock__body">
                <span className={`sla-state sla-state--${clock.state.toLowerCase()}`}>{stateLabel(clock)}</span>
                <span className="sla-clock__detail">{clockDetail(clock, now)}</span>
                {target && <span className="muted small">{target}</span>}
              </dd>
            </div>
          )
        })}
      </dl>
      {businessHours && <p className="muted small">{BUSINESS_HOURS_NOTE}</p>}
    </section>
  )
}

/** Staff: one friendly line about when the ticket should be fixed (no talk of breaches). */
export function StaffSlaLine({ sla }: { sla: TicketSla | null | undefined }) {
  const now = useNow()
  const line = staffLine(sla?.resolution, now)
  if (!line) return null
  return (
    <p className="sla-line">
      <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" aria-hidden="true">
        <circle cx="12" cy="12" r="9" />
        <path d="M12 7v5l3 2" />
      </svg>
      <span>{line}</span>
    </p>
  )
}

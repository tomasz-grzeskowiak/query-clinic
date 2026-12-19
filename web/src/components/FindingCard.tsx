import { changedLines } from '../lib/edits.ts'
import type { Fix } from '../lib/engine-types.ts'
import { measuredLine } from '../lib/measured.ts'
import { shareText, urgency, type Problem } from '../lib/groups.ts'

interface Props {
  problem: Problem
  sql: string
  active: number | undefined
  onShow: (index: number) => void
  onFix: (fix: Fix) => void
}

export function FindingCard({ problem, sql, active, onShow, onFix }: Props) {
  const { rule, severity, places } = problem
  const texts = shareText(places)
  const measured = measuredLine(rule.id)
  // Advice that is the same everywhere is said once, after the places.
  const shared =
    texts.length > 1 && new Set(places.map((p) => p.finding.advice ?? rule.advice)).size === 1
  return (
    <article
      className={`finding ${severity}`}
      id={`finding-${rule.id}`}
      aria-labelledby={`title-${rule.id}`}
    >
      <header>
        <p className="urgency">{urgency[severity]}</p>
        <h3 id={`title-${rule.id}`} tabIndex={-1}>
          {rule.title}
        </h3>
      </header>

      <div className="places">
        {texts.map((same) => {
          const { finding } = same[0]
          return (
            <div className="place" key={same[0].index}>
              <p>
                {same.map((place) => (
                  <button
                    type="button"
                    className="line"
                    key={place.index}
                    aria-pressed={active === place.index}
                    onClick={() => onShow(place.index)}
                  >
                    Line {place.finding.line}
                  </button>
                ))}
                {finding.message}
              </p>
              {!shared && <p>{finding.advice ?? rule.advice}</p>}
              {finding.dependsOn && <p className="depends">It depends on {finding.dependsOn}.</p>}
              {finding.fix && <ReadyFix sql={sql} fix={finding.fix} onFix={onFix} />}
            </div>
          )
        })}
      </div>

      {shared && <p>{places[0].finding.advice ?? rule.advice}</p>}
      <details>
        <summary>Why it matters</summary>
        <p>{rule.why}</p>
        {measured && <p>{measured}</p>}
        <p>
          <a href={rule.docs} target="_blank" rel="noreferrer">
            Read more at Microsoft Learn
          </a>
        </p>
      </details>
    </article>
  )
}

function ReadyFix({ sql, fix, onFix }: { sql: string; fix: Fix; onFix: (fix: Fix) => void }) {
  const { before, after } = changedLines(sql, fix.edits)
  return (
    <div className="fix">
      <pre className="diff">
        {before.map((line, i) => (
          <span className="out" key={`out-${i}`}>
            <span className="visually-hidden">Before: </span>
            {line || ' '}
          </span>
        ))}
        {after.map((line, i) => (
          <span className="in" key={`in-${i}`}>
            <span className="visually-hidden">After: </span>
            {line || ' '}
          </span>
        ))}
      </pre>
      {fix.note && <p className="note">{fix.note}</p>}
      <button type="button" className="button" onClick={() => onFix(fix)}>
        {fix.label}
      </button>
    </div>
  )
}

import type { CSSProperties } from 'react'
import { isSafe } from '../lib/edits.ts'
import type { Diagnosis, Fix, RuleInfo } from '../lib/engine-types.ts'
import { groupByRule } from '../lib/groups.ts'
import { EyeChart } from './EyeChart.tsx'
import { FindingCard } from './FindingCard.tsx'

interface Props {
  sql: string
  diagnosis: Diagnosis
  rules: Map<string, RuleInfo>
  active: number | undefined
  onShow: (index: number) => void
  onShowPosition: (position: number) => void
  onFix: (fix: Fix) => void
  onFixAll: () => void
}

/** What the rules say about the query: the score, then every problem. */
export function Report(props: Props) {
  const { sql, diagnosis, rules } = props
  if (sql.trim() === '') {
    return (
      <>
        <EyeChart />
        <p>Paste a query, or pick a sample to see how it works.</p>
      </>
    )
  }

  const error = diagnosis.errors[0]
  if (error) {
    return (
      <div className="notice" role="status">
        <h3>SQL Server would not understand this yet</h3>
        <p>
          <button type="button" className="line" onClick={() => props.onShowPosition(error.start)}>
            Line {error.line}
          </button>{' '}
          {error.message}
        </p>
        {diagnosis.dialectHint && <p>{diagnosis.dialectHint}</p>}
        <p className="depends">The checks run as soon as the query can be read.</p>
      </div>
    )
  }

  const problems = groupByRule(diagnosis.findings, rules)
  const passed = rules.size - problems.length
  const safe = diagnosis.findings.filter(isSafe).length
  return (
    <>
      <div className="score" role="status">
        <p className="acuity" aria-hidden="true">
          {passed}/{rules.size}
        </p>
        <div>
          <p className="summary">
            {problems.length === 0
              ? 'Nothing found. This query looks healthy.'
              : `${problems.length} ${problems.length === 1 ? 'problem' : 'problems'} to look at`}
          </p>
          <p className="detail">
            {passed} of {rules.size} checks passed
          </p>
        </div>
      </div>
      <div
        className="bars"
        style={{ '--passed': `${(100 * passed) / rules.size}%` } as CSSProperties}
      />
      {safe > 1 && (
        <div className="fix-all">
          <p>{safe} of the fixes are safe to use together.</p>
          <button type="button" className="button primary" onClick={props.onFixAll}>
            {safe === 2 ? 'Use both' : `Use all ${safe}`}
          </button>
        </div>
      )}
      {problems.length === 0 && (
        <p className="healthy">
          That does not prove it is fast. The checks cannot see your indexes or how much data there
          is.
        </p>
      )}
      {problems.map((problem) => (
        <FindingCard
          key={problem.rule.id}
          problem={problem}
          sql={sql}
          active={props.active}
          onShow={props.onShow}
          onFix={props.onFix}
        />
      ))}
    </>
  )
}

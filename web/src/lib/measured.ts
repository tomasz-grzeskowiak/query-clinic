import data from './measurements.json' with { type: 'json' }

// Written by engine/QueryClinic.Measure, which runs each query on a real SQL Server before and after the fix.
export interface Side {
  sql: string
  rows: number
  pages: number
  cpu: number
  ms: number
}

export interface Measurement {
  rule: string
  /** True when the fix is the ready-made one, false when the advice was followed by hand. */
  ownFix: boolean
  /** True for slow queries: the rows have to stay the same. */
  sameRows: boolean
  setting?: string
  before: Side
  after: Side
}

export const measurements: { server: string; orders: number; runs: number; cases: Measurement[] } =
  data

export const count = (n: number) => n.toLocaleString('en-US')

export const time = (ms: number) =>
  ms >= 1000 ? `${(ms / 1000).toFixed(1)} s` : `${ms < 10 ? ms.toFixed(1) : Math.round(ms)} ms`

const times = (ratio: number) =>
  ratio >= 10 ? Math.round(ratio) : Number(ratio.toFixed(1).replace('.0', ''))

/** The gain in words: in pages or in time, whichever says more. Small differences are noise. */
export function gain({ before, after }: Measurement): string | undefined {
  const pages = before.pages / after.pages
  const speed = before.ms / after.ms
  if (Math.max(pages, speed) < 1.5) return undefined
  return pages > speed ? `${times(pages)}× fewer pages` : `${times(speed)}× faster`
}

/** One sentence about what was measured for a rule. */
export function measuredLine(rule: string): string | undefined {
  const m = measurements.cases.find((c) => c.rule === rule)
  if (!m) return undefined
  if (!m.sameRows) {
    return `In a test shop this returned ${count(m.before.rows)} rows, and ${count(m.after.rows)} after the fix.`
  }
  const setting = m.setting ? ` (${m.setting})` : ''
  return gain(m) === undefined
    ? 'In a test shop the fix made no difference to the speed.'
    : `In a test shop${setting} the fix went from ${count(m.before.pages)} to ${count(m.after.pages)} pages read, and from ${time(m.before.ms)} to ${time(m.after.ms)}.`
}

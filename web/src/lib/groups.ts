import type { Finding, Group, RuleInfo, Severity } from './engine-types.ts'

export const severities: Severity[] = ['Critical', 'High', 'Medium', 'Low']

export const urgency: Record<Severity, string> = {
  Critical: 'Fix now',
  High: 'Fix soon',
  Medium: 'Worth fixing',
  Low: 'Tidy up',
}

export const groups: { id: Group; title: string }[] = [
  { id: 'Danger', title: 'Dangerous' },
  { id: 'WrongResult', title: 'Wrong results' },
  { id: 'Slow', title: 'Slow' },
  { id: 'Readability', title: 'Hard to read' },
]

export interface Problem {
  rule: RuleInfo
  severity: Severity
  /** Index in the list of findings, together with the finding. */
  places: { index: number; finding: Finding }[]
}

/** Places with the same explanation and no fix of their own share one line of text. */
export function shareText(places: Problem['places']): Problem['places'][] {
  const shared = new Map<string, Problem['places']>()
  for (const place of places) {
    const { message, advice, dependsOn, fix } = place.finding
    const key = fix ? `fix ${place.index}` : JSON.stringify([message, advice, dependsOn])
    shared.set(key, [...(shared.get(key) ?? []), place])
  }
  return [...shared.values()]
}

/** One problem for each rule, with every place it was found in. The most urgent comes first. */
export function groupByRule(findings: Finding[], rules: Map<string, RuleInfo>): Problem[] {
  const problems = new Map<string, Problem>()
  findings.forEach((finding, index) => {
    const rule = rules.get(finding.rule)!
    const problem = problems.get(rule.id) ?? { rule, severity: finding.severity, places: [] }
    problem.places.push({ index, finding })
    if (severities.indexOf(finding.severity) < severities.indexOf(problem.severity)) {
      problem.severity = finding.severity
    }
    problems.set(rule.id, problem)
  })
  return [...problems.values()].sort(
    (a, b) => severities.indexOf(a.severity) - severities.indexOf(b.severity),
  )
}

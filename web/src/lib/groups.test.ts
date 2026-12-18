import { expect, it } from 'vitest'
import type { Finding, RuleInfo, Severity } from './engine-types.ts'
import { groupByRule, shareText } from './groups.ts'

const rules = new Map(['a', 'b'].map((id) => [id, { id } as RuleInfo]))
const finding = (rule: string, severity: Severity, message = '', fix = false) =>
  ({ rule, severity, message, fix: fix ? { label: '', edits: [] } : undefined }) as Finding

it('puts the most urgent problem first and keeps the place in the list', () => {
  const problems = groupByRule(
    [finding('a', 'Low'), finding('b', 'High'), finding('a', 'Medium')],
    rules,
  )
  expect(problems.map((p) => [p.rule.id, p.severity])).toEqual([
    ['b', 'High'],
    ['a', 'Medium'],
  ])
  expect(problems[1].places.map((p) => p.index)).toEqual([0, 2])
})

it('joins places that say the same, but not the ones with a fix', () => {
  const [problem] = groupByRule(
    [
      finding('a', 'Low', 'same'),
      finding('a', 'Low', 'same'),
      finding('a', 'Low', 'other'),
      finding('a', 'Low', 'fix', true),
      finding('a', 'Low', 'fix', true),
    ],
    rules,
  )
  expect(shareText(problem.places).map((p) => p.length)).toEqual([2, 1, 1, 1])
})

import { describe, expect, it } from 'vitest'
import type { Finding, RuleInfo } from './engine-types.ts'
import { chatPrompt, sqlFrom } from './prompt.ts'

const rule = {
  id: 'equals-null',
  title: 'Comparison with NULL',
  advice: 'Use IS NULL.',
} as RuleInfo
const sql = 'SELECT A FROM dbo.T WHERE B = NULL;'
const found: Finding = {
  rule: 'equals-null',
  severity: 'High',
  start: sql.indexOf('B ='),
  length: 8,
  line: 1,
  column: 27,
  message: 'This is never true.',
}

describe('chatPrompt', () => {
  it('holds the query, the place, the reason and the advice', () => {
    const prompt = chatPrompt(sql, [found], new Map([[rule.id, rule]]))
    expect(prompt).toContain(sql)
    expect(prompt).toContain('1. Comparison with NULL, line 1: B = NULL')
    expect(prompt).toContain('This is never true.')
    expect(prompt).toContain('Suggested: Use IS NULL.')
  })

  it('says so when nothing was found', () => {
    expect(chatPrompt(sql, [], new Map())).toContain('found no known problems')
  })
})

describe('sqlFrom', () => {
  it('takes the longest code block out of a chat answer', () => {
    const answer =
      'Change `B`:\n```sql\nB IS NULL\n```\nThe whole query:\n```tsql\nSELECT A\nFROM dbo.T;\n```\nDone.'
    expect(sqlFrom(answer)).toBe('SELECT A\nFROM dbo.T;')
  })

  it('takes everything when there is no code block', () => {
    expect(sqlFrom('  SELECT 1;\n')).toBe('SELECT 1;')
  })
})

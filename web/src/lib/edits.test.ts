import { describe, expect, it } from 'vitest'
import { applyEdits, applySafeFixes, changedLines } from './edits.ts'
import type { Diagnosis, Engine, Finding } from './engine-types.ts'

const finding = (start: number, text: string, note?: string): Finding => ({
  rule: 'r',
  severity: 'Low',
  start,
  length: 1,
  line: 1,
  column: 1,
  message: '',
  fix: { label: '', edits: [{ start, length: 1, text }], note },
})

/** Finds every x and wants to turn it into y. */
const engine = (note?: string) =>
  ({
    diagnose: (sql: string): Diagnosis => ({
      findings: [...sql.matchAll(/x/g)].map((m) => finding(m.index, 'y', note)),
      errors: [],
      statements: 1,
      tables: [],
    }),
  }) as unknown as Engine

describe('applyEdits', () => {
  it('keeps positions right when the text gets longer or shorter', () => {
    const edits = [
      { start: 0, length: 1, text: 'first' },
      { start: 4, length: 3, text: '' },
      { start: 9, length: 0, text: '!' },
    ]
    expect(applyEdits('a b cde f', edits)).toBe('first b  f!')
  })
})

describe('applySafeFixes', () => {
  it('uses all fixes', () => {
    expect(applySafeFixes(engine(), 'axbxc')).toBe('aybyc')
  })

  it('leaves fixes that come with a remark', () => {
    expect(applySafeFixes(engine('Only if the column is a date.'), 'axb')).toBe('axb')
  })

  it('stops when a fix does not help', () => {
    const stubborn = {
      diagnose: () => ({ findings: [finding(0, 'x')], errors: [], statements: 1, tables: [] }),
    } as unknown as Engine
    expect(applySafeFixes(stubborn, 'x')).toBe('x')
  })
})

describe('changedLines', () => {
  it('shows only the lines that change, without their common indent', () => {
    const sql = 'SELECT 1\n  WHERE a = NULL\n    AND b = 1\nGO'
    const start = sql.indexOf('= NULL')
    expect(changedLines(sql, [{ start, length: 6, text: 'IS NULL' }])).toEqual({
      before: ['WHERE a = NULL'],
      after: ['WHERE a IS NULL'],
    })
  })
})

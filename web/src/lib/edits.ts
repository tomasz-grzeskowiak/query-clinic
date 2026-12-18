import type { Edit, Engine, Finding } from './engine-types.ts'

/** Applies edits from the end of the text to the start, so that earlier positions stay valid. */
export function applyEdits(sql: string, edits: Edit[]): string {
  return [...edits]
    .sort((a, b) => b.start - a.start)
    .reduce((text, e) => text.slice(0, e.start) + e.text + text.slice(e.start + e.length), sql)
}

/** A fix that is right whatever the tables look like. The others are left for the reader to decide. */
export const isSafe = (f: Finding) => f.fix !== undefined && f.fix.note === undefined

/**
 * Uses every safe fix, one at a time, because two fixes can touch the same place.
 * A fix that doesn't make the list of findings shorter is skipped.
 */
export function applySafeFixes(engine: Engine, sql: string): string {
  let current = engine.diagnose(sql).findings
  for (let i = 0; i < current.length;) {
    const fix = isSafe(current[i]) && current[i].fix
    const next = fix && applyEdits(sql, fix.edits)
    const after = next && engine.diagnose(next)
    if (after && after.errors.length === 0 && after.findings.length < current.length) {
      sql = next
      current = after.findings
      i = 0
    } else {
      i++
    }
  }
  return sql
}

/** The lines a fix changes, before and after. */
export function changedLines(sql: string, edits: Edit[]): { before: string[]; after: string[] } {
  const before = sql.split('\n')
  const after = applyEdits(sql, edits).split('\n')
  while (before.length && after.length && before[0] === after[0]) {
    before.shift()
    after.shift()
  }
  while (before.length && after.length && before.at(-1) === after.at(-1)) {
    before.pop()
    after.pop()
  }
  return { before: outdent(before), after: outdent(after) }
}

function outdent(lines: string[]): string[] {
  const indents = lines.filter((l) => l.trim()).map((l) => l.length - l.trimStart().length)
  const common = indents.length ? Math.min(...indents) : 0
  return lines.map((l) => l.slice(common))
}

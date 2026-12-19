import { expect, it } from 'vitest'
import results from '../../../trial/results.json' with { type: 'json' }
import { model } from './ai-protocol.ts'
import { trial } from './trial.ts'

it('shows the score that the verdicts add up to', () => {
  for (const length of ['short', 'longer'] as const) {
    const answers = results.describe.filter((a) => a.model === model.name && a.length === length)
    expect(trial[length]).toEqual({
      right: answers.filter((a) => a.right).length,
      of: answers.length,
    })
  }
})

it('gives a reason for every wrong answer', () => {
  for (const a of [...results.describe, ...results.rewrite]) expect(!a.right).toBe('problem' in a)
})

import type { describeMessages } from './prompt.ts'

export const model = {
  id: 'Qwen2.5-Coder-1.5B-Instruct-q4f16_1-MLC',
  name: 'Qwen2.5-Coder 1.5B',
  size: '840 MB',
}

export type Request =
  | { type: 'load' }
  | { type: 'describe'; messages: ReturnType<typeof describeMessages> }
  | { type: 'stop' }
  | { type: 'remove' }

export type Reply =
  | { type: 'progress'; share: number }
  | { type: 'ready' }
  | { type: 'text'; text: string }
  | { type: 'done' }
  | { type: 'removed' }
  | { type: 'error'; message: string }

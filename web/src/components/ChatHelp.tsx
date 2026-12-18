import { useId, useMemo, useState } from 'react'
import type { Comparison, Engine, RuleInfo } from '../lib/engine-types.ts'
import { chatPrompt, sqlFrom } from '../lib/prompt.ts'

interface Props {
  engine: Engine
  rules: Map<string, RuleInfo>
  sql: string
  readable: boolean
  onUse: (sql: string) => void
}

/** A ready prompt for any AI chat, and a check of the query that comes back. */
export function ChatHelp({ engine, rules, sql, readable, onUse }: Props) {
  const [hide, setHide] = useState(false)
  const [copied, setCopied] = useState<string>()
  const [answer, setAnswer] = useState('')
  const answerId = useId()

  const shared = useMemo(
    () => (hide && readable ? engine.hideValues(sql) : sql),
    [engine, hide, readable, sql],
  )
  const prompt = useMemo(
    () => chatPrompt(shared, engine.diagnose(shared).findings, rules),
    [engine, rules, shared],
  )
  const rewritten = sqlFrom(answer)
  const check = useMemo(
    () => (readable && rewritten ? engine.compare(shared, rewritten) : undefined),
    [engine, readable, rewritten, shared],
  )

  async function copy() {
    try {
      await navigator.clipboard.writeText(prompt)
      setCopied(prompt)
    } catch {
      setCopied(undefined)
      document.getElementById('prompt-text')?.focus()
    }
  }

  return (
    <section className="sheet opinion" aria-labelledby="chat-help">
      <h3 id="chat-help">Ask the AI chat you already use</h3>
      <p>
        The prompt holds your query, everything found above and clear rules for the answer. Paste
        the answer below to check it.
      </p>
      <label className="check">
        <input type="checkbox" checked={hide} onChange={(e) => setHide(e.target.checked)} />
        Hide values and comments
      </label>
      <details open={hide}>
        <summary>See exactly what will be copied</summary>
        <pre className="preview" id="prompt-text" tabIndex={0}>
          {prompt}
        </pre>
      </details>
      <div className="row">
        <button type="button" className="button" disabled={!readable} onClick={copy}>
          Copy the prompt
        </button>
        <span role="status">{copied === prompt && 'Copied'}</span>
      </div>

      <label htmlFor={answerId}>The answer, or just the new query</label>
      <textarea
        id={answerId}
        value={answer}
        spellCheck={false}
        onChange={(e) => setAnswer(e.target.value)}
      />
      {check && <Check check={check} rules={rules} />}
      {check?.parses && hide && (
        <p className="depends">
          The answer uses the made-up values. Put your own back before you use it.
        </p>
      )}
      {check?.parses && !hide && (
        <div className="row">
          <button type="button" className="button" onClick={() => onUse(rewritten)}>
            Put it in the editor
          </button>
        </div>
      )}
    </section>
  )
}

function Check({ check, rules }: { check: Comparison; rules: Map<string, RuleInfo> }) {
  const titles = (ids: string[]) => ids.map((id) => rules.get(id)?.title ?? id).join('; ')
  if (!check.parses) {
    return (
      <div role="status" className="check-result">
        <p>SQL Server would not run this.</p>
        <p>{check.error}</p>
      </div>
    )
  }

  const lines: [ok: boolean, text: string][] = [
    check.sameKind && check.sameOutput
      ? [true, 'Returns the same columns.']
      : [false, 'Does not return the same columns.'],
    check.missingTables.length + check.addedTables.length === 0
      ? [true, 'Uses the same tables.']
      : [false, difference('table', check.missingTables, check.addedTables)],
  ]
  if (check.addedColumns.length > 0) {
    lines.push([false, `Uses columns you did not have: ${check.addedColumns.join(', ')}.`])
  }
  lines.push(
    check.lostFilters.length + check.lostValues.length + check.missingVariables.length === 0
      ? [true, 'Keeps every filter and value.']
      : [false, `Lost on the way: ${lost(check)}.`],
  )
  if (!check.sameOrder) lines.push([false, 'Sorts the rows differently.'])
  if (check.resolved.length > 0) lines.push([true, `Solved: ${titles(check.resolved)}.`])
  if (check.remaining.length > 0) lines.push([false, `Still there: ${titles(check.remaining)}.`])
  if (check.introduced.length > 0) lines.push([false, `New problem: ${titles(check.introduced)}.`])

  return (
    <div role="status" className="check-result">
      <ul className="checks">
        {lines.map(([ok, text]) => (
          <li key={text} className={ok ? 'ok' : 'look'}>
            <span>
              <span className="visually-hidden">{ok ? 'Fine: ' : 'Look at this: '}</span>
              {text}
            </span>
          </li>
        ))}
      </ul>
      <p className="depends">
        This compares the text only. Run both versions and compare the rows before you trust the new
        one.
      </p>
    </div>
  )
}

const difference = (what: string, missing: string[], added: string[]) =>
  [
    missing.length > 0 && `No longer uses the ${what} ${missing.join(', ')}.`,
    added.length > 0 && `Uses a ${what} you did not have: ${added.join(', ')}.`,
  ]
    .filter(Boolean)
    .join(' ')

const lost = (c: Comparison) =>
  [
    ...c.lostFilters.map((f) => `the filter on ${f}`),
    ...c.lostValues.map((v) => `the value ${v}`),
    ...c.missingVariables,
  ].join(', ')

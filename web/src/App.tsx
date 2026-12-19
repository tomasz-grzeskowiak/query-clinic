import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { Catalog } from './components/Catalog.tsx'
import { ChatHelp } from './components/ChatHelp.tsx'
import { Editor, type EditorHandle, type Mark } from './components/Editor.tsx'
import { Measured } from './components/Measured.tsx'
import { PlainWords } from './components/PlainWords.tsx'
import { Report } from './components/Report.tsx'
import { applyEdits, applySafeFixes } from './lib/edits.ts'
import { loadEngine } from './lib/engine.ts'
import type { Engine, Fix, RuleInfo } from './lib/engine-types.ts'
import { samples } from './lib/samples.ts'

export function App() {
  const [engine, setEngine] = useState<Engine>()
  const [failed, setFailed] = useState(false)

  useEffect(() => {
    loadEngine().then(setEngine, () => setFailed(true))
  }, [])

  return (
    <div className="page">
      <header className="masthead">
        <p className="wordmark">QUERY CLINIC</p>
        <nav aria-label="Page">
          <a href="#measured">Measured</a>
          <a href="#checks">The checks</a>
          <a href="#about">How it works</a>
          <a href="https://github.com/tomasz-grzeskowiak/query-clinic">Source code</a>
        </nav>
      </header>
      <main>
        <div className="intro">
          <h1>Paste a T-SQL query and see what is wrong with it</h1>
          <p>
            20 checks for SQL Server, from a forgotten WHERE to filters that cannot use an index.
            Every problem comes with the reason and a way to fix it.
          </p>
        </div>
        {engine ? (
          <Clinic engine={engine} />
        ) : (
          <div className="sheet notice" role={failed ? 'alert' : 'status'}>
            {failed ? (
              <>
                <h2>The checks could not be loaded</h2>
                <p>Reload the page to try again. The browser has to support WebAssembly.</p>
              </>
            ) : (
              <p>Getting the checks ready…</p>
            )}
          </div>
        )}
        <About />
      </main>
      <footer className="footer">
        <p>
          Made by <a href="https://tomasz-grzeskowiak.github.io">Tomasz Grześkowiak</a>. Not
          connected with Microsoft.
        </p>
      </footer>
    </div>
  )
}

function Clinic({ engine }: { engine: Engine }) {
  const editor = useRef<EditorHandle>(null)
  const exam = useRef<HTMLDivElement>(null)
  const [text, setText] = useState(samples[0].sql)
  const [sql, setSql] = useState(text) // the text that the diagnosis belongs to
  const [active, setActive] = useState<number>()

  const catalog = useMemo(() => engine.catalog(), [engine])
  const rules = useMemo(() => new Map<string, RuleInfo>(catalog.map((r) => [r.id, r])), [catalog])
  const diagnosis = useMemo(() => engine.diagnose(sql), [engine, sql])
  const readable = diagnosis.errors.length === 0 && sql.trim() !== ''

  // A short pause, so that half-typed words are not reported as mistakes.
  useEffect(() => {
    if (text === sql) return
    const timer = setTimeout(() => {
      setSql(text)
      setActive(undefined)
    }, 300)
    return () => clearTimeout(timer)
  }, [text, sql])

  const marks = useMemo<Mark[]>(
    () => [
      ...diagnosis.findings.map((f, i) => ({
        start: f.start,
        length: f.length,
        className: `found ${f.severity}${i === active ? ' active' : ''}`,
        finding: i,
      })),
      ...diagnosis.errors.map((e) => ({
        start: Math.min(e.start, Math.max(0, sql.length - 1)),
        length: /^\w+/.exec(sql.slice(e.start))?.[0].length ?? 1,
        className: 'syntax-error',
      })),
    ],
    [diagnosis, active, sql],
  )

  /** Changes the query at once, without the pause for typing. */
  const replace = useCallback((next: string) => {
    editor.current!.setText(next)
    setText(next)
    setSql(next)
    setActive(undefined)
  }, [])

  const open = useCallback(
    (next: string) => {
      replace(next)
      exam.current!.scrollIntoView({ block: 'start' })
    },
    [replace],
  )

  function pick(index: number) {
    setActive(index)
    const card = document.getElementById(`finding-${diagnosis.findings[index].rule}`)
    card?.scrollIntoView({ block: 'nearest' })
  }

  return (
    <>
      <div className="exam" ref={exam}>
        <section className="sheet query" aria-labelledby="query-title">
          <div className="sheet-bar">
            <h2 id="query-title">Your query</h2>
            <div className="tools">
              <label className="sample">
                Sample
                <select
                  value={samples.findIndex((s) => s.sql === text)}
                  onChange={(e) => replace(samples[Number(e.target.value)].sql)}
                >
                  <option value={-1} disabled>
                    Choose one
                  </option>
                  {samples.map((sample, i) => (
                    <option key={sample.name} value={i}>
                      {sample.name}
                    </option>
                  ))}
                </select>
              </label>
              <button type="button" className="button quiet" onClick={() => replace('')}>
                Clear
              </button>
            </div>
          </div>
          <Editor ref={editor} initial={text} marks={marks} onChange={setText} onPick={pick} />
        </section>

        <section className="sheet report" aria-labelledby="report-title">
          <h2 id="report-title" className="visually-hidden">
            Diagnosis
          </h2>
          <Report
            sql={sql}
            diagnosis={diagnosis}
            rules={rules}
            active={active}
            onShow={(index) => {
              setActive(index)
              editor.current!.show(diagnosis.findings[index].start)
            }}
            onShowPosition={(position) => editor.current!.show(position)}
            onFix={(fix: Fix) => {
              // The fix belongs to the examined text. After another change it waits for the new result.
              if (text === sql) replace(applyEdits(sql, fix.edits))
            }}
            onFixAll={() => replace(applySafeFixes(engine, sql))}
          />
        </section>
      </div>

      <section className="block" aria-labelledby="opinion-title">
        <h2 id="opinion-title">A second opinion</h2>
        <p className="lead">
          The checks know patterns, not your intentions. Two ways to bring in AI, both optional.
        </p>
        <div className="opinions">
          <PlainWords sql={sql} readable={readable} />
          <ChatHelp engine={engine} rules={rules} sql={sql} readable={readable} onUse={open} />
        </div>
      </section>

      <Measured rules={rules} />
      <Catalog rules={catalog} onTry={open} />
    </>
  )
}

function About() {
  return (
    <section className="block" id="about" aria-labelledby="about-title">
      <h2 id="about-title">How it works</h2>
      <dl className="facts">
        <div>
          <dt>Your query stays in this browser</dt>
          <dd>
            The checks run on your own computer. The page has no server, sends your query nowhere
            and forgets it when you close the tab.
          </dd>
        </div>
        <div>
          <dt>It reads T-SQL the way SQL Server tools do</dt>
          <dd>
            The text is parsed with ScriptDom, Microsoft’s own T-SQL parser, so brackets, hints and
            procedures are understood rather than guessed.
          </dd>
        </div>
        <div>
          <dt>It cannot see your database</dt>
          <dd>
            Indexes, row counts and data types decide how much a problem matters. Where the answer
            depends on them, the page says so. Paste the CREATE TABLE above your query and it will
            use what it finds there.
          </dd>
        </div>
      </dl>
    </section>
  )
}

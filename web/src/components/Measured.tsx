import type { RuleInfo } from '../lib/engine-types.ts'
import { count, gain, measurements, time, type Measurement } from '../lib/measured.ts'

/** What the fixes did on a real SQL Server, including the ones that did nothing. */
export function Measured({ rules }: { rules: Map<string, RuleInfo> }) {
  const slow = measurements.cases.filter((m) => m.sameRows)
  const wrong = measurements.cases.filter((m) => !m.sameRows)
  const name = (m: Measurement) => (
    <th scope="row">
      {rules.get(m.rule)!.title}
      {m.setting && <small>{m.setting}</small>}
    </th>
  )
  return (
    <section className="block" id="measured" aria-labelledby="measured-title">
      <h2 id="measured-title">Does it make a difference?</h2>
      <p className="lead">
        The fixes were tried on {measurements.server} with {count(measurements.orders)} made-up
        orders. Most helped, and some did nothing. Your numbers depend on your data, indexes and
        hardware.
      </p>
      <div className="measured">
        <div className="sheet" role="region" aria-labelledby="measured-slow" tabIndex={0}>
          <table>
            <caption id="measured-slow">Slow queries: same rows, less work</caption>
            <thead>
              <tr>
                <th scope="col">Problem</th>
                <th scope="col">Gain</th>
                <th scope="col">Pages read</th>
                <th scope="col">Time</th>
              </tr>
            </thead>
            <tbody>
              {slow.map((m) => (
                <tr key={m.rule + m.setting}>
                  {name(m)}
                  <td className={gain(m) ? 'gain' : 'no-gain'}>{gain(m) ?? 'None'}</td>
                  <td>
                    <Change before={count(m.before.pages)} after={count(m.after.pages)} />
                  </td>
                  <td>
                    <Change before={time(m.before.ms)} after={time(m.after.ms)} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <div className="sheet" role="region" aria-labelledby="measured-wrong" tabIndex={0}>
          <table>
            <caption id="measured-wrong">Wrong results: no error, just other rows</caption>
            <thead>
              <tr>
                <th scope="col">Problem</th>
                <th scope="col">Rows returned</th>
              </tr>
            </thead>
            <tbody>
              {wrong.map((m) => (
                <tr key={m.rule}>
                  {name(m)}
                  <td>
                    <Change before={count(m.before.rows)} after={count(m.after.rows)} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>
      <p className="lead">
        Middle value of {measurements.runs} runs with the data in memory. The queries and the
        program that measures them are in the{' '}
        <a href="https://github.com/tomasz-grzeskowiak/query-clinic#does-it-make-a-difference">
          source code
        </a>
        .
      </p>
    </section>
  )
}

function Change({ before, after }: { before: string; after: string }) {
  return (
    <>
      <span className="visually-hidden">Before: </span>
      <span className="was">{before}</span>
      <span aria-hidden="true"> → </span>
      <span className="visually-hidden">, after: </span>
      <span className="now">{after}</span>
    </>
  )
}

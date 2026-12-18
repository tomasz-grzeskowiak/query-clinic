import type { RuleInfo } from '../lib/engine-types.ts'
import { groups, urgency } from '../lib/groups.ts'

export function Catalog({ rules, onTry }: { rules: RuleInfo[]; onTry: (sql: string) => void }) {
  return (
    <section className="block" id="checks" aria-labelledby="checks-title">
      <h2 id="checks-title">The {rules.length} checks</h2>
      <p className="lead">
        Each one has an example that it catches and one that it leaves alone. Both are also its
        automatic tests.
      </p>
      <div className="catalog">
        {groups.map((group) => (
          <div key={group.id}>
            <h3>{group.title}</h3>
            {rules
              .filter((rule) => rule.group === group.id)
              .map((rule) => (
                <details key={rule.id}>
                  <summary>{rule.title}</summary>
                  <div className="rule">
                    <p>{rule.why}</p>
                    <p>{rule.advice}</p>
                    <div className="examples">
                      <figure>
                        <figcaption>{urgency[rule.severity]}</figcaption>
                        <pre tabIndex={0}>{rule.bad}</pre>
                      </figure>
                      <figure>
                        <figcaption>Better</figcaption>
                        <pre tabIndex={0}>{rule.good}</pre>
                      </figure>
                    </div>
                    <div className="row">
                      <button type="button" className="button" onClick={() => onTry(rule.bad)}>
                        Try it in the editor
                      </button>
                      <a href={rule.docs} target="_blank" rel="noreferrer">
                        Read more at Microsoft Learn
                      </a>
                    </div>
                  </div>
                </details>
              ))}
          </div>
        ))}
      </div>
    </section>
  )
}

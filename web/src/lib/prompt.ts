import type { Finding, RuleInfo } from './engine-types.ts'

const snippet = (sql: string, f: Finding) => {
  const code = sql.slice(f.start, f.start + f.length).replace(/\s+/g, ' ')
  return code.length > 120 ? code.slice(0, 117) + '...' : code
}

/** The prompt to paste into any chat: the query, what the rules found, and what a good answer looks like. */
export function chatPrompt(sql: string, findings: Finding[], rules: Map<string, RuleInfo>): string {
  const list = findings.map((f, i) => {
    const rule = rules.get(f.rule)
    return [
      `${i + 1}. ${rule?.title ?? f.rule}, line ${f.line}: ${snippet(sql, f)}`,
      `   ${f.message}`,
      `   Suggested: ${f.advice ?? rule?.advice ?? ''}`,
      ...(f.dependsOn ? [`   It depends on ${f.dependsOn}.`] : []),
    ].join('\n')
  })

  return `You are an experienced SQL Server developer. Review this T-SQL query.

\`\`\`sql
${sql.trim()}
\`\`\`

${
  list.length > 0
    ? `A rule-based checker found this:\n\n${list.join('\n')}`
    : 'A rule-based checker found no known problems.'
}

Please:
1. Say which of these matter most here and why, in plain words. Add anything important the checker missed.
2. Write the complete improved query in one code block.
3. List what you had to assume about the tables, and which indexes you would consider.

Rules for the new query:
- Keep the same tables, columns, parameters, filters and result columns. Do not invent names.
- It has to return the same rows, except where something above is a wrong result.
- If a fix needs something you cannot see, such as the columns behind SELECT *, leave that part as it is and say so.
`
}

/** Takes the query out of a chat answer: the longest code block, or the whole text when there is none. */
export function sqlFrom(answer: string): string {
  const blocks = [...answer.matchAll(/```[\w-]*[ \t]*\r?\n([\s\S]*?)```/g)].map((m) => m[1].trim())
  return blocks.sort((a, b) => b.length - a.length)[0] ?? answer.trim()
}

/**
 * Asks the small model in the browser to say what the query does.
 *
 * In trials, models of this size got 7 of 10 rewritten queries past the check at best, and about one in
 * five of their explanations of a problem was wrong. So finding, explaining and fixing stays with the
 * rules. Reading a query back in plain words, which the rules cannot do at all, went better: 43 of 50
 * short scripts, though only 2 of 5 longer ones.
 */
export function describeMessages(sql: string) {
  return [
    {
      role: 'system' as const,
      content:
        'You read SQL Server queries and say in plain English what they do, for a colleague who does not read SQL well. Answer in one or two short sentences. Mention the filters. Do not judge the query, do not suggest changes and do not write SQL.',
    },
    {
      role: 'user' as const,
      content:
        'SELECT TOP (5) m.City, COUNT(*) AS Members FROM dbo.Members AS m WHERE m.Points * 2 > 300 AND m.Active = 1 GROUP BY m.City ORDER BY Members DESC;',
    },
    {
      role: 'assistant' as const,
      content:
        'Counts the active members whose points, doubled, are above 300, and returns the five cities with the most of them.',
    },
    { role: 'user' as const, content: sql.trim() },
  ]
}

/** The model reads about 4,000 tokens. Longer scripts would lose their beginning without a warning. */
export const longestForModel = 8000

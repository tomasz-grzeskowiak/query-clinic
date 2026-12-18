// The JSON the C# engine returns. Keep in step with engine/QueryClinic.Rules/Model.cs.

export type Severity = 'Critical' | 'High' | 'Medium' | 'Low'
export type Group = 'Danger' | 'WrongResult' | 'Slow' | 'Readability'

export interface RuleInfo {
  id: string
  title: string
  severity: Severity
  group: Group
  why: string
  advice: string
  docs: string
  bad: string
  good: string
}

export interface Edit {
  start: number
  length: number
  text: string
}

export interface Fix {
  label: string
  edits: Edit[]
  note?: string
}

export interface Finding {
  rule: string
  severity: Severity
  start: number
  length: number
  line: number
  column: number
  message: string
  advice?: string
  dependsOn?: string
  fix?: Fix
}

export interface SyntaxProblem {
  line: number
  column: number
  start: number
  message: string
}

export interface Diagnosis {
  findings: Finding[]
  errors: SyntaxProblem[]
  dialectHint?: string
  statements: number
  tables: string[]
}

export interface Comparison {
  parses: boolean
  error?: string
  sameKind: boolean
  missingTables: string[]
  addedTables: string[]
  missingColumns: string[]
  addedColumns: string[]
  lostFilters: string[]
  lostValues: string[]
  missingVariables: string[]
  sameOutput: boolean
  sameOrder: boolean
  resolved: string[]
  remaining: string[]
  introduced: string[]
  passed: boolean
}

export interface Engine {
  catalog(): RuleInfo[]
  diagnose(sql: string): Diagnosis
  compare(original: string, rewritten: string): Comparison
  hideValues(sql: string): string
}

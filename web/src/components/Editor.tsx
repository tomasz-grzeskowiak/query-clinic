import { useEffect, useImperativeHandle, useRef, type Ref } from 'react'
import { defaultKeymap, history, historyKeymap } from '@codemirror/commands'
import { MSSQL, sql, SQLDialect } from '@codemirror/lang-sql'
import { HighlightStyle, syntaxHighlighting } from '@codemirror/language'
import { EditorState, StateEffect, StateField } from '@codemirror/state'
import {
  Decoration,
  drawSelection,
  EditorView,
  keymap,
  lineNumbers,
  placeholder,
  type DecorationSet,
} from '@codemirror/view'
import { tags } from '@lezer/highlight'

export interface Mark {
  start: number
  length: number
  className: string
  /** Position in the list of findings, so that a click on the text can lead to the explanation. */
  finding?: number
}

export interface EditorHandle {
  /** Replaces the whole text as one step, so that one undo brings the old text back. */
  setText(text: string): void
  /** Puts the cursor at a place in the text and scrolls to it. */
  show(position: number): void
}

const setMarks = StateEffect.define<Mark[]>()

const marksField = StateField.define<DecorationSet>({
  create: () => Decoration.none,
  update(current, transaction) {
    let result = current.map(transaction.changes)
    for (const effect of transaction.effects) {
      if (!effect.is(setMarks)) continue
      const size = transaction.newDoc.length
      result = Decoration.set(
        effect.value
          .filter((m) => m.length > 0 && m.start + m.length <= size)
          .map((m) =>
            Decoration.mark({
              class: m.className,
              attributes: m.finding === undefined ? {} : { 'data-finding': String(m.finding) },
            }).range(m.start, m.start + m.length),
          ),
        true,
      )
    }
    return result
  },
  provide: (field) => EditorView.decorations.from(field),
})

/** LEFT and RIGHT are also functions, but in a query they nearly always belong to a join. */
const dialect = SQLDialect.define({
  ...MSSQL.spec,
  keywords: `${MSSQL.spec.keywords} left right`,
  builtin: MSSQL.spec.builtin?.replace(/\b(left|right)\b/g, ''),
})

const highlight = HighlightStyle.define([
  { tag: tags.keyword, fontWeight: '700' },
  { tag: [tags.string, tags.special(tags.string)], color: 'var(--green)' },
  { tag: tags.number, color: 'var(--blue)' },
  { tag: tags.comment, color: 'var(--ink-soft)', fontStyle: 'italic' },
])

export function Editor({
  ref,
  initial,
  marks,
  onChange,
  onPick,
}: {
  ref: Ref<EditorHandle>
  initial: string
  marks: Mark[]
  onChange: (text: string) => void
  onPick: (finding: number) => void
}) {
  const host = useRef<HTMLDivElement>(null)
  const view = useRef<EditorView>(null)
  const events = useRef({ onChange, onPick })
  const start = useRef(initial)

  useEffect(() => {
    events.current = { onChange, onPick }
  })

  useEffect(() => {
    const editor = new EditorView({
      parent: host.current!,
      state: EditorState.create({
        doc: start.current,
        extensions: [
          lineNumbers(),
          history(),
          drawSelection(),
          sql({ dialect }),
          syntaxHighlighting(highlight),
          marksField,
          placeholder('Paste a T-SQL query here'),
          EditorView.lineWrapping,
          EditorView.contentAttributes.of({
            'aria-label': 'T-SQL query',
            spellcheck: 'false',
            autocorrect: 'off',
            autocapitalize: 'off',
          }),
          // Tab is left alone: it moves to the next control, as everywhere else on the page.
          keymap.of([...defaultKeymap, ...historyKeymap]),
          EditorView.updateListener.of((update) => {
            if (update.docChanged) events.current.onChange(update.state.doc.toString())
          }),
          EditorView.domEventHandlers({
            click(event) {
              const mark = (event.target as Element).closest?.('[data-finding]')
              if (mark) events.current.onPick(Number(mark.getAttribute('data-finding')))
            },
          }),
        ],
      }),
    })
    view.current = editor
    return () => editor.destroy()
  }, [])

  useEffect(() => {
    view.current?.dispatch({ effects: setMarks.of(marks) })
  }, [marks])

  useImperativeHandle(
    ref,
    () => ({
      setText(text) {
        const editor = view.current!
        editor.dispatch({
          changes: { from: 0, to: editor.state.doc.length, insert: text },
          selection: { anchor: 0 },
          scrollIntoView: true,
        })
      },
      show(position) {
        const editor = view.current!
        const anchor = Math.min(position, editor.state.doc.length)
        editor.dispatch({
          selection: { anchor },
          effects: EditorView.scrollIntoView(anchor, { y: 'center' }),
        })
      },
    }),
    [],
  )

  return <div ref={host} className="editor" />
}

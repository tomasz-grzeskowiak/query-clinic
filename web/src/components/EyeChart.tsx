const lines = [
  { text: 'S', size: 5.4 },
  { text: 'EL', size: 3.9 },
  { text: 'ECT', size: 2.9 },
  { text: 'FROM', size: 2.15 },
  { text: 'WHERE', size: 1.6 },
  { text: 'ORDERBY', size: 1.15 },
]

/** An optician's chart made of SQL, shown while there is no query to examine. */
export function EyeChart() {
  return (
    <div className="eye-chart" aria-hidden="true">
      {lines.map(({ text, size }) => (
        <span key={text} style={{ fontSize: `${size}rem` }}>
          {text}
        </span>
      ))}
      <div className="green-line" />
      <div className="red-line" />
    </div>
  )
}

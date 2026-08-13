# Non-Linear Chart Editing: In-Place Reservation Syntax

- **Date:** 2026-08-13
- **Status:** Draft, awaiting review
- **Scope:** MajdataEdit-Neo (Linux fork)

## 1. Motivation

Simai is a sequential format: every segment's time is determined by everything
before it. Leaving a gap ("reserve a bar, chart around it, come back and fill
it") is possible with empty commas, but filling the gap later is painful:

- Deleting the reserved `{1} ,` collapses the text to the right (the space
  disappears as a *unit*; you must recreate it).
- Recreating the space requires manually counting commas at the correct `{N}`
  divisor, which is error-prone in charts that switch divisors frequently.
- There is no way to distinguish "reserved, fill later" silence from
  intentional silence, so gaps get lost in the text.

Goal: a syntax that reserves time as an *identifiable unit*, lets you fill it
later in place (scroll back and type, like moving the playhead in a visual
editor), and compiles down to plain simai. Everything after the reserved
region must never move in the source text.

From the design discussion (Discord, charting-and-creation, 2026-08-13):
freeze notes in place, insert a part into an existing part without shifting,
collab charts where someone leaves space for someone else to fill.

## 2. Goals / Non-Goals

**Goals**

- Reserve time in place with two granularities: whole bars (region syntax)
  and arbitrary segments (semicolon syntax).
- Fill reservations later, in place, with the fill region explicitly bounded.
- Compile ("flatten") to plain, valid simai with no trace of the markers.
- Deterministic remainder generation: underfilled reservations become empty
  comma segments at the largest denomination that fits.
- Editor diagnostics with source positions (red underline for overfill).
- Plain `maidata.txt` output; markers persist only in a session sidecar.

**Non-goals**

- Simulators and other tools do **not** need to understand the syntax. The
  saved chart is always plain simai. (Editor-only consumers, by decision.)
- No visual waveform/timeline marking UI in v1.
- No remote/out-of-place insertion: both syntaxes are positional. Text order
  equals time order; no position remapping.

## 3. Terminology

- **Segment:** one comma-delimited unit in simai. Its beat length is `4/N`
  beats where `{N}` is the divisor in effect (`{1}` = whole bar = 4 beats,
  `{4}` = 1 beat, `{16}` = quarter beat).
- **Bar:** 4 beats. Simai has no meter concept; this is the working
  convention.
- **Reservation (hole):** a region of reserved time at a fixed timeline
  position. A hole is a **queue** of reserved segments: new `{N};`/`;`
  declarations *append* reserved space to its back, and fill content
  *consumes* it from the front, chronologically.
- **Fill:** content written inside a hole. Fill always starts at the hole's
  start (front) and proceeds in text order.
- **Remainder:** the unconsumed tail of the hole when it is closed; it
  compiles to silence at the back.
- **Flatten:** compile marked-up source into plain simai.

## 4. Syntax

Two forms, one concept. They can be used together; neither requires the other.

### 4.1 Region reservation: `<N> ... <>`

```
<N>    ...    <>
```

- `<N>` opens a reservation starting at bar N at the current timeline
  position. N is a positive integer. The region occupies **at least 1 bar**.
- Content until `<>` is the region body: ordinary simai plus (optionally)
  one stacked hole (section 4.2) and periods.
- `<>` closes the region. The timeline resumes after the region.
- Overfill does **not** error: the region simply grows and everything after
  it shifts in time — identical to writing more content at that position
  today.

Example:

```
{16} 1,2,3,4,5,6,7,8,
<2>
{16} 1,2,3,4,
<>
{16} 1,2,3,4,5,6,7,8,
```

flattens to:

```
{16} 1,2,3,4,5,6,7,8,
{16} 1,2,3,4,
{2} ,{4} ,
{16} 1,2,3,4,5,6,7,8,
```

(The `{16} 1,2,3,4,` fill is 1 beat; the 1-bar minimum leaves 3 beats of
remainder, emitted greedy-largest-first as `{2} ,` (2 beats) + `{4} ,`
(1 beat) — see section 5.)

### 4.2 Segment reservation (hole): `{N};...;` ... `.`

```
{N};...;    <fill content>    .
```

A hole is a **stacked queue** — there is exactly one open hole at a time,
and it is a flat, ordered list of reserved segments:

- `{N};` opens a hole with **one** `{N}` segment at the current position.
  Each additional `;` appends one more segment at the same divisor
  (`{4};;;` = 3 quarters).
- While a hole is open, another `{N};`/`;` declaration **appends** more
  reserved space to its back, at whatever divisor it declares. The hole can
  therefore be built from mixed divisors: `{16};; {8}; {16};;` = a hole of
  2 sixteenths + 1 eighth + 2 sixteenths, in that order.
- Content after the declaration fills the hole **from the front**, in text
  order. The hole's shape is fixed once declared; fills flow through it.
- `.` (a standalone segment, e.g. on its own line or `,.,`) closes the
  hole — there is no nesting, so one period always closes the one open
  hole. A period with no open hole is an error.
- **Overfill errors:** if fill content exceeds the total reserved time, the
  excess is a diagnostic error with a red underline in the editor.
- **Underfill:** the unconsumed tail auto-converts to empty commas at the
  largest denomination that evenly divides the remaining beats (section 5).

Example:

```
{16} 1,2,3,4,5,6,7,8,
{1};
{16} 1,2,3,4,
.
{16} 1,2,3,4,5,6,7,8,
```

flattens to:

```
{16} 1,2,3,4,5,6,7,8,
{16} 1,2,3,4,
{2} ,{4} ,
{16} 1,2,3,4,5,6,7,8,
```

(Fill = 1 beat; remainder = 3 beats = `{2} ,` + `{4} ,`.)

Stacked example — reserve the shape, pour the content through it:

```
{16};;        || hole: 2 sixteenths
{8};          || stack: +1 eighth (appended at the back)
{16};;        || stack: +2 sixteenths   -> hole = 6 sixteenths total
4x/B6         || fill from the front
{16} ,,       || fill: 2 empty sixteenths
7x/B3         || fill
{16} ,,       || fill: 2 empty sixteenths — hole consumed, exact
.             || close
```

This is the same hole shape LIFO nesting would have expressed with nested
markers; the flat queue is the simpler, intended form.

### 4.3 Stacking rules

| Contains              | Allowed? |
|-----------------------|----------|
| hole inside `<N>...<>` | Yes      |
| `<N>` inside `<N>`     | No — error |
| `<N>` inside a hole    | No — error |

- There is at most one open hole at a time. `{N};`/`;` while a hole is open
  appends to it; to start a second hole, close the first with `.`.
- Hitting `<>` (or EOF) with a hole still open is an error ("unclosed
  reservation").
- Changing the divisor never closes a hole; it just declares the divisor of
  the appended segments.

### 4.4 Tokenizer notes

- `<N>` / `<>` and `.` are recognized only as **standalone segments** (a
  comma-delimited unit whose content is exactly the marker). Inside real
  notes, `<` and `>` are slide-path chars (SimaiSymbols.SlideTypeChars) and
  `.` appears only within decimals; a standalone-marker rule is therefore
  unambiguous. `<HS...>` / `<SV...>` also never collide: they have bracket
  content, the marker does not.
- `;` is not valid simai today; the tokenizer accepts it only in the
  reservation positions defined above.

## 5. Flattening (compile)

Flattening transforms marked source into plain simai:

1. Strip all markers (`<N>`, `<>`, `.`). Body content remains in place;
   nothing is reordered.
2. For the open hole (there is at most one), in a single pass:
   - Compute fill beats (sum of segments in the body, using each segment's
     divisor) and reserved beats (sum of all stacked segments' `4/N`).
   - If fill > reserved (region syntax): region grows; no special output.
   - If fill < reserved (segment syntax): emit the unconsumed tail with the
     **greedy largest-first** rule: while remaining beats > 0, take the
     largest power-of-two divisor N (`1, 2, 4, 8, 16, …`) whose segment
     length `4/N` does not exceed the remaining beats; emit one empty
     `{N}` segment and subtract its length. Terminates at `{4}` (1 beat).
     Examples: 4 beats → `{1} ,`; 3 beats → `{2} ,{4} ,`; 2 beats →
     `{2} ,`; 1 beat → `{4} ,`. After the remainder, re-emit the divisor
     the following content expects if it differs (the hole must not
     leak its divisor into the next section).
3. Region reservations whose body is empty or shorter than 1 bar pad to the
   1-bar minimum the same way.
4. BPM changes inside a reservation are legal; reservation math is in beats,
   not seconds, so BPM changes do not affect reservation length.

The flatten output feeds: save, autosave, playback
(`ParseAndPlayAsync`), and video record. The editor's diagnostics and the
caret/time mapping run on the marked source; because text order equals time
order, `CommaTimings` needs no remapping.

## 6. Diagnostics

All diagnostics carry a source position (segment start, length) for the
checker UI (SimaiChecker) and underline rendering.

| Condition | Severity | Underline |
|-----------|----------|-----------|
| Hole overfill (excess fill beats) | Error | Excess segments |
| Unclosed hole at `<>` or EOF | Error | `{N};` marker |
| `.` with no open hole | Error | `.` |
| `<N>` nested inside `<N>` or a hole | Error | `<N>` |
| Non-integer or missing N in `<N>` | Error | `<N>` |
| Empty region body, all-empty fills | Hint (unfilled gap) | none |

The overfill underline covers exactly the excess segments — the range where
the user's fill went over, so the fix location is obvious.

## 7. Editor UX

- **Highlighting:** region bodies and semicolon reservations get a distinct
  background tint via SimaiColorizer; markers get their own color.
  Overfill/error ranges reuse TextMarkerService red underlines.
- **"Freeze selection":** select text, invoke command → wraps it in
  `<N>...</>` with N = ceil(selected beats / 4). Marks as undone as one
  editor operation.
- **"Jump to next gap":** cycles the caret through reservations that still
  have remainder beats (unfilled).
- **"Fill gap…":** at the caret inside a reservation, inserts placeholder
  empty segments at the divisor in effect so the user types note numbers
  over commas.
- **Diagnostics panel:** existing SimaiDiagnostics list shows reservation
  errors with navigation to the offending position.

## 8. Persistence

- **Save / AutoSave:** write flattened plain simai to `maidata.txt`.
- **Session sidecar:** `maidata.mne` (same directory) stores the marked
  source text so markers survive close/reopen.
- **Load:** if the sidecar exists and its checksum matches the current
  `maidata.txt` (i.e. no external edit), load the marked source; otherwise
  load `maidata.txt` plain. Losing the sidecar degrades gracefully — gaps
  remain as silence.

## 9. Architecture touchpoints

- `Models/SimaiAnalyzer/SimaiTokenizer.cs` — recognize standalone `<N>`,
  `<>`, `.` segments and `{N};...;` reservations; extend the cleaned-text /
  position-map pipeline.
- `Models/SimaiAnalyzer/SimaiChecker.cs` / `SimaiDefinitionChecker.cs` /
  `SimaiNoteAnalyzer.cs` — structural checks (balance, overfill beat math,
  `<N>` placement) with positions.
- New `Models/SimaiAnalyzer/SimaiFlattener.cs` — the compile pass
  (section 5), operating on cleaned text with the position map.
- `ViewModels/SubModels/DocumentModel.cs` — keep marked source as the
  working document; flatten at `SetFumenContent` boundaries for
  `CurrentChartData`/playback; sidecar read/write alongside SaveFile.
- `ViewModels/SubModels/PlaybackModel.cs` — unchanged in principle (flattened
  text is what it already receives); verify no follow-cursor work is needed
  since text order == time order.
- `Controls/SimaiColorizer.cs`, `Controls/TextMarkerService.cs` — tinting
  and red underlines.
- `Assets/Langs` / `I18N.cs` — new diagnostic strings (both zh/en).
- `Models/ChartEditDatabase.cs` — no change needed in v1.

## 10. Testing

- **Flattener unit tests:** table-driven — each example above plus: empty
  region (pads to 1 bar); region overfill (grows); remainder math pinned
  to the greedy rule (4→`{1} ,`; 3→`{2} ,{4} ,`; 2→`{2} ,`; 1→`{4} ,`;
  7→`{1} ,{2} ,{4} ,`); divisor restore after remainder when the next
  section expects a different `{N}`; mixed-divisor stacked hole
  (`{16};; {8}; {16};;`); sequential holes (close with `.` before opening
  the next); BPM change inside a hole (beat math unaffected).
- **Tokenizer/checker tests:** every diagnostic row in section 6, verifying
  position and length of each error range.
- **Round-trip:** parse(flatten(source)) timeline == parse(source) timeline
  for a corpus of marked-up charts.
- **Regression:** existing checker/parser tests pass unchanged; plain simai
  charts (no markers) flatten to themselves.

## 11. Open decisions deferred

- `<N>`'s bar number is not cross-validated against the actual bar position
  in v1 (it is positional anyway); a mismatch warning may be added later.
- Session sidecar format (JSON vs raw text) — pick during planning.

## 12. Out of scope (future)

- Waveform drag-to-mark reservations; clickable timeline snapping.
- Marker support in simulators or external tools.
- Multi-file collab workflows.

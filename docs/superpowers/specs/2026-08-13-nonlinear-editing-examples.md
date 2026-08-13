# Non-Linear Editing — Worked Examples

- **Date:** 2026-08-13
- **Status:** Verified against MajSimai 2.2.0 semantics
- **Companion spec:** `2026-08-13-nonlinear-editing-design.md`

Each example shows the marked source (what you write) and the flattened
`actual maidata` (what save/playback compiles it to).

## Syntax reference

| Marker | Meaning |
|--------|---------|
| `<N>` … `<>` | Region reservation, positional, minimum 1 bar. Overfill grows the region; nothing after it moves. |
| `{N};…;` | Opens a hole of that many `{N}` segments. Bare `;` extends it. While a hole is open, further `{N};`/`;` **stacks** more space on its back. |
| `.` | Closes the hole. Fill content flows through it from the front. |
| Unfilled tail | Compiles to silence at the largest divisor that fits (greedy largest-first). |
| Overfill (segment hole) | Error, excess underlined red in the editor. |
| Overfill (region) | No error — the region grows. |

Ground rules (confirmed against MajSimai):

- **Every comma ends exactly one segment.** `1,1,1,1,` is 4 segments; `{4} ,`
  (a def followed by a comma) is itself one empty segment; a def on its own
  line (`{16}`) consumes no time.
- **Fill content inherits the last declared divisor**, exactly like normal
  simai — write `{4} 1,` if the hole last declared `{8};`.
- A hole cannot contain a `<N>` region, and a region cannot contain a
  region. A hole inside a region is fine.

---

## 1. The hole: leave a bar, fill it later

```
{4} 1,2,3,4,
{1};                 || reserve a whole bar
{8} 1,2,3,4,5,6,7,8, || later: fill it with a full bar of eighths
.                    || close
{4} 1,2,3,4,
```

actual maidata:

```
{4} 1,2,3,4,
{8} 1,2,3,4,5,6,7,8,
{4} 1,2,3,4,
```

The reserved `{1}` never gets split or deleted — the fill consumed it
exactly, and nothing to the right moved.

## 2. Underfill: the remainder writes itself

```
{16} 1,2,3,4,5,6,7,8,
{1};                 || reserve a bar
{16} 1,2,3,4,        || fill just 1 beat for now
.                    || close — 3 beats compile to silence automatically
{16} 1,2,3,4,5,6,7,8,
```

actual maidata:

```
{16} 1,2,3,4,5,6,7,8,
{16} 1,2,3,4,
{2} ,{4} ,           || 2 beats + 1 beat, largest-first
{16} 1,2,3,4,5,6,7,8,
```

You never count twelve commas. Add more fill later → the remainder
shrinks. Overfill → red underline, not a silent shift.

## 3. Stacking: reserve the shape, pour through it

```
{4} 1,2,3,4,
{4};;                || hole: 2 quarters
{8};                 || stack: +1 eighth at the back
{4} 1,               || fill from the front
{8} 2,3,             || fill continues
.                    || close — 1 eighth left over
{4} 1,2,3,4,
```

actual maidata:

```
{4} 1,2,3,4,
{4} 1,
{8} 2,3,
{8} ,                || the leftover eighth, automatic
{4} 1,2,3,4,
```

The hole's mixed-divisor shape is declared once, up front; fills flow
through it chronologically.

## 4. The hole is self-contained

```
{4} 1,2,3,4,
{1};
{8} 1,2,3,4,5,6,7,8,
.
1,2,3,4,             || this line is written at {4}...
```

actual maidata:

```
{4} 1,2,3,4,
{8} 1,2,3,4,5,6,7,8,
{4} 1,2,3,4,         || ...and {4} is re-emitted for it
```

The fill's `{8}` can't leak into the next section — the flattener restores
the surrounding divisor. This is the mixed-denomination annoyance, solved.

## 5. Region: hand a section to someone else

```
{4} 1,2,3,4,
<2>                  || collab section at bar 2
<>                   || still empty — compiles to the 1-bar minimum
{4} 1,2,3,4,
```

actual maidata:

```
{4} 1,2,3,4,
{1} ,                || 1-bar minimum
{4} 1,2,3,4,
```

Later, filling it is just typing inside the markers — writing more than
1 bar grows the region; the rest of the chart stays put.

### 5b. Fixed-length collab handoff (3 bars)

```
{4} 1,2,3,4,
<2>
{1};;;               || hole: exactly 3 bars, reserved for collaborators
.                    || close — compiles to 3 bars of silence
<>
{4} 1,2,3,4,
```

actual maidata:

```
{4} 1,2,3,4,
{1} ,,,
{4} 1,2,3,4,
```

The collaborator just starts charting before the dot — the fill flows
through the hole from the front. Overfilling past 3 bars is a red-underline
error, so nobody can accidentally push the chart; underfill leaves the rest
as silence. If someone needs a 4th bar, they add content after the `.` but
before `<>` — that grows the region locally, still moving nothing after it.

## 6. Overfill: the red underline

```
{8} 1,2,3,4,
{8};;;               || reserve 3 eighths
1,2,3,4,             || fill 4 eighths — the 4th exceeds the hole
.
```

→ error, excess segment underlined red. Segment holes are the exact
contract; region syntax is the loose one (it grows instead).

---

## Verification

All flatten results above, and the full-chart demonstration
(`maidata_nonlinear_demo.txt` next to the source `maidata.txt`), were
verified programmatically against MajSimai 2.2.0's real segment semantics:
every comma terminates one segment, def-only fields followed by a comma are
empty segments, and standalone `{N}` lines consume no time. The demo flattens
to a coverage-equivalent chart: identical notes at identical times, silence
covering identical ranges.

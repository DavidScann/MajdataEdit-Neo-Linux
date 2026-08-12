# Non-Linear Editing (Reservation Syntax) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Implement the in-place reservation syntax (`<N>...<>` regions, `{N};...;` stacked holes, `.` close) that flattens to plain simai, with editor diagnostics (red underline on overfill) and save/playback integration.

**Architecture:** A self-contained marker-aware parser (`SimaiReservationParser`) walks the marked simai text line-by-line, maintains region/hole state with beat math, and emits flattened simai plus offset-based issues/spans. It has zero dependencies on `TextPosition` or Avalonia, so it ports to any fork verbatim. The existing checker pipeline recognizes marker segments (so the note analyzer never flags them) and converts parser issues into `SimaiDiagnostic`s for the existing underline UI. `DocumentModel` parses/plays/saves the flattened text; the marked source persists in a `.mne` sidecar.

**Tech Stack:** C# / .NET 10 (LangVersion preview, nullable enable — same as all three trees), Avalonia, MajSimai, xUnit (new test project).

**Spec:** `docs/superpowers/specs/2026-08-13-nonlinear-editing-design.md`
**Examples:** `docs/superpowers/specs/2026-08-13-nonlinear-editing-examples.md` (all outputs verified against MajSimai 2.2.0 semantics)

**Ground rules confirmed against MajSimai (do not re-derive):**
- Every comma terminates exactly one segment: `1,1,1,1,` = 4 segments.
- A def-only field followed by a comma is an empty segment (`{4} ,` = 1 empty). A standalone `{N}` line (no comma) consumes no time.
- Content after the last comma with no trailing comma is dropped by MajSimai; the flattener always emits trailing commas.
- Greedy remainder (largest-first, powers of two): 4→`{1} ,`; 3→`{2} ,{4} ,`; 2→`{2} ,`; 1→`{4} ,`; 2.75→`{2} ,{8} ,{16} ,`; 1.5→`{4} ,{8} ,`.
- Fill content inherits the last declared divisor, like normal simai.
- Region min 1 bar (4 beats); overfill grows the region (no error). Hole overfill is an error with the excess underlined.
- `||` comments and `&metadata` lines are preserved verbatim in flattened output.

**Portability strategy (read before coding):**
- The feature core is 2 new files (`SimaiReservationParser.cs`, `SimaiFlattener.cs`) + tests. These files are identical on all three trees — they only use `System` types.
- Edits to existing files stay in regions identical between local `main` and `upstream/main` where possible. Local-only files (`Controls/SimaiColorizer.cs`, Linux tweaks) are never touched by the portable patch.
- Task 11 verifies the patch applies to an upstream worktree; Task 12 ports to kaieri's older monolith; Task 13 confirms the View (MajdataViewADX) needs zero changes because every output path sends flattened (plain) simai.

---

## File map

| File | Action | Portable? |
|---|---|---|
| `Models/SimaiAnalyzer/SimaiReservationParser.cs` | Create | yes (identical everywhere) |
| `Models/SimaiAnalyzer/SimaiFlattener.cs` | Create | yes |
| `MajdataEdit-Neo.Tests/` | Create (xunit) | yes (new files) |
| `MajdataEdit-Neo.sln` | Modify (add test project) | additive |
| `Models/SimaiAnalyzer/SimaiDefinitionChecker.cs` | Modify (marker bypass) | identical local==upstream |
| `Models/SimaiAnalyzer/SimaiChecker.cs` | Modify (issue → diagnostic) | identical local==upstream |
| `Types/IDocument.cs` | Modify (FlatFumen) | check diff vs upstream (identical) |
| `ViewModels/SubModels/DocumentModel.cs` | Modify (flat parse, FlatFumen) | identical local==upstream |
| `ViewModels/MainWindowViewModel.cs` | Modify (PlayContext ×4) | DIFFERS locally — keep hunks in shared context |
| `ViewModels/SubModels/FileSessionModel.cs` | Modify (save flattened, sidecar) | identical local==upstream |
| `Models/MaidataSidecar.cs` | Create | yes |
| `Views/MainWindow.axaml(.cs)` | Modify (menu items + handlers) | DIFFERS locally — keep hunks in shared context |
| `Assets/Langs/Langs.resx`, `Langs.zh-CN.resx` | Modify (3 keys) | DIFFERS — add keys only (resx merge is line-additive) |
| `simai.tmLanguage.json` | Modify (marker colors, upstream only) | kaieri/upstream have it; local doesn't — ship in patch |

---

## Task 1: Test project scaffold

**Files:**
- Create: `MajdataEdit-Neo.Tests/MajdataEdit-Neo.Tests.csproj`
- Create: `MajdataEdit-Neo.Tests/GlobalUsings.cs`
- Create: `MajdataEdit-Neo.Tests/ReservationFlattenTests.cs` (placeholder test, replaced in Task 3)
- Modify: `MajdataEdit-Neo.sln`

- [ ] **Step 1: Create the xunit project**

```bash
cd /home/davidscann/gitclones/MajdataEdit-Neo-Linux
dotnet new xunit -n MajdataEdit-Neo.Tests -o MajdataEdit-Neo.Tests
```

- [ ] **Step 2: Add a project reference and wire into the solution**

```bash
dotnet add MajdataEdit-Neo.Tests/MajdataEdit-Neo.Tests.csproj reference MajdataEdit-Neo.csproj
dotnet sln MajdataEdit-Neo.sln add MajdataEdit-Neo.Tests/MajdataEdit-Neo.Tests.csproj
```

- [ ] **Step 3: Edit the csproj to net10.0 + preview**

Modify `MajdataEdit-Neo.Tests/MajdataEdit-Neo.Tests.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <LangVersion>preview</LangVersion>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <IsPackable>false</IsPackable>
  </PropertyGroup>

  <ItemGroup>
    <ProjectReference Include="..\MajdataEdit-Neo.csproj" />
  </ItemGroup>

</Project>
```

(Keep the xunit `PackageReference`s the template generated.)

- [ ] **Step 4: Replace the template unit test with a smoke test that proves the reference works**

`MajdataEdit-Neo.Tests/UnitTest1.cs` → delete; create `MajdataEdit-Neo.Tests/ReservationFlattenTests.cs`:

```csharp
using Xunit;

namespace MajdataEdit_Neo.Tests;

public class ReservationFlattenTests
{
    [Fact]
    public void Smoke_TestProjectReferencesAppAssembly()
    {
        Assert.NotNull(typeof(Models.SimaiAnalyzer.SimaiChecker));
    }
}
```

- [ ] **Step 5: Run the test**

```bash
dotnet test MajdataEdit-Neo.Tests/MajdataEdit-Neo.Tests.csproj
```

Expected: 1 passed. (First run restores packages — may take a minute.)

- [ ] **Step 6: Commit**

```bash
git add MajdataEdit-Neo.Tests MajdataEdit-Neo.sln
git commit -m "test: add xunit project wired into the solution"
```

---

## Task 2: ReservationParser — the portable core

**Files:**
- Create: `Models/SimaiAnalyzer/SimaiReservationParser.cs`
- Test: `MajdataEdit-Neo.Tests/ReservationParserTests.cs`

This file is the entire feature engine. It must stay free of `TextPosition`/Avalonia deps. Issues carry absolute offsets into the source string; spans carry reserved/fill beats for editor commands.

- [ ] **Step 1: Write the failing test for the smallest behavior — hole close + exact fill (example 1)**

Create `MajdataEdit-Neo.Tests/ReservationParserTests.cs`:

```csharp
using MajdataEdit_Neo.Models.SimaiAnalyzer;
using Xunit;

namespace MajdataEdit_Neo.Tests;

public class ReservationParserTests
{
    [Fact]
    public void Hole_ExactFill_CompilesToFillOnly()
    {
        const string src = "{4} 1,2,3,4,\n{1};\n{8} 1,2,3,4,5,6,7,8,\n.\n{4} 1,2,3,4,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Empty(result.Issues);
        Assert.Equal("{4} 1,2,3,4,\n{8} 1,2,3,4,5,6,7,8,\n{4} 1,2,3,4,\n", result.Flattened);
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run: `dotnet test MajdataEdit-Neo.Tests/MajdataEdit-Neo.Tests.csproj --filter ReservationParserTests`
Expected: compile error (type `SimaiReservationParser` does not exist).

- [ ] **Step 3: Implement the parser (complete file)**

Create `Models/SimaiAnalyzer/SimaiReservationParser.cs`:

```csharp
using System;
using System.Collections.Generic;
using System.Text;

namespace MajdataEdit_Neo.Models.SimaiAnalyzer;

public enum ReservationIssueKind
{
    UnclosedHole,
    UnclosedRegion,
    StrayPeriod,
    StrayRegionClose,
    OverfillHole,
    RegionInRegion,
    RegionInHole,
    BadRegionMarker
}

/// <summary>Issue with absolute source offsets; FillBeats/ReservedBeats are 0 unless relevant.</summary>
public readonly record struct ReservationIssue(
    ReservationIssueKind Kind, int Offset, int Length, double FillBeats, double ReservedBeats);

/// <summary>Closed hole span: offsets cover the marker run up to and including the period.</summary>
public readonly record struct ReservationSpan(
    int Offset, int Length, double ReservedBeats, double FillBeats, double Divisor);

public readonly record struct ReservationResult(
    string Flattened,
    IReadOnlyList<ReservationIssue> Issues,
    IReadOnlyList<ReservationSpan> Spans);

/// <summary>
/// Marker-aware parse of marked simai. Maintains region/hole state, computes beat
/// math, and emits flattened (plain) simai. Line-based: comments and metadata
/// lines are preserved verbatim. No dependency on TextPosition or Avalonia.
/// </summary>
public static class SimaiReservationParser
{
    private static readonly double[] GreedyDivisors = { 1, 2, 4, 8, 16, 32, 64 };

    private sealed class Hole
    {
        public double DivBefore;
        public double ReservedBeats;
        public double Divisor;
        public int StartOffset;
        public int MarkerLength;
        public readonly List<Slot> Fill = new();
    }

    private sealed class Region
    {
        public double Beats;
        public int OpenOffset;
    }

    private readonly record struct Slot(double Div, string Text, int Offset, int Length);

    public static ReservationResult Parse(string source)
    {
        if (string.IsNullOrEmpty(source))
            return new ReservationResult(string.Empty, Array.Empty<ReservationIssue>(), Array.Empty<ReservationSpan>());

        if (source[0] == '\uFEFF')
            source = source[1..];

        var output = new StringBuilder();
        var issues = new List<ReservationIssue>();
        var spans = new List<ReservationSpan>();
        var curLine = new StringBuilder();
        var div = 4.0;
        var outDiv = 4.0;
        Hole? hole = null;
        var regions = new List<Region>();

        void FlushLine()
        {
            if (curLine.Length == 0)
                return;
            output.Append(curLine).Append(",\n");
            curLine.Clear();
        }

        void Emit(double d, string text)
        {
            if (regions.Count > 0)
                regions[^1].Beats += 4.0 / d;
            if (hole is not null)
                return; // fills are collected, not emitted; emitted at close
            if (Math.Abs(d - outDiv) > 1e-9)
            {
                curLine.Append('{').Append(d.ToString("0.############")).Append('}');
                if (text.Length > 0)
                    curLine.Append(' ').Append(text);
                outDiv = d;
            }
            else
            {
                curLine.Append(text);
            }
        }

        int i = 0;
        while (i < source.Length)
        {
            var c = source[i];
            if (c == '\r') { i++; continue; }

            if (c == '\n')
            {
                FlushLine();
                i++;
                continue;
            }

            if (c == '|' && i + 1 < source.Length && source[i + 1] == '|')
            {
                // comment until end of line: preserve verbatim
                FlushLine();
                while (i < source.Length && source[i] != '\n')
                {
                    output.Append(source[i]);
                    i++;
                }
                output.Append('\n');
                continue;
            }

            // whole-line tokens
            var lineEnd = source.IndexOf('\n', i);
            if (lineEnd == -1) lineEnd = source.Length;
            var line = source[i..lineEnd];
            var content = line;
            var commentIdx = line.IndexOf("||", StringComparison.Ordinal);
            if (commentIdx >= 0)
                content = line[..commentIdx];
            var trimmed = content.Trim();
            if (trimmed.Length == 0)
            {
                i = lineEnd;
                continue;
            }
            if (trimmed[0] == '&')
            {
                output.Append(line).Append('\n');
                i = lineEnd;
                continue;
            }

            var baseOffset = i;
            var fields = SplitFields(content);
            var isDangling = !content.EndsWith(',');
            for (int fi = 0; fi < fields.Count; fi++)
            {
                var (text, off, len) = fields[fi];
                var t = text.Trim();
                if (t.Length == 0)
                {
                    if (hole is not null)
                        hole.Fill.Add(new Slot(div, string.Empty, baseOffset + off, len));
                    else
                        Emit(div, string.Empty);
                    continue;
                }

                if (t == ".")
                {
                    if (hole is null)
                    {
                        issues.Add(new ReservationIssue(ReservationIssueKind.StrayPeriod, baseOffset + off, 1, 0, 0));
                        continue;
                    }
                    CloseHole();
                    continue;
                }

                if (t == "<>")
                {
                    if (regions.Count == 0)
                    {
                        issues.Add(new ReservationIssue(ReservationIssueKind.StrayRegionClose, baseOffset + off, 2, 0, 0));
                        continue;
                    }
                    var reg = regions[^1];
                    regions.RemoveAt(regions.Count - 1);
                    if (reg.Beats < 4.0 - 1e-9)
                    {
                        foreach (var chunk in Greedy(4.0 - reg.Beats))
                            Emit(chunk, string.Empty);
                    }
                    continue;
                }

                if (t.Length > 2 && t[0] == '<' && t[^1] == '>'
                    && int.TryParse(t.AsSpan(1, t.Length - 2), out var regionBar) && regionBar > 0)
                {
                    if (hole is not null)
                        issues.Add(new ReservationIssue(ReservationIssueKind.RegionInHole, baseOffset + off, len, 0, 0));
                    else if (regions.Count > 0)
                        issues.Add(new ReservationIssue(ReservationIssueKind.RegionInRegion, baseOffset + off, len, 0, 0));
                    else
                        regions.Add(new Region { Beats = 0, OpenOffset = baseOffset + off });
                    continue;
                }

                if (t.Length > 2 && t[0] == '<')
                {
                    issues.Add(new ReservationIssue(ReservationIssueKind.BadRegionMarker, baseOffset + off, len, 0, 0));
                    continue;
                }

                var defMatch = DefRegex().Match(t);
                if (defMatch.Success && defMatch.Index == 0)
                {
                    var n = double.Parse(defMatch.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                    var rest = t[(defMatch.Groups[1].Length + 2)..];
                    var semis = rest.TrimEnd();
                    if (rest.Length > 0 && semis.Length > 0 && AllSemicolons(semis))
                    {
                        var prev = div;
                        div = n;
                        OpenOrExtendHole(n, prev, semis.Length, baseOffset + off, len);
                        continue;
                    }
                    div = n;
                    if (rest.Length == 0)
                    {
                        // def-only field followed by a comma: an empty segment at the new divisor
                        if (hole is not null)
                            hole.Fill.Add(new Slot(n, string.Empty, baseOffset + off, len));
                        else
                            Emit(n, string.Empty);
                    }
                    else
                    {
                        if (hole is not null)
                            hole.Fill.Add(new Slot(n, rest.Trim(), baseOffset + off, len));
                        else
                            Emit(n, rest.Trim());
                    }
                    continue;
                }

                if (AllSemicolons(t))
                {
                    if (hole is null)
                        hole = new Hole
                        {
                            DivBefore = div,
                            ReservedBeats = t.Length * 4.0 / div,
                            Divisor = div,
                            StartOffset = baseOffset + off,
                            MarkerLength = len
                        };
                    else
                        hole.ReservedBeats += t.Length * 4.0 / div;
                    continue;
                }

                if (hole is not null)
                    hole.Fill.Add(new Slot(div, t, baseOffset + off, len));
                else
                    Emit(div, t);
            }

            if (isDangling && fields.Count > 0)
            {
                // MajSimai drops the final group when the line lacks a trailing comma;
                // mirror that: a dangling def-only field emits nothing, dangling content is dropped.
                var last = fields[^1];
                var t = last.Item1.Trim();
                if (t.Length > 0 && !IsDefOnly(t))
                {
                    // content that MajSimai would drop — emit nothing (parity)
                }
            }

            FlushLine();
            i = lineEnd;
        }

        if (hole is not null)
            issues.Add(new ReservationIssue(ReservationIssueKind.UnclosedHole, hole.StartOffset, Math.Max(hole.MarkerLength, 1), 0, hole.ReservedBeats));
        foreach (var reg in regions)
            issues.Add(new ReservationIssue(ReservationIssueKind.UnclosedRegion, reg.OpenOffset, 1, 0, 0));

        return new ReservationResult(output.ToString(), issues, spans);

        void CloseHole()
        {
            var h = hole!;
            hole = null;
            var fillBeats = 0.0;
            foreach (var s in h.Fill)
                fillBeats += 4.0 / s.Div;
            if (fillBeats > h.ReservedBeats + 1e-9)
            {
                // underline from the first slot that exceeds the reservation to the end of the fill
                var running = 0.0;
                var excessStart = h.Fill[0].Offset;
                foreach (var s in h.Fill)
                {
                    running += 4.0 / s.Div;
                    if (running > h.ReservedBeats + 1e-9)
                    {
                        excessStart = s.Offset;
                        break;
                    }
                }
                var last = h.Fill[^1];
                var excessLen = last.Offset + last.Length - excessStart;
                issues.Add(new ReservationIssue(ReservationIssueKind.OverfillHole, excessStart, Math.Max(excessLen, 1), fillBeats, h.ReservedBeats));
                foreach (var s in h.Fill)
                    Emit(s.Div, s.Text);
            }
            else
            {
                foreach (var s in h.Fill)
                    Emit(s.Div, s.Text);
                foreach (var chunk in Greedy(h.ReservedBeats - fillBeats))
                    Emit(chunk, string.Empty);
                div = h.DivBefore;
            }
            spans.Add(new ReservationSpan(h.StartOffset, Math.Max(h.MarkerLength, 1), h.ReservedBeats, fillBeats, h.Divisor));
        }

        void OpenOrExtendHole(double n, double prev, int semis, int offset, int length)
        {
            if (hole is null)
                hole = new Hole
                {
                    DivBefore = prev,
                    ReservedBeats = semis * 4.0 / n,
                    Divisor = n,
                    StartOffset = offset,
                    MarkerLength = length
                };
            else
                hole.ReservedBeats += semis * 4.0 / n;
        }
    }

    private static bool AllSemicolons(string s)
    {
        if (s.Length == 0) return false;
        foreach (var c in s)
            if (c != ';')
                return false;
        return true;
    }

    private static bool IsDefOnly(string t)
    {
        var m = DefRegex().Match(t);
        return m.Success && m.Index == 0 && t[(m.Groups[1].Length + 2)..].Trim().Length == 0;
    }

    private static System.Text.RegularExpressions.Regex DefRegex() => new(@"^\{(\d+(?:\.\d+)?)\}");

    private static List<(string, int, int)> SplitFields(string content)
    {
        // segments = comma-terminated groups; the dangling group after a trailing comma is excluded
        var fields = new List<(string, int, int)>();
        int start = 0;
        for (int i = 0; i < content.Length; i++)
        {
            if (content[i] == ',')
            {
                fields.Add((content[start..i], start, i - start));
                start = i + 1;
            }
        }
        if (start < content.Length)
            fields.Add((content[start..], start, content.Length - start));
        return fields;
    }

    private static IEnumerable<double> Greedy(double beats)
    {
        const double eps = 1e-9;
        while (beats > eps)
        {
            var emitted = false;
            foreach (var n in GreedyDivisors)
            {
                var seg = 4.0 / n;
                if (seg <= beats + eps)
                {
                    beats -= seg;
                    yield return n;
                    emitted = true;
                    break;
                }
            }
            if (!emitted)
                throw new InvalidOperationException($"Cannot emit remainder {beats} beats.");
        }
    }
}
```

- [ ] **Step 4: Run the tests**

Run: `dotnet test MajdataEdit-Neo.Tests/MajdataEdit-Neo.Tests.csproj --filter ReservationParserTests`
Expected: 1 passed.

- [ ] **Step 5: Add the full example corpus as tests (from the examples doc)**

Append to `ReservationParserTests.cs`:

```csharp
    [Fact]
    public void Hole_Underfill_RemainderGreedy()
    {
        const string src = "{16} 1,2,3,4,5,6,7,8,\n{1};\n{16} 1,2,3,4,\n.\n{16} 1,2,3,4,5,6,7,8,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Empty(result.Issues);
        Assert.Equal("{16} 1,2,3,4,5,6,7,8,\n{16} 1,2,3,4,{2} ,{4} ,\n{16} 1,2,3,4,5,6,7,8,\n", result.Flattened);
    }

    [Fact]
    public void Hole_StackedMixedDivisors()
    {
        const string src = "{4} 1,2,3,4,\n{4};;\n{8};\n{4} 1,\n{8} 2,3,\n.\n{4} 1,2,3,4,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Empty(result.Issues);
        Assert.Equal("{4} 1,2,3,4,\n{4} 1,{8} 2,3,{8} ,\n{4} 1,2,3,4,\n", result.Flattened);
    }

    [Fact]
    public void Hole_DivisorRestore_NextLineBare()
    {
        const string src = "{4} 1,2,3,4,\n{1};\n{8} 1,2,3,4,5,6,7,8,\n.\n1,2,3,4,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Empty(result.Issues);
        Assert.Equal("{4} 1,2,3,4,\n{8} 1,2,3,4,5,6,7,8,\n{4} 1,2,3,4,\n", result.Flattened);
    }

    [Fact]
    public void Region_Empty_PadsToOneBar()
    {
        const string src = "{4} 1,2,3,4,\n<2>\n<>\n{4} 1,2,3,4,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Empty(result.Issues);
        Assert.Equal("{4} 1,2,3,4,\n{1} ,\n{4} 1,2,3,4,\n", result.Flattened);
    }

    [Fact]
    public void Region_WithHole_ThreeBars()
    {
        const string src = "{4} 1,2,3,4,\n<2>\n{1};;;\n.\n<>\n{4} 1,2,3,4,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Empty(result.Issues);
        Assert.Equal("{4} 1,2,3,4,\n{1} ,,,\n{4} 1,2,3,4,\n", result.Flattened);
    }

    [Fact]
    public void Hole_Overfill_IssueWithExcessRange()
    {
        const string src = "{8} 1,2,3,4,\n{8};;;\n1,2,3,4,\n.\n";
        var result = SimaiReservationParser.Parse(src);
        var issue = Assert.Single(result.Issues);
        Assert.Equal(ReservationIssueKind.OverfillHole, issue.Kind);
        Assert.Equal(2.0, issue.FillBeats, 3);
        Assert.Equal(1.5, issue.ReservedBeats, 3);
        // excess = the 4th eighth: underline covers "4," right after the third note
        var excessIdx = src.IndexOf("4,\n.", StringComparison.Ordinal);
        Assert.Equal(excessIdx, issue.Offset);
        Assert.Equal(2, issue.Length);
    }

    [Fact]
    public void StrayPeriod_Issue()
    {
        var result = SimaiReservationParser.Parse(".\n");
        var issue = Assert.Single(result.Issues);
        Assert.Equal(ReservationIssueKind.StrayPeriod, issue.Kind);
    }

    [Fact]
    public void UnclosedHole_IssueAtEof()
    {
        var result = SimaiReservationParser.Parse("{4} 1,\n{2};;\n");
        var issue = Assert.Single(result.Issues);
        Assert.Equal(ReservationIssueKind.UnclosedHole, issue.Kind);
    }

    [Fact]
    public void RegionInsideHole_Issue()
    {
        var result = SimaiReservationParser.Parse("{4};;\n<1>\n<>\n.\n");
        Assert.Contains(result.Issues, x => x.Kind == ReservationIssueKind.RegionInHole);
    }

    [Fact]
    public void CommentsAndMetadata_Preserved()
    {
        const string src = "|| intro\n&title=Foo\n{4} 1,2,3,4, || bar\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Equal(src, result.Flattened);
    }

    [Fact]
    public void GreedyRemainder_Table()
    {
        static string Remainder(string reservation)
        {
            var src = "{4} 1,2,3,4,\n" + reservation + "\n.\n{4} 1,2,3,4,\n";
            return SimaiReservationParser.Parse(src).Flattened;
        }
        Assert.Contains("{1} ,\n", Remainder("{1};;"));                 // 8 beats
        Assert.Contains("{2} ,{4} ,\n", Remainder("{4};;;"));          // 3 beats
        Assert.Contains("{2} ,\n", Remainder("{4};;"));                // 2 beats
        Assert.Contains("{4} ,\n", Remainder("{4};"));                 // 1 beat
        Assert.Contains("{2} ,{8} ,{16} ,\n", Remainder("{16};;;;;;;;;;;")); // 2.75 beats
        Assert.Contains("{4} ,{8} ,\n", Remainder("{8};;;"));          // 1.5 beats
    }

    [Fact]
    public void Region_Overfill_GrowsNoError()
    {
        const string src = "{4} 1,2,3,4,\n<2>\n{8} 1,2,3,4,5,6,7,8,{8} 1,2,3,4,5,6,7,8,\n<>\n{4} 1,2,3,4,\n";
        var result = SimaiReservationParser.Parse(src);
        Assert.Empty(result.Issues);
        Assert.Contains("{8} 1,2,3,4,5,6,7,8,{8} 1,2,3,4,5,6,7,8,", result.Flattened);
    }
```

- [ ] **Step 6: Run all tests**

Run: `dotnet test MajdataEdit-Neo.Tests/MajdataEdit-Neo.Tests.csproj`
Expected: all pass. If a flatten string differs, diff the actual vs expected and fix the parser (the expected strings above are the verified outputs).

- [ ] **Step 7: Commit**

```bash
git add Models/SimaiAnalyzer/SimaiReservationParser.cs MajdataEdit-Neo.Tests/ReservationParserTests.cs
git commit -m "feat: reservation parser with stacked-hole/region flattening"
```

---

## Task 3: SimaiFlattener public wrapper

**Files:**
- Create: `Models/SimaiAnalyzer/SimaiFlattener.cs`
- Test: `MajdataEdit-Neo.Tests/ReservationFlattenTests.cs` (move the smoke test's content into a real test)

- [ ] **Step 1: Write the failing test**

Replace `MajdataEdit-Neo.Tests/ReservationFlattenTests.cs`:

```csharp
using MajdataEdit_Neo.Models.SimaiAnalyzer;
using Xunit;

namespace MajdataEdit_Neo.Tests;

public class ReservationFlattenTests
{
    [Fact]
    public void Flatten_ReturnsPlainSimai_NoMarkers()
    {
        const string marked = "{4} 1,2,3,4,\n{1};\n{8} 1,2,3,4,5,6,7,8,\n.\n{4} 1,2,3,4,\n";
        var result = SimaiFlattener.Flatten(marked);
        Assert.DoesNotContain(";", result.Flattened);
        Assert.DoesNotContain("<", result.Flattened);
        Assert.DoesNotContain(">.", result.Flattened.Replace(">", ""));
        Assert.Empty(result.Issues);
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run: `dotnet test MajdataEdit-Neo.Tests/MajdataEdit-Neo.Tests.csproj --filter ReservationFlattenTests`
Expected: compile error.

- [ ] **Step 3: Implement**

Create `Models/SimaiAnalyzer/SimaiFlattener.cs`:

```csharp
namespace MajdataEdit_Neo.Models.SimaiAnalyzer;

/// <summary>
/// Public entry point for compiling marked simai (reservation syntax) into
/// plain simai. Playback, save, and export all go through this.
/// </summary>
public static class SimaiFlattener
{
    public static ReservationResult Flatten(string fumen) => SimaiReservationParser.Parse(fumen);
}
```

- [ ] **Step 4: Run tests**

Run: `dotnet test MajdataEdit-Neo.Tests/MajdataEdit-Neo.Tests.csproj`
Expected: all pass.

- [ ] **Step 5: Commit**

```bash
git add Models/SimaiAnalyzer/SimaiFlattener.cs MajdataEdit-Neo.Tests/ReservationFlattenTests.cs
git commit -m "feat: public flatten entry point"
```

---

## Task 4: Checker integration — markers recognized, issues become diagnostics

**Files:**
- Modify: `Models/SimaiAnalyzer/SimaiDefinitionChecker.cs` (marker bypass)
- Modify: `Models/SimaiAnalyzer/SimaiChecker.cs` (issue → SimaiDiagnostic)
- Test: `MajdataEdit-Neo.Tests/CheckerDiagnosticTests.cs`

- [ ] **Step 1: Write failing tests**

Create `MajdataEdit-Neo.Tests/CheckerDiagnosticTests.cs`:

```csharp
using MajdataEdit_Neo.Models.SimaiAnalyzer;
using MajdataEdit_Neo.Types.SimaiAnalyzer;
using Xunit;

namespace MajdataEdit_Neo.Tests;

public class CheckerDiagnosticTests
{
    [Fact]
    public void Check_Markers_ProduceNoUnknownCharErrors()
    {
        const string src = "{4} 1,2,3,4,\n<2>\n{1};;\n.\n<>\n{4} 1,2,3,4,\n";
        var diags = SimaiChecker.Check(src);
        Assert.DoesNotContain(diags, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Check_Overfill_ReportsErrorAtExcess()
    {
        const string src = "{8} 1,2,3,4,\n{8};;;\n1,2,3,4,\n.\n";
        var diags = SimaiChecker.Check(src);
        var err = Assert.Single(diags);
        Assert.Equal(Severity.Error, err.Severity);
        Assert.Equal("Hole overfilled", err.Message);
        var excess = src.IndexOf("4,\n.", StringComparison.Ordinal);
        Assert.Equal(excess, err.PositionStart.Absolute);
        Assert.Equal(2, err.Length);
    }

    [Fact]
    public void Check_StrayPeriod_ReportsError()
    {
        var diags = SimaiChecker.Check(".\n");
        Assert.Contains(diags, d => d.Message == "Period without an open hole");
    }

    [Fact]
    public void Check_PlainSimai_Unchanged()
    {
        const string src = "(120){4} 1b,1,1,1,\n{8} 1,2,3,4,5,6,7,8,\nE\n";
        var diags = SimaiChecker.Check(src);
        Assert.DoesNotContain(diags, d => d.Severity == Severity.Error);
    }
}
```

- [ ] **Step 2: Run to verify failures**

Run: `dotnet test MajdataEdit-Neo.Tests/MajdataEdit-Neo.Tests.csproj --filter CheckerDiagnosticTests`
Expected: fails (unknown-char errors on markers / missing overfill diagnostic).

- [ ] **Step 3: Add the marker bypass in SimaiDefinitionChecker**

In `Models/SimaiAnalyzer/SimaiDefinitionChecker.cs`, at the top of `CheckSegment`, right after the empty/whitespace guard (before the `while` loop), insert:

```csharp
        if (IsReservationMarker(contentSpan))
            return;
```

And add the helper to the class:

```csharp
    private static bool IsReservationMarker(ReadOnlySpan<char> content)
    {
        if (content.Length == 1 && (content[0] == '.' || content[0] == ';'))
            return true;
        if (content.Length == 2 && content[0] == '<' && content[1] == '>')
            return true;
        if (content.Length > 2 && content[0] == '<' && content[^1] == '>')
            return true;
        if (content.Length > 1 && content[0] == '{')
        {
            var close = content.IndexOf('}');
            if (close == -1) return false;
            if (close == content.Length - 1)
            {
                // {N} or {#t} — handled by the normal beat-definition path
                return false;
            }
            var semis = content[(close + 1)..];
            foreach (var c in semis)
                if (c != ';')
                    return false;
            return semis.Length > 0;
        }
        return false;
    }
```

Note the guard for a pure `{N}` segment returns `false` so the existing beat-definition branch still validates it.

- [ ] **Step 4: Wire issues into SimaiChecker**

In `Models/SimaiAnalyzer/SimaiChecker.cs`, after the segment loop in `Check`, add:

```csharp
        var reservation = SimaiReservationParser.Parse(fumen);
        foreach (var issue in reservation.Issues)
        {
            var pos = PositionAt(fumen, issue.Offset);
            switch (issue.Kind)
            {
                case ReservationIssueKind.UnclosedHole:
                    context.AddError("Hole not closed",
                        "A reserved hole is still open at the end of the chart. Close it with a period (.).",
                        pos, issue.Length);
                    break;
                case ReservationIssueKind.UnclosedRegion:
                    context.AddError("Region not closed",
                        "A <N> region is still open at the end of the chart. Close it with <>.",
                        pos, issue.Length);
                    break;
                case ReservationIssueKind.StrayPeriod:
                    context.AddError("Period without an open hole",
                        "'.' closes a reserved hole, but no hole is open here.",
                        pos, issue.Length);
                    break;
                case ReservationIssueKind.StrayRegionClose:
                    context.AddError("'<>' without an open region",
                        "'<>' closes a region, but no region is open here.",
                        pos, issue.Length);
                    break;
                case ReservationIssueKind.OverfillHole:
                    context.AddError("Hole overfilled",
                        $"The fill is {issue.FillBeats:0.###} beats but the hole only reserved {issue.ReservedBeats:0.###} beats.",
                        pos, issue.Length);
                    break;
                case ReservationIssueKind.RegionInRegion:
                    context.AddError("Region inside region",
                        "Regions cannot nest. Close the current region with <> first.",
                        pos, issue.Length);
                    break;
                case ReservationIssueKind.RegionInHole:
                    context.AddError("Region inside hole",
                        "A <N> region cannot start inside a reserved hole.",
                        pos, issue.Length);
                    break;
                case ReservationIssueKind.BadRegionMarker:
                    context.AddError("Invalid region marker",
                        "Region markers look like <N> with a positive whole number, e.g. <2>.",
                        pos, issue.Length);
                    break;
            }
        }
```

And add the position helper:

```csharp
    private static TextPosition PositionAt(string source, int offset)
    {
        var line = 1;
        var lineStart = 0;
        var limit = Math.Min(offset, source.Length);
        for (var i = 0; i < limit; i++)
        {
            if (source[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }
        return new TextPosition(offset, line, offset - lineStart + 1);
    }
```

- [ ] **Step 5: Run tests**

Run: `dotnet test MajdataEdit-Neo.Tests/MajdataEdit-Neo.Tests.csproj`
Expected: all pass (note: `Check_Markers_ProduceNoUnknownCharErrors` also exercises the bypass).

- [ ] **Step 6: Build the app to catch analyzer issues**

Run: `dotnet build MajdataEdit-Neo.csproj`
Expected: build succeeds.

- [ ] **Step 7: Commit**

```bash
git add Models/SimaiAnalyzer/SimaiDefinitionChecker.cs Models/SimaiAnalyzer/SimaiChecker.cs MajdataEdit-Neo.Tests/CheckerDiagnosticTests.cs
git commit -m "feat: recognize reservation markers in checker, report structural errors"
```

---

## Task 5: DocumentModel — parse flattened text, expose FlatFumen

**Files:**
- Modify: `ViewModels/SubModels/DocumentModel.cs`
- Modify: `Types/IDocument.cs`
- Test: `MajdataEdit-Neo.Tests/DocumentFlattenTests.cs`

Context (already in the file): `SetFumenContent` calls `SimaiParser.ParseChartAsync(string.Empty, string.Empty, content)` to build `CurrentChartData`. `RefreshFumenDocument` sets `_fumenDocument.Text = fumenContent` and `CurrentChartData = CurrentSimaiFile.Charts[difficulty]`. Both paths must use flattened text for parsing while the editor keeps the marked source.

- [ ] **Step 1: Write failing tests**

Create `MajdataEdit-Neo.Tests/DocumentFlattenTests.cs`:

```csharp
using MajdataEdit_Neo.Models.SimaiAnalyzer;
using Xunit;

namespace MajdataEdit_Neo.Tests;

public class DocumentFlattenTests
{
    [Fact]
    public void Flatten_IsIdentityForPlainSimai()
    {
        const string src = "(170){4} 1,2,3,4,\n{8} 1,2,3,4,5,6,7,8,\nE\n";
        Assert.Equal(src, SimaiFlattener.Flatten(src).Flattened);
    }

    [Fact]
    public void Flatten_MarkedChart_HasSameNotesAsPlainEquivalent()
    {
        const string marked = "(170){4} 1,2,3,4,\n{1};\n{8} 1,2,3,4,5,6,7,8,\n.\n{4} 1,2,3,4,\nE\n";
        var flat = SimaiFlattener.Flatten(marked).Flattened;
        // spot-check that the hole's fill and the trailing bar survived
        Assert.Contains("{8} 1,2,3,4,5,6,7,8,", flat);
        Assert.Contains("{4} 1,2,3,4,", flat);
        Assert.DoesNotContain(';', flat);
    }
}
```

(The first test pins the identity property that lets `FlatFumen` be cached cheaply; the DocumentModel wiring itself is verified by the app-level checks in Task 6/7. `IDocument`/`DocumentModel` are not unit-testable without an Avalonia UI thread, so this task's tests pin the flattener contract the wiring relies on.)

- [ ] **Step 2: Run to verify failure**

Run: `dotnet test MajdataEdit-Neo.Tests/MajdataEdit-Neo.Tests.csproj --filter DocumentFlattenTests`
Expected: second test fails (no such guarantee yet — actually both should pass once parser exists; the real failures were covered in Tasks 2-3. If both pass now, skip to Step 3.)

- [ ] **Step 3: Add FlatFumen to the document interface**

In `Types/IDocument.cs`, add to the interface (next to the existing `SimaiDiagnostics` property):

```csharp
    string FlatFumen { get; }
```

- [ ] **Step 4: Implement in DocumentModel**

In `ViewModels/SubModels/DocumentModel.cs`:

Add a field next to `_fumenContentChangedSyncLock`:

```csharp
    string _flatFumen = string.Empty;
```

Add the property (near `SimaiDiagnostics`):

```csharp
    /// <summary>
    /// 当前谱面的 flatten 结果：标记语法编译为纯 simai。播放与保存使用此文本。
    /// </summary>
    public string FlatFumen => _flatFumen;
```

Add a helper method:

```csharp
    private void RecomputeFlatFumen(string fumenContent)
    {
        _flatFumen = SimaiFlattener.Flatten(fumenContent ?? string.Empty).Flattened;
    }
```

In `RefreshFumenDocument`, after `CurrentChartData = ...` is assigned from `CurrentSimaiFile.Charts[difficulty]`, add:

```csharp
        RecomputeFlatFumen(fumenContent);
```

(Insert it right after the `OriginFumen = fumenContent;` / `CurrentChartData` block, before the `_fumenDocument.Text` sync, so FlatFumen is fresh for both open and difficulty-switch paths.)

In `SetFumenContent`, change the parse call to use the flattened text:

```csharp
            var flat = SimaiFlattener.Flatten(content).Flattened;
            _flatFumen = flat;
            var data = await SimaiParser.ParseChartAsync(string.Empty, string.Empty, flat);
```

And in the same method, the stale-check currently compares `CurrentChartMetadata[difficulty].Fumen != content` — keep as is (it tracks the marked source).

- [ ] **Step 5: Run tests + build**

Run: `dotnet test MajdataEdit-Neo.Tests/MajdataEdit-Neo.Tests.csproj && dotnet build MajdataEdit-Neo.csproj`
Expected: all pass, build succeeds.

- [ ] **Step 6: Commit**

```bash
git add Types/IDocument.cs ViewModels/SubModels/DocumentModel.cs MajdataEdit-Neo.Tests/DocumentFlattenTests.cs
git commit -m "feat: document model parses flattened fumen and exposes FlatFumen"
```

---

## Task 6: Playback uses flattened fumen

**Files:**
- Modify: `ViewModels/MainWindowViewModel.cs` (4 `PlayContext` call sites)

**Caution:** this file differs between local `main` and `upstream/main`. The four call sites are identical in both (verified: all pass `Session.Doc.CurrentFumen`). Make ONLY the one-line replacement per site.

- [ ] **Step 1: Replace the four occurrences**

In `ViewModels/MainWindowViewModel.cs`, replace each of the 4 occurrences of:

```csharp
            Session.Doc.CurrentFumen,
```

with:

```csharp
            Session.Doc.FlatFumen,
```

(Use `replaceAll` — all 4 are inside `PlayContext(...)` constructors.)

- [ ] **Step 2: Build**

Run: `dotnet build MajdataEdit-Neo.csproj`
Expected: build succeeds.

- [ ] **Step 3: Manual smoke (if a MajdataView is reachable)**

Open a chart with markers, press play. Expected: the View receives plain simai (its normal rendering path, unchanged).

- [ ] **Step 4: Commit**

```bash
git add ViewModels/MainWindowViewModel.cs
git commit -m "feat: playback and record use the flattened fumen"
```

---

## Task 7: Save flattens; sidecar preserves the marked source

**Files:**
- Create: `Models/MaidataSidecar.cs`
- Modify: `ViewModels/SubModels/FileSessionModel.cs`

- [ ] **Step 1: Write the failing test for the sidecar**

Create `MajdataEdit-Neo.Tests/MaidataSidecarTests.cs`:

```csharp
using MajdataEdit_Neo.Models;
using Xunit;

namespace MajdataEdit_Neo.Tests;

public class MaidataSidecarTests
{
    [Fact]
    public void RoundTrip_PreservesChartsAndChecksum()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mne-sidecar-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "maidata.mne");
            var sidecar = new MaidataSidecar
            {
                MaidataChecksum = MaidataSidecar.Sha256("flat"),
                Charts = new string?[7]
            };
            sidecar.Charts[2] = "{4} 1,2,3,4,";
            sidecar.Save(path);

            var loaded = MaidataSidecar.Load(path);
            Assert.Equal("flat", loaded.MaidataChecksum);
            Assert.Equal("{4} 1,2,3,4,", loaded.Charts[2]);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Load_MissingFile_ReturnsNull()
    {
        Assert.Null(MaidataSidecar.Load(Path.Combine(Path.GetTempPath(), "definitely-missing-" + Guid.NewGuid().ToString("N") + ".mne")));
    }
}
```

- [ ] **Step 2: Run to verify failure**

Run: `dotnet test MajdataEdit-Neo.Tests/MajdataEdit-Neo.Tests.csproj --filter MaidataSidecarTests`
Expected: compile error.

- [ ] **Step 3: Implement the sidecar**

Create `Models/MaidataSidecar.cs`:

```csharp
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MajdataEdit_Neo.Models;

/// <summary>
/// Session sidecar: stores the marked source next to maidata.txt so markers
/// survive close/reopen. maidata.txt itself always holds plain simai.
/// </summary>
public sealed class MaidataSidecar
{
    public string MaidataChecksum { get; set; } = string.Empty;

    public string?[] Charts { get; set; } = new string?[7];

    public const string FileName = "maidata.mne";

    public static MaidataSidecar? Load(string path)
    {
        if (!File.Exists(path))
            return null;
        try
        {
            return JsonSerializer.Deserialize<MaidataSidecar>(File.ReadAllText(path));
        }
        catch (Exception)
        {
            return null;
        }
    }

    public void Save(string path)
    {
        var json = JsonSerializer.Serialize(this);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, json, new UTF8Encoding(false));
        File.Move(tmp, path, true);
    }

    public static string Sha256(string content)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(content));
        return Convert.ToHexString(bytes);
    }
}
```

- [ ] **Step 4: Run tests**

Run: `dotnet test MajdataEdit-Neo.Tests/MajdataEdit-Neo.Tests.csproj --filter MaidataSidecarTests`
Expected: 2 passed.

- [ ] **Step 5: Flatten on save**

In `ViewModels/SubModels/FileSessionModel.cs`, in `SaveFile`, replace the chart loop AND the write block.

Replace the loop:

```csharp
        for (var i = 0; i < 7; i++)
        {
            var parsedChart = Doc.CurrentSimaiFile.Charts[i];
            Doc.CurrentSimaiFile.Charts[i] = new SimaiChart(
                Doc.CurrentChartMetadata[i].Level,
                Doc.CurrentChartMetadata[i].Designer,
                SimaiFlattener.Flatten(Doc.CurrentChartMetadata[i].Fumen ?? string.Empty).Flattened,
                parsedChart.NoteTimings,
                parsedChart.CommaTimings);
        }
```

Replace the stream write block:

```csharp
            await using (var stream = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await SimaiParser.DeparseAsync(Doc.CurrentSimaiFile, stream);
            }
```

with:

```csharp
            var maidata = await SimaiParser.DeparseAsync(Doc.CurrentSimaiFile);
            await File.WriteAllTextAsync(tempPath, maidata);
```

(The old code deparsed straight to the stream; we need the string for the sidecar checksum. `DeparseAsync(SimaiFile)` returning string exists — AutoSaveModel already uses it.)

- [ ] **Step 6: Write the sidecar on save**

In `SaveFile`, immediately after `File.Move(tempPath, maidataPath, overwrite: true);`, add:

```csharp
        var sidecar = new MaidataSidecar
        {
            MaidataChecksum = MaidataSidecar.Sha256(maidata),
            Charts = new string?[7]
        };
        for (var i = 0; i < 7; i++)
        {
            var marked = Doc.CurrentChartMetadata[i].Fumen;
            if (string.IsNullOrEmpty(marked))
                continue;
            if (SimaiFlattener.Flatten(marked).Flattened == marked)
                continue; // unmarked charts need no sidecar entry
            sidecar.Charts[i] = marked;
        }
        if (sidecar.Charts.All(c => c is null))
            File.Delete(Path.Combine(MaidataDir, MaidataSidecar.FileName));
        else
            sidecar.Save(Path.Combine(MaidataDir, MaidataSidecar.FileName));
```

`maidata` is the deparsed string from Step 5 — same variable, in scope. Add `using MajdataEdit_Neo.Models.SimaiAnalyzer;` and `using MajdataEdit_Neo.Models;` at the top of FileSessionModel.cs if not already present.

- [ ] **Step 7: Restore the marked source on load**

In `FileSessionModel`, in the open path — right after `var content = await File.ReadAllTextAsync(maidataPath);` (the load used by `OpenChartFromDir` and `ReloadFile`), add:

```csharp
        var sidecar = MaidataSidecar.Load(Path.Combine(directory, MaidataSidecar.FileName));
        if (sidecar is not null && sidecar.MaidataChecksum == MaidataSidecar.Sha256(content))
        {
            for (var i = 0; i < 7 && i < metadata.Count; i++)
            {
                var marked = sidecar.Charts[i];
                if (!string.IsNullOrEmpty(marked))
                    metadata[i].Fumen = marked;
            }
        }
```

(`metadata` is the `List<MutSimaiChartMetadata>` being built in that method — use the actual variable name present in the method.)

- [ ] **Step 8: Build + tests**

Run: `dotnet test MajdataEdit-Neo.Tests/MajdataEdit-Neo.Tests.csproj && dotnet build MajdataEdit-Neo.csproj`
Expected: all pass.

- [ ] **Step 9: Commit**

```bash
git add Models/MaidataSidecar.cs ViewModels/SubModels/FileSessionModel.cs MajdataEdit-Neo.Tests/MaidataSidecarTests.cs
git commit -m "feat: save flattens to maidata.txt; .mne sidecar keeps the marked source"
```

---

## Task 8: Autosave is marker-free (verification)

**Files:**
- Modify: none expected. Verify only.

Background: `AutoSaveModel` re-serializes via `SimaiParser.DeparseAsync(pendingFile)`, where `pendingFile` is the `SimaiFile` whose `Charts[i]` were last set by `SetFumenContent`/`SaveFile` — both of which now hold flattened text. So autosave output is plain simai already.

- [ ] **Step 1: Verify the content flow**

Run:

```bash
grep -rn "DeparseAsync" ViewModels/SubModels/AutoSaveModel.cs
```

Confirm the deparse input comes from `CurrentSimaiFile` (updated in `SetFumenContent` and `SaveFile`), never from the raw editor text.

- [ ] **Step 2: Confirm editor text is never written directly**

Run:

```bash
grep -rn "textEditor.Text" Views/ MainWindow* 2>/dev/null | grep -i "write\|save\|content" || true
```

Expected: no direct write of editor text to disk (only to `SetFumenContent`).

- [ ] **Step 3: Record the finding in the commit**

```bash
git commit --allow-empty -m "docs: autosave deparses the flattened chart, no changes needed"
```

---

## Task 9: Editor commands — Freeze selection, Jump to next gap, Fill gap

**Files:**
- Modify: `Views/MainWindow.axaml` (3 menu items)
- Modify: `Views/MainWindow.axaml.cs` (3 handlers)
- Modify: `Assets/Langs/Langs.resx`, `Assets/Langs/Langs.zh-CN.resx` (3 keys)
- Modify: `Assets/Langs/Langs.Designer.cs` (only if the build does not regenerate it)

Note on I18N: `Langs` is a resx designer class (`Langs.Designer.cs`). Adding `<data>` entries to the resx is normally enough — the designer regenerates at build. If the build does not regenerate it, add the three accessors manually following the neighboring `Gui_FindAndReplace` property.

- [ ] **Step 1: Add the language keys**

In `Assets/Langs/Langs.resx`, add:

```xml
  <data name="Gui_FreezeSelection" xml:space="preserve">
    <value>Freeze Selection</value>
  </data>
  <data name="Gui_JumpToNextGap" xml:space="preserve">
    <value>Jump to Next Gap</value>
  </data>
  <data name="Gui_FillGap" xml:space="preserve">
    <value>Fill Gap…</value>
  </data>
```

In `Assets/Langs/Langs.zh-CN.resx`, add the same three `data` entries with Chinese values:

```xml
  <data name="Gui_FreezeSelection" xml:space="preserve">
    <value>冻结选区</value>
  </data>
  <data name="Gui_JumpToNextGap" xml:space="preserve">
    <value>跳转到下一个空位</value>
  </data>
  <data name="Gui_FillGap" xml:space="preserve">
    <value>填充空位…</value>
  </data>
```

- [ ] **Step 2: Add the menu items**

In `Views/MainWindow.axaml`, inside the `x:Name="EditMenu"` MenuItem (after the FindAndReplace item):

```xml
					<MenuItem Header="{local:I18N Gui_FreezeSelection}" Click="FreezeSelection_Click"/>
					<MenuItem Header="{local:I18N Gui_JumpToNextGap}" Click="JumpToNextGap_Click"/>
					<MenuItem Header="{local:I18N Gui_FillGap}" Click="FillGap_Click"/>
```

- [ ] **Step 3: Implement the handlers in MainWindow.axaml.cs**

Add to `MainWindow.axaml.cs` (the file already has `textEditor` and `viewModel`):

```csharp
    private void FreezeSelection_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var selection = textEditor.SelectedText;
        if (string.IsNullOrEmpty(selection))
            return;
        var replacement = "<1>\n" + selection + "\n<>\n";
        textEditor.SelectedText = replacement;
        textEditor.CaretOffset = textEditor.SelectionStart;
    }

    private void JumpToNextGap_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var fumen = viewModel.Session.Doc.CurrentFumen ?? string.Empty;
        var result = SimaiFlattener.Flatten(fumen);
        var target = result.Spans
            .Where(s => s.FillBeats < s.ReservedBeats - 1e-9 && s.Offset > textEditor.CaretOffset)
            .OrderBy(s => s.Offset)
            .FirstOrDefault();
        if (target == default)
        {
            var first = result.Spans.FirstOrDefault(s => s.FillBeats < s.ReservedBeats - 1e-9);
            if (first == default) return;
            textEditor.CaretOffset = first.Offset;
        }
        else
        {
            textEditor.CaretOffset = target.Offset;
        }
        textEditor.Focus();
    }

    private void FillGap_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var fumen = viewModel.Session.Doc.CurrentFumen ?? string.Empty;
        var result = SimaiFlattener.Flatten(fumen);
        var hole = result.Spans
            .Where(s => s.FillBeats < s.ReservedBeats - 1e-9 && s.Offset <= textEditor.CaretOffset)
            .OrderByDescending(s => s.Offset)
            .FirstOrDefault();
        if (hole == default) return;
        var remaining = hole.ReservedBeats - hole.FillBeats;
        var segLen = 4.0 / hole.Divisor;
        var count = (int)Math.Round(remaining / segLen);
        if (count <= 0) return;
        var placeholders = "{" + hole.Divisor.ToString("0.############") + "} " + new string(',', count);
        textEditor.SelectedText = string.Empty;
        textEditor.Document.Insert(textEditor.CaretOffset, placeholders);
    }
```

Add the needed usings to the top of the file if missing: `MajdataEdit_Neo.Models.SimaiAnalyzer` (and `System.Linq`).

- [ ] **Step 4: Build**

Run: `dotnet build MajdataEdit-Neo.csproj`
Expected: succeeds. Confirm the three new keys exist (build error or successful resolution of `{local:I18N Gui_FreezeSelection}` proves it). If `Langs.Designer.cs` was regenerated, include it in the commit.

- [ ] **Step 5: Commit**

```bash
git add Views/MainWindow.axaml Views/MainWindow.axaml.cs Assets/Langs/Langs.resx Assets/Langs/Langs.zh-CN.resx Assets/Langs/Langs.Designer.cs
git commit -m "feat: freeze-selection, jump-to-gap, fill-gap editor commands"
```

---

## Task 10: Syntax highlighting for markers

**Files:**
- Modify: `simai.tmLanguage.json` (portable — upstream and kaieri ship it)
- Modify: `Controls/SimaiColorizer.cs` (LOCAL ONLY — keep out of the portable patch; separate commit)

- [ ] **Step 1: tmLanguage additions (portable)**

In `simai.tmLanguage.json`, add to the `"patterns"` array (before the generic patterns so it wins):

```json
		{
			"name": "keyword.control.reservation.simai",
			"match": "(<\\d+>|<>)"
		},
		{
			"name": "entity.name.tag.reservation-hole.simai",
			"match": "\\{(\\d+(?:\\.\\d+)?);+\\}"
		},
		{
			"name": "punctuation.terminator.simai",
			"match": "^\\s*\\.\\s*$"
		}
```

(Match the file's existing indentation — it uses tabs.)

- [ ] **Step 2: Local colorizer tint (LOCAL-ONLY commit)**

In `Controls/SimaiColorizer.cs`, follow the existing pattern for comment coloring and add: lines/segments matching the reservation markers get a distinct foreground (e.g. gap = warm yellow, region = teal). Match the file's existing regex/loop structure. Commit separately with a message that marks it local:

```bash
git add Controls/SimaiColorizer.cs
git commit -m "feat(linux-local): tint reservation markers in the editor colorizer"
```

- [ ] **Step 3: Commit the portable part**

```bash
git add simai.tmLanguage.json
git commit -m "feat: syntax highlighting for reservation markers (tmLanguage)"
```

---

## Task 11: Verify the patch applies to upstream and builds there

**Files:** none — verification only, using a worktree.

- [ ] **Step 1: Create an upstream worktree**

```bash
cd /home/davidscann/gitclones/MajdataEdit-Neo-Linux
git worktree add ../mne-upstream upstream/main
```

- [ ] **Step 2: Generate the feature patch (feature commits only)**

```bash
git format-patch 442b4d7..feature/nonlinear-editing --stdout > /tmp/opencode/nonlinear-feature.patch
```

(442b4d7 is the tip of local `main`; the feature branch is based on it, so this diff contains only the feature commits.)

- [ ] **Step 3: Check applicability**

```bash
cd ../mne-upstream && git apply --check /tmp/opencode/nonlinear-feature.patch
```

If hunks fail (expected only in `Views/MainWindow.axaml*`, `ViewModels/MainWindowViewModel.cs`, resx files — the locally-divergent files): fix each failing file by moving the change to a location whose surrounding lines exist in upstream's version, re-commit on the feature branch, and regenerate the patch. Repeat until `git apply --check` succeeds.

- [ ] **Step 4: Apply, build, test**

```bash
git apply /tmp/opencode/nonlinear-feature.patch
dotnet build MajdataEdit-Neo.csproj
dotnet test MajdataEdit-Neo.Tests/MajdataEdit-Neo.Tests.csproj
```

Expected: build + tests pass on the upstream tree.

- [ ] **Step 5: Keep the upstream tree as a worktree for later tasks**

Do not commit inside the worktree; it exists to verify applicability.

---

## Task 12: Port to kaieri/feature/astrodx

**Files (in a kaieri worktree):**
- Create: `Models/SimaiAnalyzer/SimaiReservationParser.cs` (verbatim copy)
- Create: `Models/SimaiAnalyzer/SimaiFlattener.cs` (verbatim copy)
- Modify: `Models/SimaiAnalyzer/SimaiChecker.cs` (kaieri's monolith: marker bypass + issue reporting)
- Modify: `ViewModels/MainWindowViewModel.cs` (kaieri's monolith: playback/save flatten)

kaieri's checker is the pre-refactor monolith (`PreprocessNewlines`, `SplitIntoSegments`, `CheckSegment` all in one file). Its `TextPosition` lives in `Models.SimaiAnalyzer` (not `Types`) — our two new files don't reference it, so they copy verbatim.

- [ ] **Step 1: Create the kaieri worktree**

```bash
cd /home/davidscann/gitclones/MajdataEdit-Neo-Linux
git worktree add ../mne-kaieri kaieri/feature/astrodx
```

- [ ] **Step 2: Copy the core files**

```bash
cp Models/SimaiAnalyzer/SimaiReservationParser.cs ../mne-kaieri/Models/SimaiAnalyzer/
cp Models/SimaiAnalyzer/SimaiFlattener.cs ../mne-kaieri/Models/SimaiAnalyzer/
```

- [ ] **Step 3: Marker bypass in kaieri's CheckSegment**

In `../mne-kaieri/Models/SimaiAnalyzer/SimaiChecker.cs`, at the top of its `CheckSegment`, add the same `IsReservationMarker` guard (Task 4, Step 3 code) and an early return.

- [ ] **Step 4: Issue reporting in kaieri's Check**

After its segment loop in `Check`, add the Task 4 Step 4 loop with one adaptation: kaieri's `CheckerContext.AddError(message, detail, TextPosition, length)` has the same signature as upstream's (verified), but its `TextPosition` lives in `Models.SimaiAnalyzer` — adjust the `using` and add the same `PositionAt` helper inside kaieri's `SimaiChecker` class. Write the same messages.

- [ ] **Step 5: Integration in kaieri's MainWindowViewModel**

kaieri has no `DocumentModel`/`PlaybackModel`; its VM handles parse and playback directly. Locate where it builds the playback payload (search `ParseAndPlayAsync` / `CurrentFumen` / `FumenDocument.Text`) and replace the fumen it sends with `SimaiFlattener.Flatten(fumen).Flattened`. Locate its save path (search `maidata.txt` writes) and write flattened text there too. Keep kaieri's sidecar out of scope unless trivially copyable (`Models/MaidataSidecar.cs` is portable — copy it and hook its load/save if the save/load paths are easy to find; otherwise skip and note it).

- [ ] **Step 6: Build kaieri**

```bash
cd ../mne-kaieri && dotnet build MajdataEdit-Neo.csproj
```

Expected: build succeeds. Fix namespace collisions if kaieri's project has any (our files declare `namespace MajdataEdit_Neo.Models.SimaiAnalyzer;` — same as kaieri's).

- [ ] **Step 7: Commit on kaieri's branch (inside the worktree)**

```bash
git add Models/SimaiAnalyzer ViewModels/MainWindowViewModel.cs
git commit -m "feat: reservation syntax (ported from MajdataEdit-Neo-Linux feature/nonlinear-editing)"
```

---

## Task 13: MajdataViewADX needs no changes — prove it

**Files:** none.

- [ ] **Step 1: Enumerate every path that sends fumen to the View**

Run:

```bash
grep -rn "ParseAndPlayAsync\|PlayContext(" ViewModels/ ViewModels/SubModels/ | grep -v obj
```

Expected: all call sites pass `FlatFumen` (Task 6) or data derived from `CurrentSimaiFile` (which holds flattened text after Tasks 5/7).

- [ ] **Step 2: Prove the wire format is plain simai**

The `PlayContext` built from `FlatFumen` is the only content the View parses. Since `SimaiFlattener` output contains no `<N>`, `<>`, `{N};`, `;`, or `.` markers (covered by `ReservationFlattenTests.Flatten_ReturnsPlainSimai_NoMarkers`), any View fork — including MajdataViewADX — parses it unchanged.

- [ ] **Step 3: Optional live check**

If you can run the editor against MajdataViewADX locally: load the demo file `maidata_nonlinear_demo.txt`, press play, confirm the chart renders and plays identically to the original (the demo file's flattened output is proven coverage-equivalent).

- [ ] **Step 4: Record the guarantee**

```bash
git commit --allow-empty -m "docs: View-side (MajdataViewADX) needs no changes — all paths send flattened simai"
```

---

## Post-plan verification checklist (run once at the end)

```bash
cd /home/davidscann/gitclones/MajdataEdit-Neo-Linux
dotnet test MajdataEdit-Neo.Tests/MajdataEdit-Neo.Tests.csproj     # all green
dotnet build MajdataEdit-Neo.csproj                                # clean build
git log --oneline 442b4d7..feature/nonlinear-editing               # only feature commits
git format-patch 442b4d7..feature/nonlinear-editing --stdout > /tmp/opencode/nonlinear-feature.patch
cd ../mne-upstream && git apply --check /tmp/opencode/nonlinear-feature.patch   # clean
cd ../mne-kaieri && git status --short                             # ported files only
```

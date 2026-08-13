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

/// <summary>
/// One emitted segment's source span (in the marked text) mapped to its emitted
/// span (in the flattened text). Used to translate editor caret positions between
/// the two coordinate spaces.
/// </summary>
public readonly record struct ReservationMapPoint(
    int MarkedStart, int MarkedLength, int FlatStart, int FlatLength);

public readonly record struct ReservationResult(
    string Flattened,
    IReadOnlyList<ReservationIssue> Issues,
    IReadOnlyList<ReservationSpan> Spans,
    IReadOnlyList<ReservationMapPoint> PositionMap);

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

    private readonly record struct Slot(double Div, string Text, int Offset, int Length, bool Explicit);

    public static ReservationResult Parse(string source)
    {
        if (string.IsNullOrEmpty(source))
            return new ReservationResult(string.Empty, Array.Empty<ReservationIssue>(), Array.Empty<ReservationSpan>(), Array.Empty<ReservationMapPoint>());

        if (source[0] == '\uFEFF')
            source = source[1..];

        // Plain simai (no reservation markers) is identity: return it verbatim so
        // loading/playing an unmarked chart never re-emits or drops definitions.
        if (!ContainsReservationMarkers(source))
            return new ReservationResult(source, Array.Empty<ReservationIssue>(), Array.Empty<ReservationSpan>(), Array.Empty<ReservationMapPoint>());

        var output = new StringBuilder();
        var issues = new List<ReservationIssue>();
        var spans = new List<ReservationSpan>();
        var positionMap = new List<ReservationMapPoint>();
        var curLine = new StringBuilder();
        var div = 4.0;
        var outDiv = 4.0;
        Hole? hole = null;
        var regions = new List<Region>();

        void FlushLine()
        {
            if (curLine.Length == 0)
                return;
            output.Append(curLine).Append('\n');
            curLine.Clear();
        }

        // Emits a segment. markedOffset/markedLength describe the segment's span in
        // the marked source; when emitted (not a hole fill being deferred), a map
        // point is recorded so caret positions can be translated marked -> flat.
        void Emit(double d, string text, bool explicitDiv, int markedOffset = -1, int markedLength = -1)
        {
            if (regions.Count > 0)
                regions[^1].Beats += 4.0 / d;
            if (hole is not null)
                return; // fills are collected, not emitted; emitted at close

            var flatStart = output.Length + curLine.Length;
            if (explicitDiv || Math.Abs(d - outDiv) > 1e-9)
            {
                curLine.Append('{').Append(d.ToString("0.############")).Append('}').Append(' ');
                outDiv = d;
            }
            curLine.Append(text).Append(',');
            var flatLength = output.Length + curLine.Length - flatStart;

            if (markedOffset >= 0)
                positionMap.Add(new ReservationMapPoint(markedOffset, Math.Max(markedLength, 1), flatStart, flatLength));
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
            var trailingComment = string.Empty;
            var commentIdx = line.IndexOf("||", StringComparison.Ordinal);
            if (commentIdx >= 0)
            {
                content = line[..commentIdx];
                trailingComment = line[commentIdx..];
            }
            var trimmed = content.Trim();
            if (trimmed.Length == 0)
            {
                i = lineEnd;
                continue;
            }
            if (trimmed.StartsWith("||"))
            {
                output.Append(line).Append('\n');
                i = lineEnd;
                continue;
            }
            if (trimmed[0] == '&')
            {
                output.Append(line).Append('\n');
                i = lineEnd;
                continue;
            }
            if (IsStandaloneBpmDefinition(trimmed))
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
                var isDanglingField = isDangling && fi == fields.Count - 1;
                var t = text.Trim();
                var spanLen = off + len < content.Length && content[off + len] == ',' ? len + 1 : len;

                if (t.Length == 0)
                {
                    if (isDanglingField)
                        continue;
                    if (hole is not null)
                        hole.Fill.Add(new Slot(div, string.Empty, baseOffset + off, spanLen, false));
                    else
                        Emit(div, string.Empty, false, baseOffset + off, spanLen);
                    continue;
                }

                if (t == "E" && isDanglingField)
                {
                    FlushLine();
                    output.Append('E').Append('\n');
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
                    CloseRegion();
                    continue;
                }

                if (t.Length >= 2 && t[0] == '<' && t[^1] == '>')
                {
                    var inner = t.AsSpan(1, t.Length - 2).Trim();
                    if (inner.Length == 0)
                    {
                        // "< >" with whitespace: treat like "<>" (close)
                        if (regions.Count == 0)
                        {
                            issues.Add(new ReservationIssue(ReservationIssueKind.StrayRegionClose, baseOffset + off, len, 0, 0));
                            continue;
                        }
                        CloseRegion();
                        continue;
                    }
                    if (int.TryParse(inner, out var regionBar) && regionBar > 0)
                    {
                        if (hole is not null)
                            issues.Add(new ReservationIssue(ReservationIssueKind.RegionInHole, baseOffset + off, len, 0, 0));
                        else if (regions.Count > 0)
                            issues.Add(new ReservationIssue(ReservationIssueKind.RegionInRegion, baseOffset + off, len, 0, 0));
                        else
                            regions.Add(new Region { Beats = 0, OpenOffset = baseOffset + off });
                        continue;
                    }
                    // Not a region marker: HS/SV speed definitions are valid simai.
                    if (!t.StartsWith("<HS", StringComparison.Ordinal) &&
                        !t.StartsWith("<SV", StringComparison.Ordinal))
                        issues.Add(new ReservationIssue(ReservationIssueKind.BadRegionMarker, baseOffset + off, len, 0, 0));
                    continue;
                }

                if (t.Length > 2 && t[0] == '<')
                {
                    if (!t.StartsWith("<HS", StringComparison.Ordinal) &&
                        !t.StartsWith("<SV", StringComparison.Ordinal))
                        issues.Add(new ReservationIssue(ReservationIssueKind.BadRegionMarker, baseOffset + off, len, 0, 0));
                    continue;
                }

                var defMatch = DefRegex().Match(t);
                if (defMatch.Success && defMatch.Index == 0)
                {
                    var n = double.Parse(defMatch.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                    var rest = t[(defMatch.Groups[1].Length + 2)..];
                    var semis = rest.Trim();
                    if (rest.Length > 0 && semis.Length > 0 && AllSemicolons(semis))
                    {
                        var prev = div;
                        div = n;
                        OpenOrExtendHole(n, prev, semis.Length, baseOffset + off, len);
                        continue;
                    }
                    div = n;
                    if (isDanglingField)
                        continue; // MajSimai drops content after the last comma with no trailing comma
                    if (rest.Length == 0)
                    {
                        // def-only field followed by a comma: an empty segment at the new divisor
                        if (hole is not null)
                            hole.Fill.Add(new Slot(n, string.Empty, baseOffset + off, spanLen, true));
                        else
                            Emit(n, string.Empty, true, baseOffset + off, spanLen);
                    }
                    else
                    {
                        if (hole is not null)
                            hole.Fill.Add(new Slot(n, rest.Trim(), baseOffset + off, spanLen, true));
                        else
                            Emit(n, rest.Trim(), true, baseOffset + off, spanLen);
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
                    {
                        hole.ReservedBeats += t.Length * 4.0 / div;
                        hole.Divisor = div;
                    }
                    continue;
                }

                if (isDanglingField)
                    continue; // MajSimai drops the dangling tail

                if (hole is not null)
                    hole.Fill.Add(new Slot(div, t, baseOffset + off, spanLen, false));
                else
                    Emit(div, t, false, baseOffset + off, spanLen);
            }

            if (trailingComment.Length > 0)
            {
                if (curLine.Length > 0)
                    curLine.Append(' ').Append(trailingComment);
                else
                    curLine.Append(trailingComment);
            }
            FlushLine();
            i = lineEnd;
        }

        if (hole is not null)
            issues.Add(new ReservationIssue(ReservationIssueKind.UnclosedHole, hole.StartOffset, Math.Max(hole.MarkerLength, 1), 0, hole.ReservedBeats));
        foreach (var reg in regions)
            issues.Add(new ReservationIssue(ReservationIssueKind.UnclosedRegion, reg.OpenOffset, 1, 0, 0));

        return new ReservationResult(output.ToString(), issues, spans, positionMap);

        void CloseRegion()
        {
            var reg = regions[^1];
            regions.RemoveAt(regions.Count - 1);
            // A region always occupies whole bars: content that spills into the
            // next bar reserves that entire bar too. Pad silence from the actual
            // content length up to the next bar boundary (4 beats). An empty or
            // sub-bar region still reserves at least one bar.
            var bars = Math.Max(Math.Ceiling(reg.Beats / 4.0), 1.0);
            var remainder = bars * 4.0 - reg.Beats;
            if (remainder > 1e-9)
            {
                foreach (var chunk in Greedy(remainder))
                    Emit(chunk, string.Empty, false);
            }
        }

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
                    Emit(s.Div, s.Text, s.Explicit, s.Offset, s.Length);
                div = h.DivBefore;
            }
            else
            {
                foreach (var s in h.Fill)
                    Emit(s.Div, s.Text, s.Explicit, s.Offset, s.Length);
                outDiv = -1.0; // force the first remainder chunk to re-declare its divisor
                foreach (var chunk in Greedy(h.ReservedBeats - fillBeats))
                    Emit(chunk, string.Empty, false);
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
            {
                hole.ReservedBeats += semis * 4.0 / n;
                hole.Divisor = n;
            }
        }
    }

    private static bool IsStandaloneBpmDefinition(string trimmed)
    {
        if (trimmed.Length < 2 || trimmed[0] != '(' || trimmed[^1] != ')')
            return false;
        var inner = trimmed.AsSpan(1, trimmed.Length - 2);
        if (inner.IsEmpty || inner.IsWhiteSpace())
            return false;
        foreach (var c in inner)
        {
            if (!(char.IsDigit(c) || c == '.' || c == '+' || c == '-' || c == ' ' || c == '\t'))
                return false;
        }
        return true;
    }

    private static bool ContainsReservationMarkers(string source)
    {
        // ';' is the unambiguous reservation marker (never valid in plain simai).
        if (source.IndexOf(';') >= 0)
            return true;

        for (var i = 0; i < source.Length; i++)
        {
            var c = source[i];
            if (c == '<')
            {
                // Region markers are '<>' or '<' followed by (optional whitespace
                // and) a digit or '>'. '<HS*'/ '<SV*' (valid simai) must NOT be
                // treated as markers.
                var j = i + 1;
                while (j < source.Length && char.IsWhiteSpace(source[j])) j++;
                if (j < source.Length && (source[j] == '>' || char.IsDigit(source[j])))
                    return true;
            }
            else if (c == '.')
            {
                // A standalone period segment is a stray-close marker (and an error),
                // but a decimal point inside a note/definition is not.
                if (IsStandalonePeriod(source, i))
                    return true;
            }
        }
        return false;
    }

    private static bool IsStandalonePeriod(string source, int index)
    {
        var j = index - 1;
        while (j >= 0 && char.IsWhiteSpace(source[j])) j--;
        if (j >= 0 && source[j] != ',') return false;

        var k = index + 1;
        while (k < source.Length && char.IsWhiteSpace(source[k])) k++;
        if (k < source.Length && source[k] != ',') return false;

        return true;
    }

    private static bool AllSemicolons(string s)
    {
        if (s.Length == 0) return false;
        foreach (var c in s)
            if (c != ';')
                return false;
        return true;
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

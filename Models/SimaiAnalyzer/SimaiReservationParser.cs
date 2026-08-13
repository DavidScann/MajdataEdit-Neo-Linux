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

    private readonly record struct Slot(double Div, string Text, int Offset, int Length, bool Explicit);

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
            output.Append(curLine).Append('\n');
            curLine.Clear();
        }

        void Emit(double d, string text, bool explicitDiv)
        {
            if (regions.Count > 0)
                regions[^1].Beats += 4.0 / d;
            if (hole is not null)
                return; // fills are collected, not emitted; emitted at close
            if (explicitDiv || Math.Abs(d - outDiv) > 1e-9)
            {
                curLine.Append('{').Append(d.ToString("0.############")).Append('}').Append(' ');
                outDiv = d;
            }
            curLine.Append(text).Append(',');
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
                        Emit(div, string.Empty, false);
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
                            Emit(chunk, string.Empty, false);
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
                    if (isDanglingField)
                        continue; // MajSimai drops content after the last comma with no trailing comma
                    if (rest.Length == 0)
                    {
                        // def-only field followed by a comma: an empty segment at the new divisor
                        if (hole is not null)
                            hole.Fill.Add(new Slot(n, string.Empty, baseOffset + off, spanLen, true));
                        else
                            Emit(n, string.Empty, true);
                    }
                    else
                    {
                        if (hole is not null)
                            hole.Fill.Add(new Slot(n, rest.Trim(), baseOffset + off, spanLen, true));
                        else
                            Emit(n, rest.Trim(), true);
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
                    Emit(div, t, false);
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
                    Emit(s.Div, s.Text, s.Explicit);
                div = h.DivBefore;
            }
            else
            {
                foreach (var s in h.Fill)
                    Emit(s.Div, s.Text, s.Explicit);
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

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace MajdataEdit_Neo.Models.SimaiAnalyzer;

/// <summary>
/// One comma-delimited segment of marked simai with its timeline beat span.
/// Offsets are into the marked source; BeatStart is cumulative from the chart
/// start; Beats is the segment's duration.
/// </summary>
public readonly record struct SimaiBeatSegment(
    int Offset, int Length, double BeatStart, double Beats, double Divisor, bool IsEmpty);

/// <summary>
/// Beat-position map of the marked source plus the Freeze Selection algorithm.
/// Walks the text the same way SimaiReservationParser does (line-based,
/// comment-aware), tracking the divisor in effect, and records each comma
/// segment's marked span and beat span.
/// </summary>
public static class SimaiBeatMap
{
    public static IReadOnlyList<SimaiBeatSegment> Walk(string source)
    {
        var result = new List<SimaiBeatSegment>();
        if (string.IsNullOrEmpty(source))
            return result;
        if (source[0] == '\uFEFF')
            source = source[1..];

        var defRegex = DefRegex();
        double div = 4.0;
        double beats = 0.0;

        int i = 0;
        while (i < source.Length)
        {
            var c = source[i];
            if (c == '\r') { i++; continue; }
            if (c == '\n') { i++; continue; }

            if (c == '|' && i + 1 < source.Length && source[i + 1] == '|')
            {
                while (i < source.Length && source[i] != '\n') i++;
                continue;
            }

            var lineEnd = source.IndexOf('\n', i);
            if (lineEnd == -1) lineEnd = source.Length;
            var line = source[i..lineEnd];
            var content = line;
            var commentIdx = line.IndexOf("||", StringComparison.Ordinal);
            if (commentIdx >= 0)
                content = line[..commentIdx];
            content = content.TrimEnd('\r');
            var trimmed = content.Trim();
            if (trimmed.Length == 0)
            {
                i = lineEnd;
                continue;
            }
            if (trimmed.StartsWith("||") || trimmed[0] == '&')
            {
                i = lineEnd;
                continue;
            }
            // Standalone BPM change line: no segments.
            if (trimmed.Length >= 2 && trimmed[0] == '(' && trimmed[^1] == ')')
            {
                i = lineEnd;
                continue;
            }

            var fields = SplitFields(content);
            var isDangling = !content.EndsWith(',');
            for (var fi = 0; fi < fields.Count; fi++)
            {
                var (text, off, len) = fields[fi];
                var t = text.Trim();
                var isDanglingField = isDangling && fi == fields.Count - 1;
                var spanLen = off + len < content.Length && content[off + len] == ',' ? len + 1 : len;

                if (t.Length == 0)
                {
                    if (isDanglingField) continue;
                    result.Add(new SimaiBeatSegment(i + off, spanLen, beats, 4.0 / div, div, true));
                    beats += 4.0 / div;
                    continue;
                }

                if (t == "." || t == "<>" || AllSemicolons(t))
                    continue;

                if (t.StartsWith("<HS", StringComparison.Ordinal) ||
                    t.StartsWith("<SV", StringComparison.Ordinal))
                {
                    // Speed definitions may carry an embedded beat def and notes.
                    UpdateDivisorFromEmbedded(defRegex, t, ref div);
                    if (isDanglingField) continue;
                    var isEmpty = t.EndsWith('>');
                    result.Add(new SimaiBeatSegment(i + off, spanLen, beats, 4.0 / div, div, isEmpty));
                    beats += 4.0 / div;
                    continue;
                }

                if (t[0] == '<')
                {
                    // Region markers (<N>) and unknown angle tokens: no beats.
                    continue;
                }

                var defMatch = defRegex.Match(t);
                if (defMatch.Success && defMatch.Index == 0)
                {
                    var n = double.Parse(defMatch.Groups[1].Value, CultureInfo.InvariantCulture);
                    div = n;
                    var rest = t[(defMatch.Groups[1].Length + 2)..];
                    var semis = rest.Trim();
                    if (rest.Length > 0 && semis.Length > 0 && AllSemicolons(semis))
                        continue; // hole marker: reserves its own space
                    if (isDanglingField)
                        continue;
                    var isEmpty = rest.Trim().Length == 0;
                    result.Add(new SimaiBeatSegment(i + off, spanLen, beats, 4.0 / div, div, isEmpty));
                    beats += 4.0 / div;
                    continue;
                }

                if (isDanglingField)
                    continue;

                // Plain or leading-definition field: parse an embedded beat def.
                var fieldDiv = div;
                UpdateDivisorFromEmbedded(defRegex, t, ref fieldDiv);
                div = fieldDiv;
                result.Add(new SimaiBeatSegment(i + off, spanLen, beats, 4.0 / fieldDiv, fieldDiv, false));
                beats += 4.0 / fieldDiv;
            }

            i = lineEnd;
        }

        return result;
    }

    /// <summary>
    /// Builds the freeze replacement for the selection [selStart, selEnd) in the
    /// marked source. Returns the replacement text and the effective range it
    /// replaces (snapped to whole segments). Behavior:
    ///   - whole-section silence -> fillable hole (semicolons)
    ///   - bar-aligned whole bars -> &lt;N&gt;...&lt;&gt; region
    ///   - anything else -> a hole pre-filled with the selection
    /// </summary>
    public static string FreezeSelection(string source, int selStart, int selEnd, out int effStart, out int effEnd)
    {
        effStart = selStart;
        effEnd = selEnd;
        if (string.IsNullOrEmpty(source) || selEnd <= selStart || selStart < 0 || selEnd > source.Length)
            return string.Empty;

        var selText = source[selStart..selEnd];
        var rawWrap = "<1>\n" + selText + "\n<>\n";

        // Reservation markers inside the selection: freeze verbatim (rare path).
        if (selText.Contains(';') || selText.Contains('<') || ContainsStandalonePeriod(selText))
            return rawWrap;

        var segments = Walk(source);
        if (segments.Count == 0)
            return rawWrap;

        // Snap the effective range to whole segments intersecting the selection.
        var first = segments.FirstOrDefault(s => s.Offset <= selStart && selStart < s.Offset + s.Length);
        if (first == default)
            first = segments.FirstOrDefault(s => s.Offset >= selStart);
        var last = segments.LastOrDefault(s => s.Offset <= selEnd - 1 && selEnd - 1 < s.Offset + s.Length);
        if (last == default)
            last = segments.LastOrDefault(s => s.Offset < selEnd);
        if (first == default || last == default || last.Offset < first.Offset)
            return rawWrap;

        var snapStart = first.Offset;
        var snapEnd = last.Offset + last.Length;
        var range = new List<SimaiBeatSegment>();
        foreach (var s in segments)
        {
            if (s.Offset >= snapStart && s.Offset + s.Length <= snapEnd)
                range.Add(s);
        }
        if (range.Count == 0)
            return rawWrap;

        effStart = snapStart;
        effEnd = snapEnd;
        var selContent = source[effStart..effEnd];
        var beats = range.Sum(s => s.Beats);
        var isSilence = range.All(s => s.IsEmpty);
        var trailingDiv = range[^1].Divisor;

        // 1) Whole section of silence -> fillable hole.
        if (isSilence)
            return BuildHoleMarker(range) + "\n.\n" + DivisorLine(trailingDiv);

        // 2) Bar-aligned whole bars -> region syntax.
        var startBeat = first.BeatStart;
        var barAligned = Math.Abs(startBeat % 4.0) < 1e-9 &&
                         Math.Abs(beats % 4.0) < 1e-9 && beats > 0;
        if (barAligned)
        {
            var barNumber = (int)Math.Round(startBeat / 4.0) + 1;
            return "<" + barNumber + ">\n" + EnsureTrailingComma(selContent) + "\n<>\n";
        }

        // 3) Arbitrary section -> hole pre-filled with the selection. Reserved
        // beats equal the selection beats exactly, so nothing after it moves.
        var fill = EnsureTrailingComma(selContent);
        var trimmedFill = fill.TrimStart();
        if (trimmedFill.Length > 0 && trimmedFill[0] != '{' && trimmedFill[0] != '(' && trimmedFill[0] != '<')
            fill = "{" + first.Divisor.ToString("0.############") + "} " + fill;
        return BuildHoleMarker(range) + "\n" + fill + "\n.\n" + DivisorLine(trailingDiv);
    }

    private static string DivisorLine(double divisor) =>
        "{" + divisor.ToString("0.############") + "}\n";

    /// <summary>
    /// Groups segments by divisor into comma-joined stacked hole marker fields,
    /// e.g. "{4};;,{16};;;;," — each {N};...; is its own field so the parser
    /// opens and extends the same hole. Exact for any positive divisor.
    /// </summary>
    public static string BuildHoleMarker(IReadOnlyList<SimaiBeatSegment> segments)
    {
        var sb = new StringBuilder();
        var idx = 0;
        while (idx < segments.Count)
        {
            var d = segments[idx].Divisor;
            var count = 0;
            while (idx < segments.Count && Math.Abs(segments[idx].Divisor - d) < 1e-9)
            {
                count++;
                idx++;
            }
            sb.Append('{').Append(d.ToString("0.############")).Append('}').Append(';', count).Append(',');
        }
        return sb.ToString();
    }

    private static void UpdateDivisorFromEmbedded(Regex defRegex, string field, ref double div)
    {
        var brace = field.IndexOf('{');
        if (brace < 0) return;
        var match = defRegex.Match(field[brace..]);
        if (!match.Success) return;
        var parsed = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        if (parsed > 0)
            div = parsed;
    }

    private static string EnsureTrailingComma(string text)
    {
        var trimmed = text.TrimEnd();
        if (trimmed.Length == 0) return ",";
        return trimmed.EndsWith(',') ? trimmed : trimmed + ",";
    }

    private static bool ContainsStandalonePeriod(string text)
    {
        foreach (var field in text.Split(','))
        {
            if (field.Trim() == ".")
                return true;
        }
        return false;
    }

    private static bool AllSemicolons(string s)
    {
        if (s.Length == 0) return false;
        foreach (var c in s)
            if (c != ';')
                return false;
        return true;
    }

    private static Regex DefRegex() => new(@"^\{(\d+(?:\.\d+)?)\}");

    private static List<(string, int, int)> SplitFields(string content)
    {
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
}

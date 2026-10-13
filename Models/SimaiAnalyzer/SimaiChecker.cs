using System;
using System.Collections.Generic;
using System.Linq;
using MajdataEdit_Neo.Types.SimaiAnalyzer;

namespace MajdataEdit_Neo.Models.SimaiAnalyzer;

/// <summary>
/// simai 谱面语法校验的公开入口。本身只做流水线编排，各阶段实现见：
/// <list type="bullet">
/// <item><see cref="SimaiTokenizer"/>：清洗文本、切 segment、span 文本工具</item>
/// <item><see cref="SimaiDefinitionChecker"/>：BPM/Beat/HSpeed/SVeloc 定义语法 + segment 分发</item>
/// <item><see cref="SimaiNoteAnalyzer"/>：note 的解析与校验（含 slide 路径）</item>
/// <item><see cref="SimaiSymbols"/>：全部符号常量与冲突规则（加新标记改这里）</item>
/// </list>
/// </summary>
public static class SimaiChecker
{
    public static IReadOnlyList<SimaiDiagnostic> Check(string fumen)
    {
        // Reservation syntax is checked first, on the marked source (where markers
        // are standalone segments and may be separated by newlines). Then the rest
        // of the checker runs on the flattened (plain simai) text, so the note
        // analyzer never sees the markers.
        return Check(fumen, SimaiReservationParser.Parse(fumen));
    }

    /// <summary>
    /// Check with a precomputed flatten result. Prefer this when the caller
    /// already flattened <paramref name="fumen"/> (e.g. the typing pipeline),
    /// so the reservation parse runs once per analysis instead of twice.
    /// <paramref name="reservation"/> must be the parse of <paramref name="fumen"/>.
    /// </summary>
    public static IReadOnlyList<SimaiDiagnostic> Check(string fumen, ReservationResult reservation)
    {
        var context = new CheckerContext(fumen);
        var plainFumen = reservation.Flattened;

        var (cleanedFumen, positionMap, newlines) = SimaiTokenizer.PreprocessNewlines(plainFumen, context);
        SimaiTokenizer.CheckNewlinePositions(plainFumen, newlines, context);

        var segments = SimaiTokenizer.SplitIntoSegments(cleanedFumen, positionMap, context);

        for (var i = 0; i < segments.Count; i++)
        {
            SimaiDefinitionChecker.CheckSegment(context, segments[i]);
        }

        // Ordinary diagnostics above were computed on the flattened text; snapshot
        // them and translate positions back to the marked source before appending
        // reservation issues (which already carry marked positions).
        var ordinaryDiagnosticsCount = context.Diagnostics.Count;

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

        // Ordinary diagnostics were computed on the flattened text; translate
        // their positions back to the marked source so underlines land correctly.
        if (reservation.PositionMap.Count > 0)
        {
            for (var d = 0; d < ordinaryDiagnosticsCount; d++)
            {
                var diag = context.Diagnostics[d];
                var flatOffset = diag.PositionStart.Absolute;
                var markedOffset = MapFlatToMarked(reservation, flatOffset);
                if (markedOffset != flatOffset)
                {
                    context.Diagnostics[d] = new SimaiDiagnostic(
                        diag.Severity, diag.Message, diag.Detail,
                        PositionAt(fumen, markedOffset), diag.Length);
                }
            }
        }

        return context.Diagnostics;
    }

    private static int MapFlatToMarked(ReservationResult reservation, int flatOffset)
    {
        // Snap to the marked START of the containing emitted segment. Diagnostics
        // underline whole segments, so interpolating within the segment would skew
        // positions by re-declared divisor prefixes.
        foreach (var point in reservation.PositionMap)
        {
            if (flatOffset >= point.FlatStart && flatOffset < point.FlatStart + point.FlatLength)
                return point.MarkedStart;
        }
        return flatOffset;
    }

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
}

/// <summary>
/// 一次 Check 调用的共享上下文：累积诊断、记录是否已见过 BPM 定义。
/// </summary>
internal class CheckerContext
{
    public string Source { get; }
    public List<SimaiDiagnostic> Diagnostics { get; } = new();
    public bool HasBpmDefinition { get; set; }

    public CheckerContext(string source)
    {
        Source = source;
    }

    public void AddError(string message, string detail, TextPosition start, int length)
    {
        Diagnostics.Add(new SimaiDiagnostic(Severity.Error, message, detail, start, length));
    }

    public void AddWarning(string message, string detail, TextPosition start, int length)
    {
        Diagnostics.Add(new SimaiDiagnostic(Severity.Warning, message, detail, start, length));
    }

    public void AddInfo(string message, string detail, TextPosition start, int length)
    {
        Diagnostics.Add(new SimaiDiagnostic(Severity.Info, message, detail, start, length));
    }
}

/// <summary>
/// 清洗后的谱面按逗号/空白切出的一个片段。
/// <see cref="Content"/> 指向清洗后字符串的内存切片，<see cref="StartPosition"/> 映射回原文位置。
/// </summary>
internal record struct ChartSegment(ReadOnlyMemory<char> Content, TextPosition StartPosition, int Length);

using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using System;
using System.Text.RegularExpressions;

namespace MajdataEdit_Neo.Controls;

/// <summary>
/// Fast syntax highlighter for simai charts. Replaces AvaloniaEdit.TextMate (whose
/// tokenizer blocked the UI thread and made typing unusable) with a synchronous,
/// per-line regex colorizer. Mirrors the match order and scopes of simai.tmLanguage.json.
/// </summary>
public sealed partial class SimaiColorizer : DocumentColorizingTransformer
{
    // Dark+ theme colors matching the TextMate scope colors previously used
    static readonly IBrush CommentBrush = Brush("#6A9955");
    static readonly IBrush KeywordBrush = Brush("#569CD6");
    static readonly IBrush ModifierBrush = Brush("#C586C0");
    static readonly IBrush FunctionBrush = Brush("#DCDCAA");
    static readonly IBrush TypeBrush = Brush("#4EC9B0");
    static readonly IBrush VariableBrush = Brush("#9CDCFE");
    static readonly IBrush NumericBrush = Brush("#B5CEA8");
    static readonly IBrush PunctuationBrush = Brush("#D4D4D4");
    static readonly IBrush ReservationGapBrush = Brush("#E5C07B");
    static readonly IBrush ReservationRegionBrush = Brush("#2AA198");

    static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));

    // Priority-ordered rules matching simai.tmLanguage.json's top-level pattern order;
    // ranges claimed by an earlier rule are skipped by later ones.
    static readonly (Regex Regex, Action<SimaiColorizer, Match> Color)[] Rules =
    {
        (CommentRegex(), (c, m) => c.Paint(m.Index, m.Length, CommentBrush)),
        (ReservationRegionRegex(), (c, m) => c.Paint(m.Index, m.Length, ReservationRegionBrush)),
        (ReservationHoleRegex(), (c, m) => c.Paint(m.Index, m.Length, ReservationGapBrush)),
        (ReservationTerminatorRegex(), (c, m) => c.Paint(m.Index, m.Length, ReservationGapBrush)),
        (EndMarkRegex(), (c, m) => c.Paint(m.Index, m.Length, KeywordBrush)),
        (HsModifierRegex(), (c, m) => c.Paint(m.Index, m.Length, ModifierBrush)),
        (BpmRegex(), (c, m) =>
        {
            c.Paint(m.Index, 1, PunctuationBrush);
            c.Paint(m.Groups[1].Index, m.Groups[1].Length, NumericBrush);
            c.Paint(m.Index + m.Length - 1, 1, PunctuationBrush);
        }),
        (MeasureRegex(), (c, m) =>
        {
            c.Paint(m.Index, 1, PunctuationBrush);
            c.Paint(m.Groups[1].Index, m.Groups[1].Length, FunctionBrush);
            c.Paint(m.Index + m.Length - 1, 1, PunctuationBrush);
        }),
        (SlideCodeStarRegex(), (c, m) => c.Paint(m.Index, m.Length, FunctionBrush)),
        (SlideCodeBreakRegex(), (c, m) => c.Paint(m.Index, m.Length, FunctionBrush)),
        (SlideCodeRegex(), (c, m) => c.Paint(m.Index, m.Length, FunctionBrush)),
        (SlideWithStarRegex(), (c, m) => c.Paint(m.Index, m.Length, FunctionBrush)),
        (SlideComplexRegex(), (c, m) => c.Paint(m.Index, m.Length, FunctionBrush)),
        (DurationRegex(), (c, m) =>
        {
            c.Paint(m.Index, 1, PunctuationBrush);
            if (m.Groups[2].Success)
            {
                c.Paint(m.Groups[1].Index, m.Groups[1].Length, NumericBrush);
                c.Paint(m.Groups[2].Index, m.Groups[2].Length, KeywordBrush);
                c.Paint(m.Groups[3].Index, m.Groups[3].Length, NumericBrush);
            }
            else
            {
                c.Paint(m.Groups[1].Index, m.Groups[1].Length, NumericBrush);
            }
            c.Paint(m.Index + m.Length - 1, 1, PunctuationBrush);
        }),
        (TouchHoldRegex(), (c, m) => c.Paint(m.Index, m.Length, TypeBrush)),
        (TouchRegex(), (c, m) => c.Paint(m.Index, m.Length, TypeBrush)),
        (HoldRegex(), (c, m) => c.Paint(m.Index, m.Length, TypeBrush)),
        (TapDoubleRegex(), (c, m) => c.Paint(m.Index, m.Length, VariableBrush)),
        (TapSingleRegex(), (c, m) => c.Paint(m.Index, m.Length, VariableBrush)),
        (EachSeparatorRegex(), (c, m) => c.Paint(m.Index, m.Length, KeywordBrush)),
        (PseudoEachRegex(), (c, m) => c.Paint(m.Index, m.Length, KeywordBrush)),
    };

    readonly bool[] _claimed = new bool[1 << 15];
    int _lineStart;

    protected override void ColorizeLine(DocumentLine line)
    {
        var text = CurrentContext.Document.GetText(line.Offset, line.Length);
        if (text.Length > _claimed.Length)
            return;

        Array.Clear(_claimed, 0, text.Length);
        _lineStart = line.Offset;

        foreach (var (regex, color) in Rules)
        {
            var matches = regex.Matches(text);
            for (var i = 0; i < matches.Count; i++)
            {
                var m = matches[i];
                if (OverlapsClaimed(m.Index, m.Length))
                    continue;
                Claim(m.Index, m.Length);
                color(this, m);
            }
        }
    }

    void Paint(int offset, int length, IBrush brush)
    {
        if (length <= 0) return;
        var start = _lineStart + offset;
        ChangeLinePart(start, start + length,
            element => element.TextRunProperties.SetForegroundBrush(brush));
    }

    bool OverlapsClaimed(int offset, int length)
    {
        for (var i = offset; i < offset + length; i++)
            if (_claimed[i])
                return true;
        return false;
    }

    void Claim(int offset, int length)
    {
        for (var i = offset; i < offset + length; i++)
            _claimed[i] = true;
    }

    [GeneratedRegex(@"\|\|.*$", RegexOptions.Compiled)]
    private static partial Regex CommentRegex();

    [GeneratedRegex(@"(<\d+>|<>)", RegexOptions.Compiled)]
    private static partial Regex ReservationRegionRegex();

    [GeneratedRegex(@"\{(\d+(?:\.\d+)?);+\}", RegexOptions.Compiled)]
    private static partial Regex ReservationHoleRegex();

    [GeneratedRegex(@"^\s*\.\s*$", RegexOptions.Compiled)]
    private static partial Regex ReservationTerminatorRegex();

    [GeneratedRegex(@"^E$", RegexOptions.Compiled)]
    private static partial Regex EndMarkRegex();

    [GeneratedRegex(@"<(?:HS|SV)\*-?[0-9]+\.?[0-9]*>", RegexOptions.Compiled)]
    private static partial Regex HsModifierRegex();

    [GeneratedRegex(@"\((-?[0-9]+\.?[0-9]*)\)", RegexOptions.Compiled)]
    private static partial Regex BpmRegex();

    [GeneratedRegex(@"\{(#?-?[0-9]+\.?[0-9]*)\}", RegexOptions.Compiled)]
    private static partial Regex MeasureRegex();

    [GeneratedRegex(@"\*(?:[ABCPQ][0-9]*)*K[1-8](\[[^\]]*\])?[bxm]*[!?@]?[bxm]*", RegexOptions.Compiled)]
    private static partial Regex SlideCodeStarRegex();

    [GeneratedRegex(@"b(?:[ABCPQ][0-9]*)*K[1-8](\[[^\]]*\])?[bxm]*[!?@]?[bxm]*", RegexOptions.Compiled)]
    private static partial Regex SlideCodeBreakRegex();

    [GeneratedRegex(@"[1-8]([ABCPQ][0-9]*)*K[1-8](\[[^\]]*\])?[bxm]*[!?@]?[bxm]*", RegexOptions.Compiled)]
    private static partial Regex SlideCodeRegex();

    [GeneratedRegex(@"\*([<>^\-qpwszvV][qp]?[1-8*]+)+(\[[^\]]*\])?[bxm]*[!?@]?[bxm]*", RegexOptions.Compiled)]
    private static partial Regex SlideWithStarRegex();

    [GeneratedRegex(@"[1-8*][bxm]*[!?@]?[bxm]*([<>^\-qpwszvV][qp]?[1-8*]+)+(\[[^\]]*\])?[bxm]*[!?@]?[bxm]*", RegexOptions.Compiled)]
    private static partial Regex SlideComplexRegex();

    [GeneratedRegex(@"\[(?:([0-9]+\.?[0-9]*)(:|##)([0-9]+\.?[0-9]*)|([0-9]+\.?[0-9]*))\]", RegexOptions.Compiled)]
    private static partial Regex DurationRegex();

    [GeneratedRegex(@"[ABCDE][1-8]?[bfxm]*h(\[[^\]]*\])?[bfxm]*", RegexOptions.Compiled)]
    private static partial Regex TouchHoldRegex();

    [GeneratedRegex(@"[ABCDE][1-8]?[bfxhm]*(\[[^\]]*\])?(?=[,/`\s<]|$)", RegexOptions.Compiled)]
    private static partial Regex TouchRegex();

    [GeneratedRegex(@"[1-8][1-8]?[bx!m]*h(\[[^\]]*\])?[bx!m]*", RegexOptions.Compiled)]
    private static partial Regex HoldRegex();

    [GeneratedRegex(@"[1-8][1-8]([bx!m](?![ABCPQ]))*(\$\$?)?(?=[,/`\s\[\{\(<h\-<>\^qpwszvV]|$)", RegexOptions.Compiled)]
    private static partial Regex TapDoubleRegex();

    [GeneratedRegex(@"[1-8]([bx!m](?![ABCPQ]))*(\$\$?)?(?=[,/`\s\[\{\(<h\-<>\^qpwszvV]|$)", RegexOptions.Compiled)]
    private static partial Regex TapSingleRegex();

    [GeneratedRegex(@"/", RegexOptions.Compiled)]
    private static partial Regex EachSeparatorRegex();

    [GeneratedRegex(@"`", RegexOptions.Compiled)]
    private static partial Regex PseudoEachRegex();
}

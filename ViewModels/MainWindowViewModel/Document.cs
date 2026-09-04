using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using MajdataEdit_Neo.Models.SimaiAnalyzer;
using MajdataEdit_Neo.Types;
using MajdataEdit_Neo.Types.SimaiAnalyzer;
using MajSimai;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataEdit_Neo.ViewModels;

/// <summary>
/// 谱面文档管理
/// </summary>
public partial class MainWindowViewModel
{
    public event EventHandler? FumenContentChanged;

    //------document state

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Level))]
    [NotifyPropertyChangedFor(nameof(Designer))]
    [NotifyPropertyChangedFor(nameof(Offset))]
    [NotifyPropertyChangedFor(nameof(IsLoaded))]
    [NotifyPropertyChangedFor(nameof(CurrentFumen))]
    public partial SimaiFile? CurrentSimaiFile { get; set; } = null;

    partial void OnCurrentSimaiFileChanged(SimaiFile? value) => RefreshFumenDocument();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Level))]
    [NotifyPropertyChangedFor(nameof(Designer))]
    [NotifyPropertyChangedFor(nameof(CurrentFumen))]
    public partial int SelectedDifficulty { get; set; } = 0;

    partial void OnSelectedDifficultyChanged(int value) => RefreshFumenDocument();

    [ObservableProperty]
    internal partial MutSimaiChartMetadata[] CurrentChartMetadata { get; set; } = new MutSimaiChartMetadata[7];

    [ObservableProperty]
    public partial SimaiChart CurrentChartData { get; set; } = SimaiChart.Empty;
    public TextDocument FumenDocument => _fumenDocument;

    //------editor state

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitleSuffix))]
    public partial bool IsSaved { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SimaiDiagnosticsCount))]
    public partial IReadOnlyList<SimaiDiagnostic> SimaiDiagnostics { get; set; }

    /// <summary>
    /// 当前谱面的 flatten 结果：标记语法编译为纯 simai。播放与保存使用此文本。
    /// </summary>
    public string FlatFumen => _flatFumen;

    /// <summary>
    /// Marked→flattened caret-position mapping for the current chart, so the ghost
    /// cursor and caret/timing mapping stay correct when reservation markers are
    /// stripped or hole fills are reordered during flattening.
    /// </summary>
    internal IReadOnlyList<ReservationMapPoint> FlatPositionMap { get; private set; } = Array.Empty<ReservationMapPoint>();

    [ObservableProperty]
    public partial List<(double, int, int)> Signatures { get; set; } = [(0, 4, 4)];

    //------internal state

    internal readonly TextDocument _fumenDocument = new();
    internal readonly Lock _fumenContentChangedSyncLock = new();
    string _flatFumen = string.Empty;
    readonly string[] _level = new string[7];
    float _offset = 0;

    public string OriginFumen { get; set; } = string.Empty;

    //------derived properties

    public bool IsLoaded => CurrentSimaiFile is not null;

    public int SimaiDiagnosticsCount =>
        SimaiDiagnostics?.Count(o => o.Severity == Severity.Error) ?? 0;

    /// <summary>
    /// 用于WindowTitle的后缀部分（标题 + 保存标记）
    /// </summary>
    public string WindowTitleSuffix
    {
        get
        {
            if (CurrentSimaiFile is null) return "";
            return $" - {CurrentSimaiFile.Title}" + (IsSaved ? "" : "*");
        }
    }


    public string CurrentFumen
    {
        get
        {
            if (CurrentSimaiFile is null)
                return string.Empty;
            return CurrentChartMetadata[SelectedDifficulty].Fumen;
        }
    }

    public float Offset
    {
        get
        {
            if (CurrentSimaiFile is null) return _offset;
            _offset = CurrentSimaiFile.Offset;
            return _offset;
        }
        set
        {
            if (CurrentSimaiFile is null) return;
            CurrentSimaiFile.Offset = value;
            SetProperty(ref _offset, value);
            OnPropertyChanged(nameof(CurrentSimaiFile));
        }
    }

    public string Level
    {
        get
        {
            if (CurrentSimaiFile is null || CurrentChartMetadata[SelectedDifficulty] is null) return "";
            _level[SelectedDifficulty] = CurrentChartMetadata[SelectedDifficulty].Level;
            return _level[SelectedDifficulty];
        }
        set
        {
            if (CurrentSimaiFile is null || CurrentChartMetadata[SelectedDifficulty] is null) return;
            CurrentChartMetadata[SelectedDifficulty].Level = value;
            Debug.WriteLine(SelectedDifficulty);
            SetProperty(ref _level[SelectedDifficulty], value);
            OnPropertyChanged(nameof(CurrentSimaiFile));
        }
    }

    public string Designer
    {
        get
        {
            if (CurrentSimaiFile is null || CurrentChartMetadata[SelectedDifficulty] is null) return "";
            var text = CurrentChartMetadata[SelectedDifficulty].Designer;
            if (text is null) return "";
            return text;
        }
        set
        {
            if (CurrentSimaiFile is null || CurrentChartMetadata[SelectedDifficulty] is null) return;
            var text = CurrentChartMetadata[SelectedDifficulty].Designer;
            if (text is null) return;
            SetProperty(ref text, value);
            CurrentChartMetadata[SelectedDifficulty].Designer = text;
            OnPropertyChanged(nameof(CurrentSimaiFile));
        }
    }

    /// <summary>
    /// IsFumenContextChanged 的行为：同时更新 IsSaved 和 AutoSave 的 IsFileChanged
    /// </summary>
    public bool IsFumenContextChanged
    {
        get => !IsSaved;
        set => IsSaved = !value;
    }

    //------initialization

    private void InitializeDocument()
    {
        for (var i = 0; i < 7; i++) CurrentChartMetadata[i] = new MutSimaiChartMetadata();
    }

    //------methods

    public void RefreshFumenDocument()
    {
        if (CurrentSimaiFile is null)
        {
            CurrentChartData = SimaiChart.Empty;
            if (_fumenDocument.Text != string.Empty)
            {
                _fumenDocument.Text = string.Empty;
                _fumenDocument.UndoStack.ClearAll();
            }
            OriginFumen = string.Empty;
            return;
        }

        var difficulty = SelectedDifficulty;
        var metadata = CurrentChartMetadata[difficulty];
        var fumenContent = metadata.Fumen ?? string.Empty;
        OriginFumen = fumenContent;
        RecomputeFlatFumen(fumenContent);
        CurrentChartData = string.IsNullOrEmpty(fumenContent)
            ? SimaiChart.Empty
            : CurrentSimaiFile.Charts[difficulty];

        if (_fumenDocument.Text != fumenContent)
        {
            _fumenDocument.Text = fumenContent;
            _fumenDocument.UndoStack.ClearAll();
        }
    }

    private void RecomputeFlatFumen(string fumenContent)
    {
        var result = SimaiFlattener.Flatten(fumenContent ?? string.Empty);
        _flatFumen = result.Flattened;
        FlatPositionMap = result.PositionMap;
    }

    /// <summary>
    /// Translates an editor caret offset in the marked source to the equivalent
    /// offset in the flattened (plain simai) text used for playback/parsing.
    /// </summary>
    public int MapMarkedOffsetToFlat(int markedOffset)
    {
        if (FlatPositionMap.Count == 0)
            return markedOffset;

        // Find the containing/nearest map points: last point whose marked start
        // is at-or-before the offset, and the next point after it.
        ReservationMapPoint? before = null;
        ReservationMapPoint? after = null;
        foreach (var point in FlatPositionMap)
        {
            if (point.MarkedStart <= markedOffset)
            {
                if (before is null || point.MarkedStart > before.Value.MarkedStart)
                    before = point;
            }
            else
            {
                after = point;
                break;
            }
        }
        if (before is null)
            return markedOffset;

        var b = before.Value;
        // Inside a mapped segment: interpolate within it.
        if (markedOffset < b.MarkedStart + b.MarkedLength)
            return b.FlatStart + (markedOffset - b.MarkedStart);

        // Between mapped spans (marker/silence gap): interpolate from the end of
        // the previous span to the start of the next span so the overlay stays
        // proportionally aligned across stripped marker runs.
        if (after is not null)
        {
            var a = after.Value;
            var bEnd = b.MarkedStart + b.MarkedLength;
            var bFlatEnd = b.FlatStart + b.FlatLength;
            var gapMarked = a.MarkedStart - bEnd;
            var gapFlat = a.FlatStart - bFlatEnd;
            if (gapMarked > 0 && gapFlat >= 0)
            {
                var t = (markedOffset - bEnd) / (double)gapMarked;
                return bFlatEnd + (int)Math.Round(t * gapFlat);
            }
        }

        // Past the last mapped segment: continue with a 1:1 delta.
        return b.FlatStart + b.FlatLength + (markedOffset - (b.MarkedStart + b.MarkedLength));
    }

    /// <summary>
    /// Translates a flattened-text offset (from parsed timings) back to the
    /// equivalent offset in the marked source, for timeline→editor seeking.
    /// </summary>
    public int MapFlatOffsetToMarked(int flatOffset)
    {
        if (FlatPositionMap.Count == 0)
            return flatOffset;

        var best = -1;
        foreach (var point in FlatPositionMap)
        {
            if (point.FlatStart <= flatOffset && point.FlatStart > best)
                best = point.FlatStart;
        }
        if (best < 0)
            return flatOffset;

        var map = FlatPositionMap.First(p => p.FlatStart == best);
        var within = Math.Clamp(flatOffset - map.FlatStart, 0, Math.Max(map.FlatLength - 1, 0));
        return map.MarkedStart + within;
    }

    /// <summary>
    /// Maps a marked-source selection [start, end) to chart-time seconds
    /// [startSec, endSec] using the parsed flat timings. Returns null when the
    /// selection covers no segments.
    /// </summary>
    public double[]? GetSelectionTimeRange(int selStart, int selEnd)
    {
        if (selEnd <= selStart) return null;
        var timings = CurrentChartData.CommaTimings;
        if (timings.Length == 0) return null;

        var flatStart = MapMarkedOffsetToFlat(selStart);
        var flatEnd = MapMarkedOffsetToFlat(selEnd);

        // Binary search: last timing at-or-before flatStart.
        var lo = 0;
        var hi = timings.Length - 1;
        var startIdx = 0;
        while (lo <= hi)
        {
            var mid = lo + ((hi - lo) >> 1);
            if (timings[mid].RawTextPosition <= flatStart)
            {
                startIdx = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        // Binary search: first timing at-or-after flatEnd.
        lo = 0;
        hi = timings.Length - 1;
        var endIdx = timings.Length - 1;
        while (lo <= hi)
        {
            var mid = lo + ((hi - lo) >> 1);
            if (timings[mid].RawTextPosition >= flatEnd)
            {
                endIdx = mid;
                hi = mid - 1;
            }
            else
            {
                lo = mid + 1;
            }
        }

        var startSec = timings[startIdx].Timing;
        var endSec = timings[endIdx].Timing;
        if (endSec <= startSec)
            return null;
        return [startSec, endSec];
    }

    /// <summary>
    /// Converts an absolute offset in the marked source to 1-based line/column
    /// for the AvaloniaEdit document.
    /// </summary>
    public (int Line, int Column) GetMarkedLineColumn(int markedOffset)
    {
        var fumen = CurrentFumen;
        if (string.IsNullOrEmpty(fumen))
            return (1, 1);

        var limit = Math.Clamp(markedOffset, 0, fumen.Length);
        var line = 1;
        var lineStart = 0;
        for (var i = 0; i < limit; i++)
        {
            if (fumen[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }
        return (line, limit - lineStart + 1);
    }

    public async Task SetFumenContent(string content)
    {
        var simaiFile = CurrentSimaiFile;
        if (simaiFile is null) return;
        content ??= string.Empty;

        var difficulty = SelectedDifficulty;
        var metadata = CurrentChartMetadata[difficulty];
        metadata.Fumen = content;

        // Flatten BEFORE publishing the chart so the marked text never leaks
        // into autosave/playback that observes CurrentSimaiFile.
        var flatResult = SimaiFlattener.Flatten(content);
        var flat = flatResult.Flattened;
        _flatFumen = flat;
        FlatPositionMap = flatResult.PositionMap;

        simaiFile.Charts[difficulty] = string.IsNullOrEmpty(content)
            ? SimaiChart.Empty
            : new SimaiChart(
                metadata.Level,
                metadata.Designer,
                flat,
                ReadOnlySpan<SimaiTimingPoint>.Empty,
                ReadOnlySpan<SimaiTimingPoint>.Empty);
        UpdateFumenContextChanged();

        if (string.IsNullOrEmpty(content))
        {
            if (ReferenceEquals(CurrentSimaiFile, simaiFile) && SelectedDifficulty == difficulty)
                CurrentChartData = SimaiChart.Empty;
            FumenContentChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        try
        {
            var data = await SimaiParser.ParseChartAsync(string.Empty, string.Empty, flat);

            if (!ReferenceEquals(CurrentSimaiFile, simaiFile) ||
                CurrentChartMetadata[difficulty].Fumen != content)
            {
                return;
            }

            simaiFile.Charts[difficulty] = data;
            if (SelectedDifficulty == difficulty)
                CurrentChartData = data;
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }

        FumenContentChanged?.Invoke(this, EventArgs.Empty);
    }

    public SimaiTimingPoint? GetNearestCommaTimingFromPos(int rawPosition)
    {
        var timings = CurrentChartData.CommaTimings;
        if (timings.Length == 0) return null;

        SimaiTimingPoint nearestTiming = timings[0];
        foreach (var timing in timings)
        {
            if (timing.RawTextPosition >= rawPosition)
            {
                nearestTiming = timing;
                break;
            }
        }
        return nearestTiming;
    }

    /// <summary>
    /// 检查fumen内容是否已变更
    /// </summary>
    public void UpdateFumenContextChanged()
    {
        lock (_fumenContentChangedSyncLock)
        {
            IsFumenContextChanged = OriginFumen != CurrentFumen;
        }
    }

    /// <summary>
    /// 标记为已保存
    /// </summary>
    public void MarkAsSaved()
    {
        lock (_fumenContentChangedSyncLock)
        {
            IsFumenContextChanged = false;
            OriginFumen = CurrentFumen;
        }
    }

    public void NotifySimaiFileChanged()
    {
        OnPropertyChanged(nameof(CurrentSimaiFile));
    }
}

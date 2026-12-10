using AvaloniaEdit.Document;
using Cimai;
using CommunityToolkit.Mvvm.ComponentModel;
using MajdataEdit_Neo.Models.SimaiAnalyzer;
using MajdataEdit_Neo.Types;
using MajdataEdit_Neo.Types.SimaiAnalyzer;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MajdataEdit_Neo.ViewModels;

/// <summary>
/// 谱面文档管理。所有字段都在 MaidataFile 上直接读写；Cimai 的 Chart 实例由
/// MaidataFile 自己保活，外部只通过 CurrentChart 这个引用观察 Chart span 源。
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
    public partial MaidataFile CurrentMaidata { get; set; } = MaidataFile.Empty;

    [ObservableProperty]
    public partial SimaiChart CurrentChart { get; set; } = SimaiChart.Empty;

    partial void OnCurrentMaidataChanged(MaidataFile oldValue, MaidataFile newValue)
    {
        RefreshFumenDocument();
        if (!ReferenceEquals(oldValue, newValue))
            oldValue.Dispose();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Level))]
    [NotifyPropertyChangedFor(nameof(Designer))]
    [NotifyPropertyChangedFor(nameof(CurrentFumen))]
    public partial int SelectedDifficulty { get; set; } = 0;

    partial void OnSelectedDifficultyChanged(int value) => RefreshFumenDocument();

    public TextDocument FumenDocument => _fumenDocument;

    //------editor state

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitleSuffix))]
    public partial bool IsSaved { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SimaiDiagnosticsCount))]
    public partial IReadOnlyList<SimaiDiagnostic> SimaiDiagnostics { get; set; } = Array.Empty<SimaiDiagnostic>();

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

    /// <summary>
    /// Last marked content the typing pipeline fully analyzed, with the file and
    /// difficulty it belonged to. A repeat call for the same triple skips all work.
    /// </summary>
    string _lastAnalysisContent = "";
    MaidataFile? _lastAnalysisFile;
    int _lastAnalysisDifficulty = -1;

    /// <summary>Flatten result for <see cref="_flatResultSource"/>; reused when the
    /// debounced analysis arrives for content <see cref="RefreshFumenDocument"/>
    /// already flattened synchronously (file open / difficulty switch).</summary>
    string _flatResultSource = "";
    ReservationResult _lastFlatResult;

    public string OriginFumen { get; set; } = string.Empty;

    //------derived properties

    public bool IsLoaded => !CurrentMaidata.IsEmpty;

    public int SimaiDiagnosticsCount =>
        SimaiDiagnostics?.Count(o => o.Severity == Severity.Error) ?? 0;

    /// <summary>用于WindowTitle的后缀部分（标题 + 保存标记）</summary>
    public string WindowTitleSuffix =>
        CurrentMaidata.IsEmpty ? "" : $" - {CurrentMaidata.Title}" + (IsSaved ? "" : "*");

    public string CurrentFumen =>
        CurrentMaidata.IsEmpty ? string.Empty : CurrentMaidata.Fumens[SelectedDifficulty];

    public float Offset
    {
        get => CurrentMaidata?.Offset ?? 0;
        set
        {
            if (CurrentMaidata.IsEmpty) return;
            CurrentMaidata.Offset = value;
            OnPropertyChanged(nameof(Offset));
        }
    }

    public string Level
    {
        get => CurrentMaidata.IsEmpty ? "" : CurrentMaidata.Levels[SelectedDifficulty];
        set
        {
            if (CurrentMaidata.IsEmpty) return;
            CurrentMaidata.Levels[SelectedDifficulty] = value;
            OnPropertyChanged(nameof(Level));
        }
    }

    public string Designer
    {
        get => CurrentMaidata.IsEmpty ? "" : CurrentMaidata.Designers[SelectedDifficulty];
        set
        {
            if (CurrentMaidata.IsEmpty) return;
            CurrentMaidata.Designers[SelectedDifficulty] = value;
            OnPropertyChanged(nameof(Designer));
        }
    }

    /// <summary>IsFumenContextChanged 的行为：同时更新 IsSaved 和 AutoSave 的 IsFileChanged</summary>
    public bool IsFumenContextChanged
    {
        get => !IsSaved;
        set => IsSaved = !value;
    }

    //------initialization

    private void InitializeDocument() { }

    //------methods

    public void RefreshFumenDocument()
    {
        if (CurrentMaidata.IsEmpty)
        {
            CurrentChart = SimaiChart.Empty;
            _flatFumen = string.Empty;
            FlatPositionMap = Array.Empty<ReservationMapPoint>();
            _flatResultSource = string.Empty;
            _lastFlatResult = default;
            _lastAnalysisContent = "";
            _lastAnalysisFile = null;
            _lastAnalysisDifficulty = -1;
            if (_fumenDocument.Text != string.Empty)
            {
                _fumenDocument.Text = string.Empty;
                _fumenDocument.UndoStack.ClearAll();
            }
            OriginFumen = string.Empty;
            return;
        }

        var difficulty = SelectedDifficulty;
        var fumenContent = CurrentMaidata.Fumens[difficulty] ?? string.Empty;
        OriginFumen = fumenContent;
        RecomputeFlatFumen(fumenContent);
        CurrentChart = string.IsNullOrEmpty(fumenContent)
            ? SimaiChart.Empty
            : CurrentMaidata.GetChart(difficulty);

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
        _flatResultSource = fumenContent ?? string.Empty;
        _lastFlatResult = result;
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
        var timings = CurrentMaidata.IsEmpty ? default : CurrentMaidata.GetChart(SelectedDifficulty).Timings;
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
            if ((long)timings[mid].FumenPos <= flatStart)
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
            if ((long)timings[mid].FumenPos >= flatEnd)
            {
                endIdx = mid;
                hi = mid - 1;
            }
            else
            {
                lo = mid + 1;
            }
        }

        var startSec = timings[startIdx].Time;
        var endSec = timings[endIdx].Time;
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

    /// <summary>
    /// Analyzes editor content: flattens reservation markers, parses the chart,
    /// and publishes observable state. The flatten+parse run on a worker thread;
    /// only the state publication below runs on the caller's (UI) thread.
    /// </summary>
    /// <returns>The flatten result with whether this call changed observable
    /// state. A repeat call for already-analyzed content returns the cached
    /// flatten result with <c>false</c> so the caller can skip its own stages
    /// (e.g. the syntax check) too. A stale completion that lost a race with a
    /// file/difficulty switch publishes nothing and returns <c>false</c> with a
    /// default flatten result.</returns>
    public async Task<(ReservationResult Flat, bool StateChanged)> SetFumenContent(string content)
    {
        var file = CurrentMaidata;
        if (file is null) return (default, false);
        content ??= string.Empty;

        var difficulty = SelectedDifficulty;
        if (ReferenceEquals(file, _lastAnalysisFile) &&
            difficulty == _lastAnalysisDifficulty &&
            content == _lastAnalysisContent)
        {
            return (_lastFlatResult, false);
        }

        file.Fumens[difficulty] = content;

        // Reuse the synchronous flatten RefreshFumenDocument already computed
        // for this content (file open / difficulty switch) instead of redoing it.
        ReservationResult flatResult;
        if (content == _flatResultSource && _lastFlatResult.Flattened is not null)
        {
            flatResult = _lastFlatResult;
        }
        else
        {
            var captured = content;
            flatResult = await Task.Run(() => SimaiFlattener.Flatten(captured));
        }

        SimaiChart? newChart = null;
        try
        {
            var flat = flatResult.Flattened;
            newChart = await Task.Run(() => SimaiChart.Parse(flat));
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }

        // Back on the UI thread: a file/difficulty switch or newer keystroke
        // that landed while the worker ran wins; drop this stale result before
        // touching observable state.
        if (!ReferenceEquals(CurrentMaidata, file) ||
            SelectedDifficulty != difficulty ||
            file.Fumens[difficulty] != content)
        {
            newChart?.Dispose();
            return (default, false);
        }

        // Flatten BEFORE publishing the chart so the marked text never leaks
        // into playback/parsing that observes the chart.
        _flatFumen = flatResult.Flattened;
        FlatPositionMap = flatResult.PositionMap;
        _flatResultSource = content;
        _lastFlatResult = flatResult;
        _lastAnalysisContent = content;
        _lastAnalysisFile = file;
        _lastAnalysisDifficulty = difficulty;
        UpdateFumenContextChanged();

        if (newChart is not null)
        {
            file.ReplaceChart(difficulty, newChart);
            CurrentChart = newChart;
        }

        FumenContentChanged?.Invoke(this, EventArgs.Empty);
        return (flatResult, true);
    }

    public SimaiTiming? GetNearestCommaTimingFromPos(int rawPosition)
    {
        var timings = CurrentMaidata.IsEmpty ? default : CurrentMaidata.GetChart(SelectedDifficulty).Timings;
        if (timings.Length == 0) return null;

        foreach (var timing in timings)
        {
            if ((ulong)timing.FumenPos >= (ulong)rawPosition)
                return timing;
        }
        return timings[0];
    }

    /// <summary>检查fumen内容是否已变更</summary>
    public void UpdateFumenContextChanged()
    {
        lock (_fumenContentChangedSyncLock)
        {
            IsFumenContextChanged = OriginFumen != CurrentFumen;
        }
    }

    /// <summary>标记为已保存</summary>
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
        OnPropertyChanged(nameof(CurrentMaidata));
    }
}

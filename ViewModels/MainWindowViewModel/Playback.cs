using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using MajdataEdit_Neo.Assets.Langs;
using MajdataEdit_Neo.Base;
using MajdataEdit_Neo.Models;
using MajdataEdit_Neo.Types;
using MajdataEdit_Neo.Types.MajSetting;
using MajdataEdit_Neo.Types.MajWs;
using MajdataEdit_Neo.Utils;
using Cimai;
using MsBox.Avalonia.Enums;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Timers;

[assembly: InternalsVisibleTo("MajdataEdit-Neo.Tests")]

namespace MajdataEdit_Neo.ViewModels;

/// <summary>
/// 播放器连接、播放控制、光标跟随
/// </summary>
public partial class MainWindowViewModel
{
    private MemoryMappedFile mmfAudioTime = null!;
    private MemoryMappedViewAccessor mmvAudioTime = null!;

    [ObservableProperty]
    private float _playbackSpeed = 1f;

    [ObservableProperty]
    private double _trackTime = 0d;

    partial void OnTrackTimeChanged(double value) => OnPropertyChanged(nameof(DisplayTime));

    [ObservableProperty]
    private float _trackZoomLevel = 4f;

    [ObservableProperty]
    private double _caretTime = 0d;

    /// <summary>
    /// Selected beat range [start, end] in chart time, or empty when there is no
    /// selection. Feeds the waveform's translucent selection overlay.
    /// </summary>
    [ObservableProperty]
    private double[] _selectionRange = Array.Empty<double>();

    [ObservableProperty]
    private bool _isFollowCursor;

    [ObservableProperty]
    private ViewStatus _currentViewState = ViewStatus.Idle;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayLineComboText))]
    private int _currentCombo = 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayLineComboText))]
    private int _caretLine = 1;

    internal readonly PlayerConnection _playerConnection = new();
    internal double _playStartTime = 0d;
    internal bool _isBackToStartOnPlayStop = false;
    internal bool _isStopping = false;
    internal bool _isLastPlayIncludeOp = false;

    private enum ScrubViewMode { None, Default, Preview }
    private ScrubViewMode _scrubViewMode;

    private bool _updateDirty; // 播放中收到的文本变更标记，停播/播放前补发
    private readonly ChartUpdateCoalescer _chartUpdateCoalescer = new(TimeSpan.FromMilliseconds(350));
    private readonly Stopwatch _chartUpdateClock = Stopwatch.StartNew();
    private DispatcherTimer? _chartUpdateTimer;
    private readonly Lock _playbackTrackingLock = new();
    private CancellationTokenSource? _playbackTrackingCts;
    private Task _playbackTrackingTask = Task.CompletedTask;
    private bool _disposed;

    public event Action<Point>? RequestSeekToDocPos;

    //------initialization

    private void InitializePlayback()
    {
        _playerConnection.OnPlayStarted += OnPlayStarted;
        _playerConnection.OnPlayStopped += OnPlayStopped;
        _playerConnection.OnLoadRequired += OnLoadRequired;
        _playerConnection.OnStopRequired += OnStopRequired;
        _playerConnection.OnDisconnected += OnDisconnected;
        _playerConnection.OnViewError += OnViewError;
        _playerConnection.OnViewStateChanged += OnViewStateChanged;

        var mmfAudioTimeFileStream = new FileStream(
            MajEnv.MmfAudioTimePath,
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.ReadWrite
        );
        if (mmfAudioTimeFileStream.Length < sizeof(float))
            mmfAudioTimeFileStream.SetLength(sizeof(float));
        mmfAudioTime = MemoryMappedFile.CreateFromFile(
            mmfAudioTimeFileStream,
            null,
            sizeof(float),
            MemoryMappedFileAccess.ReadWrite,
            HandleInheritability.None,
            false
        );
        mmvAudioTime = mmfAudioTime.CreateViewAccessor();
    }

    //------derived properties

    public bool IsConnected => _playerConnection.IsConnected;

    public string DisplayLineComboText => $"L {CaretLine}  Cb {CurrentCombo}";

    public string DisplayTime
    {
        get
        {
            var minute = (int)TrackTime / 60;
            double second = (int)(TrackTime - 60 * minute);
            return string.Format("{0}:{1:00}", minute, second);
        }
    }

    //------player connection

    public async Task<bool> ConnectToPlayerAsync()
    {
        if (!await _playerConnection.ConnectAsync())
        {
            OnPropertyChanged(nameof(IsConnected));
            return false;
        }
        OnPropertyChanged(nameof(IsConnected));
        return true;
    }

    public async Task<bool> CheckPlayerConnectionAndReconnect(bool showMessageBox = false)
    {
        if (!_playerConnection.IsConnected)
        {
            if (!await _playerConnection.ConnectAsync())
            {
                OnPropertyChanged(nameof(IsConnected));
                return false;
            }
        }
        OnPropertyChanged(nameof(IsConnected));
        return true;
    }

    //------playback control

    public void SlideZoomLevel(float delta)
    {
        var level = TrackZoomLevel + delta;
        if (level <= 0.1f) level = 0.1f;
        if (level > 10f) level = 10f;
        TrackZoomLevel = level;
    }

    /// <returns>原始字节偏移数</returns>
    /// <param name="preview">True while the Alt preview modifier is held: the
    /// View restores the chart view and follows the scrub position. Otherwise
    /// the player stops and the View returns to its default view.</param>
    public int SlideTrackTime(double delta, TrackInfo? songTrackInfo, ReadOnlySpan<SimaiTiming> timings, float offset, bool preview = false)
    {
        if (songTrackInfo is null) return 0;
        var time = TrackTime - delta * 0.2 * TrackZoomLevel;
        if (time < 0) time = 0;
        else if (time > songTrackInfo.Length) time = songTrackInfo.Length;
        TrackTime = time;

        // Alt gates the scrub preview. Without it the player stops and the
        // View unloads to its default view (no notes, default background, no
        // dark overlay); with it the chart view is restored and the shared
        // clock follows the scrub position.
        var desiredMode = preview ? ScrubViewMode.Preview : ScrubViewMode.Default;
        if (_scrubViewMode != desiredMode)
        {
            _scrubViewMode = desiredMode;
            if (preview)
                _ = EnterScrubPreviewAsync(time);
            else
                Stop(false);
        }
        if (desiredMode is ScrubViewMode.Preview)
            mmvAudioTime.Write(0, (float)time);

        if (timings.Length == 0) return 0;
        var chartTime = time - offset;
        var index = FindTimingIndexAtOrBefore(timings, chartTime);
        if (index + 1 < timings.Length &&
            (index < 0 ||
             Math.Abs(timings[index + 1].Time - chartTime) <
             Math.Abs(timings[index].Time - chartTime)))
        {
            index++;
        }
        if (index < 0) index = 0;
        var nearestNote = timings[index];

        // The editor document holds the marked source; timings refer to the
        // flattened text, so translate before seeking.
        return MapFlatOffsetToMarked((int)nearestNote.FumenPos);
    }

    /// <summary>
    /// Restore the chart view for an Alt scrub and park the player in Preview
    /// (paused, no audio); the shared clock then drives the preview position.
    /// </summary>
    private async Task EnterScrubPreviewAsync(double time)
    {
        try
        {
            if (_playerConnection.State is ViewStatus.Playing or ViewStatus.Paused)
            {
                // Preview is only accepted from a stopped/loaded player.
                _isBackToStartOnPlayStop = false;
                await _playerConnection.StopAsync();
            }
            await _playerConnection.PlayAsync(PlaybackMode.Preview, time, 1f, string.Empty);
            // Re-assert after the player settled: while it was still playing it
            // kept overwriting the shared clock.
            mmvAudioTime.Write(0, (float)TrackTime);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Scrub preview failed: {ex}");
        }
    }

    [RelayCommand]
    public void IncreasePlaybackSpeed()
    {
        PlaybackSpeed += 0.1f;
    }

    [RelayCommand]
    public void DecreasePlaybackSpeed()
    {
        var speed = PlaybackSpeed - 0.1f;
        if (speed < 0.1f) speed = 0.1f;
        PlaybackSpeed = speed;
    }

    public void SetCaretPosition(int rawPosition, int line, bool setTrackTime)
    {
        CaretLine = line;

        var timings = CurrentMaidata.IsEmpty ? default : CurrentMaidata.GetChart(SelectedDifficulty).Timings;
        if (timings.Length == 0) { CaretTime = 0; return; }

        // rawPosition is a marked-source editor offset; timings use flattened offsets.
        var flatPosition = MapMarkedOffsetToFlat(rawPosition);

        CaretTime = FindCaretTime(timings, flatPosition, FlatFumen.AsSpan(), GetDivisorTable());

        // combo 数到 caret 之前的所有 notes
        var currentCombo = 0;
        foreach (var noteT in timings)
        {
            if ((long)noteT.FumenPos >= flatPosition) break;
            foreach (var note in noteT.Notes)
                if (note.Type == SimaiNoteType.SLIDE) currentCombo += 2;
                else currentCombo++;
        }
        CurrentCombo = currentCombo;

        if (setTrackTime)
        {
            TrackTime = CaretTime + Offset;
            mmvAudioTime.Write(0, (float)TrackTime);
        }
    }

    /// <summary>
    /// Maps a flattened-text offset to chart time: the first timing at or
    /// after the offset. A caret past the last timing (e.g. trailing commas)
    /// keeps walking the parser clock forward from the last timing, so the
    /// ghost cursor tracks live instead of falling through to 0 (which would
    /// throw it back to the song start and off the screen).
    /// </summary>
    internal static double FindCaretTime(ReadOnlySpan<SimaiTiming> timings, long flatPosition, ReadOnlySpan<char> flatFumen)
        => FindCaretTime(timings, flatPosition, flatFumen, null);

    internal static double FindCaretTime(ReadOnlySpan<SimaiTiming> timings, long flatPosition, ReadOnlySpan<char> flatFumen, (int Offset, double Beats)[]? divisorTable)
    {
        if (timings.IsEmpty) return 0d;
        var index = LowerBoundByFumenPos(timings, flatPosition);
        if (index < timings.Length)
            return timings[index].Time;
        return ExtrapolatePastLastTiming(timings[^1], flatPosition, flatFumen, divisorTable);
    }

    private static int LowerBoundByFumenPos(ReadOnlySpan<SimaiTiming> timings, long flatPosition)
    {
        var low = 0;
        var high = timings.Length;
        while (low < high)
        {
            var middle = low + ((high - low) >> 1);
            if ((long)timings[middle].FumenPos < flatPosition)
                low = middle + 1;
            else
                high = middle;
        }
        return low;
    }

    /// <summary>
    /// The active {divisor} at every offset, scanned once per flattened text.
    /// Caret moves then look the divisor up instead of rescanning from 0.
    /// Entries mirror <see cref="LastDivisorBefore"/>: {n} outside || comments
    /// and [...] durations, in ascending offset order.
    /// </summary>
    internal static (int Offset, double Beats)[] BuildDivisorTable(ReadOnlySpan<char> flatFumen)
    {
        var entries = new List<(int Offset, double Beats)>();
        var i = 0;
        while (i < flatFumen.Length)
        {
            var c = flatFumen[i];
            if (c == '|' && i + 1 < flatFumen.Length && flatFumen[i + 1] == '|')
            {
                var newline = flatFumen[i..].IndexOf('\n');
                i += newline >= 0 ? newline + 1 : flatFumen.Length - i;
            }
            else if (c == '[')
            {
                var closeBracket = flatFumen[i..].IndexOf(']');
                i += closeBracket >= 0 ? closeBracket + 1 : 1;
            }
            else if (c == '{')
            {
                var closeBrace = flatFumen[i..].IndexOf('}');
                if (closeBrace > 1 && double.TryParse(flatFumen.Slice(i + 1, closeBrace - 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var b) && b > 0)
                    entries.Add((i, b));
                i += closeBrace >= 0 ? closeBrace + 1 : 1;
            }
            else i++;
        }
        return [.. entries];
    }

    /// <summary>Cached divisor table for the current flattened text. FlatFumen
    /// strings are replaced, never mutated, so a reference check invalidates it.</summary>
    private string _divisorTableSource = "";
    private (int Offset, double Beats)[] _divisorTable = [];

    private (int Offset, double Beats)[] GetDivisorTable()
    {
        var flat = _flatFumen;
        if (!ReferenceEquals(_divisorTableSource, flat))
        {
            _divisorTable = BuildDivisorTable(flat.AsSpan());
            _divisorTableSource = flat;
        }
        return _divisorTable;
    }

    internal static double DivisorAt((int Offset, double Beats)[] table, long scanEnd)
    {
        var beats = 4.0;
        foreach (var (offset, b) in table)
        {
            if (offset >= scanEnd) break;
            beats = b;
        }
        return beats;
    }

    /// <summary>
    /// Parser-clock extrapolation for offsets past the last timing: each comma
    /// advances one slot (60/bpm*4/beats), mirroring cimai's main loop. Only
    /// commas move the clock; durations, settings and comments are skipped.
    /// The walk starts on the timing's own terminating comma (FumenPos points
    /// past it), so the clock resumes exactly where the parser left it.
    /// </summary>
    private static double ExtrapolatePastLastTiming(in SimaiTiming last, long flatPosition, ReadOnlySpan<char> flatFumen, (int Offset, double Beats)[]? divisorTable)
    {
        var time = last.Time;
        var bpm = (double)last.Bpm;

        var start = (int)Math.Min((long)last.FumenPos, flatFumen.Length);
        if (start > 0 && flatFumen[start - 1] == ',') start--;
        var beats = divisorTable is null
            ? LastDivisorBefore(flatFumen, start)
            : DivisorAt(divisorTable, start);

        var end = (int)Math.Min(flatPosition, flatFumen.Length);
        var i = start;
        while (i < end)
        {
            var c = flatFumen[i];
            switch (c)
            {
                case ',':
                    if (bpm > 0 && beats > 0)
                        time += 60.0 / bpm * 4.0 / beats;
                    i++;
                    break;
                case '(':
                    var bpmClose = flatFumen[i..end].IndexOf(')');
                    if (bpmClose > 1 && double.TryParse(flatFumen.Slice(i + 1, bpmClose - 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var b) && b > 0)
                        bpm = b;
                    i += bpmClose >= 0 ? bpmClose + 1 : 1;
                    break;
                case '{':
                    var beatsClose = flatFumen[i..end].IndexOf('}');
                    if (beatsClose > 1 && double.TryParse(flatFumen.Slice(i + 1, beatsClose - 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var bt) && bt > 0)
                        beats = bt;
                    i += beatsClose >= 0 ? beatsClose + 1 : 1;
                    break;
                case '[':
                case '<':
                    var closeBracket = flatFumen[i..end].IndexOf(c == '[' ? ']' : '>');
                    i += closeBracket >= 0 ? closeBracket + 1 : 1;
                    break;
                case '|':
                    if (i + 1 < end && flatFumen[i + 1] == '|')
                    {
                        var newline = flatFumen[i..end].IndexOf('\n');
                        i += newline >= 0 ? newline + 1 : end - i;
                    }
                    else i++;
                    break;
                default:
                    i++;
                    break;
            }
        }
        return time;
    }

    /// <summary>
    /// The active {divisor} at an offset: the last {n} outside comments and
    /// durations at or before it. Charts with timings always define one;
    /// 4 is the fallback.
    /// </summary>
    private static double LastDivisorBefore(ReadOnlySpan<char> flatFumen, long flatPosition)
    {
        var beats = 4.0;
        var scanEnd = (int)Math.Min(flatPosition, flatFumen.Length);
        var i = 0;
        while (i < scanEnd)
        {
            var c = flatFumen[i];
            if (c == '|' && i + 1 < scanEnd && flatFumen[i + 1] == '|')
            {
                var newline = flatFumen[i..scanEnd].IndexOf('\n');
                i += newline >= 0 ? newline + 1 : scanEnd - i;
            }
            else if (c == '[')
            {
                var closeBracket = flatFumen[i..scanEnd].IndexOf(']');
                i += closeBracket >= 0 ? closeBracket + 1 : 1;
            }
            else if (c == '{')
            {
                var closeBrace = flatFumen[i..scanEnd].IndexOf('}');
                if (closeBrace > 1 && double.TryParse(flatFumen.Slice(i + 1, closeBrace - 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var b) && b > 0)
                    beats = b;
                i += closeBrace >= 0 ? closeBrace + 1 : 1;
            }
            else i++;
        }
        return beats;
    }

    public async Task EditorLoad(string maidataDir)
    {
        try
        {
            var useOgg = System.IO.File.Exists(maidataDir + "/track.ogg");
            var trackPath = maidataDir + "/track" + (useOgg ? ".ogg" : ".mp3");

            var bgPath = maidataDir + "/bg.jpg";
            if (!System.IO.File.Exists(bgPath)) bgPath = maidataDir + "/bg.png";
            if (!System.IO.File.Exists(bgPath)) bgPath = "";

            var pvPath = maidataDir + "/pv.mp4";
            if (!System.IO.File.Exists(pvPath)) pvPath = maidataDir + "/mv.mp4";
            if (!System.IO.File.Exists(pvPath)) pvPath = maidataDir + "/bg.mp4";
            if (!System.IO.File.Exists(pvPath)) pvPath = "";

            if (!await CheckPlayerConnectionAndReconnect())
            {
                return;
            }
            await _playerConnection.LoadAsync(trackPath, bgPath, pvPath);
            await _playerConnection.SettingAsync(Settings.ViewSetting, Settings.VolumeSetting);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to load editor: {ex}");
        }
    }

    public async Task PushUpdateAsync(bool force = false)
    {
        var simai = CurrentMaidata;
        if (simai is null || !_playerConnection.IsConnected)
            return;

        if (!force && _playerConnection.State is ViewStatus.Playing or ViewStatus.Paused)
        {
            _updateDirty = true;
            return;
        }

        _updateDirty = false;
        var chartText = simai.Fumens[SelectedDifficulty] ?? string.Empty;
        var signature = BuildUpdateSignature(simai);
        var sentAt = _chartUpdateClock.Elapsed;
        await _playerConnection.UpdateAsync(simai, SelectedDifficulty, chartText,
            simai.Levels[SelectedDifficulty] ?? "", simai.Designers[SelectedDifficulty] ?? "");
        _chartUpdateCoalescer.MarkPushed(signature, sentAt);
    }

    /// <summary>
    /// Typing-time Update entry point: pushes are coalesced by
    /// <see cref="ChartUpdateCoalescer"/> (at most one per 350 ms) with a
    /// trailing push for the final state. While the View plays/pauses the
    /// push stays deferred and the existing force paths re-send it.
    /// </summary>
    public async Task RequestChartUpdateAsync()
    {
        var simai = CurrentMaidata;
        if (simai is null || !_playerConnection.IsConnected)
            return;

        if (_playerConnection.State is ViewStatus.Playing or ViewStatus.Paused)
        {
            _updateDirty = true;
            return;
        }

        var now = _chartUpdateClock.Elapsed;
        if (_chartUpdateCoalescer.Request(BuildUpdateSignature(simai), now))
        {
            await PushUpdateAsync();
            return;
        }

        if (_chartUpdateCoalescer.PendingDelay(now) is { } delay)
            ScheduleChartUpdate(delay);
    }

    private string BuildUpdateSignature(MaidataFile file)
    {
        var difficulty = SelectedDifficulty;
        return string.Concat(
            difficulty.ToString(CultureInfo.InvariantCulture), "\n",
            file.Title, "\n",
            file.Artist, "\n",
            file.Fumens[difficulty] ?? string.Empty, "\n",
            file.Levels[difficulty] ?? string.Empty, "\n",
            file.Designers[difficulty] ?? string.Empty, "\n",
            file.Offset.ToString(CultureInfo.InvariantCulture));
    }

    private void ScheduleChartUpdate(TimeSpan delay)
    {
        if (_chartUpdateTimer is null)
        {
            _chartUpdateTimer = new DispatcherTimer();
            _chartUpdateTimer.Tick += (_, _) => _ = OnChartUpdateTimerTickAsync();
        }

        _chartUpdateTimer.Stop();
        _chartUpdateTimer.Interval = delay < TimeSpan.FromMilliseconds(1)
            ? TimeSpan.FromMilliseconds(1)
            : delay;
        _chartUpdateTimer.Start();
    }

    private async Task OnChartUpdateTimerTickAsync()
    {
        _chartUpdateTimer?.Stop();
        var now = _chartUpdateClock.Elapsed;
        if (_chartUpdateCoalescer.TakeDue(now) is null)
        {
            // The timer fired a hair early: re-arm for the remaining delay.
            if (_chartUpdateCoalescer.PendingDelay(now) is { } delay)
                ScheduleChartUpdate(delay);
            return;
        }

        try
        {
            await PushUpdateAsync();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Coalesced chart update push failed: {ex}");
        }
    }

    //------commands

    [RelayCommand]
    public void PlayRecord()
    {
        if (CurrentMaidata == null) return;
        _ = PlayRecord(Settings, MaidataDir);
    }

    [RelayCommand]
    public void PlayRecordFromStart()
    {
        if (CurrentMaidata.IsEmpty) return;
        _ = PlayRecord(Settings, MaidataDir, fromStart: true);
    }

    public async Task PlayRecord(MajSetting settings, string maidataDir, bool fromStart = false)
    {
        // Video export on Linux pipes frames to an external ffmpeg binary.
        if (OperatingSystem.IsLinux() && !await MajdataEdit_Neo.Utils.FFmpegChecker.EnsureFFmpeg())
        {
            return;
        }

        if (!await CheckPlayerConnectionAndReconnect(true))
        {
            return;
        }

        _playStartTime = fromStart ? 0d : TrackTime;
        _scrubViewMode = ScrubViewMode.None;
        if (_updateDirty) await PushUpdateAsync(force: true);
        await _playerConnection.SettingAsync(settings.ViewSetting, settings.VolumeSetting);
        await _playerConnection.PlayAsync(PlaybackMode.Record, _playStartTime, PlaybackSpeed, maidataDir);
        _isLastPlayIncludeOp = false;
    }

    [RelayCommand]
    public void PlayIncludeOp()
    {
        if (CurrentMaidata == null) return;
        _ = PlayIncludeOp(Settings);
    }

    public async Task PlayIncludeOp(MajSetting settings)
    {
        if (!await CheckPlayerConnectionAndReconnect(true))
        {
            return;
        }
        _playStartTime = TrackTime;
        _scrubViewMode = ScrubViewMode.None;
        if (_updateDirty) await PushUpdateAsync(force: true);
        await _playerConnection.SettingAsync(settings.ViewSetting, settings.VolumeSetting);
        await _playerConnection.PlayAsync(PlaybackMode.IncludeOp, _playStartTime, PlaybackSpeed);
        _isLastPlayIncludeOp = true;
    }

    [RelayCommand]
    public void PlayStop()
    {
        if (CurrentMaidata == null) return;
        _ = PlayStop(Settings);
    }

    public async Task PlayStop(MajSetting settings)
    {
        if (!await CheckPlayerConnectionAndReconnect(true))
        {
            TrackTime = _playStartTime;
            return;
        }

        switch (_playerConnection.State)
        {
            case ViewStatus.Playing:
                _isBackToStartOnPlayStop = true;
                await _playerConnection.StopAsync();
                return;
        }
        _playStartTime = TrackTime;
        _scrubViewMode = ScrubViewMode.None;
        if (_updateDirty) await PushUpdateAsync(force: true);
        await _playerConnection.SettingAsync(settings.ViewSetting, settings.VolumeSetting);
        await _playerConnection.PlayAsync(PlaybackMode.Normal, _playStartTime, PlaybackSpeed);
        _isLastPlayIncludeOp = false;
    }

    [RelayCommand]
    public void PlayPause()
    {
        if (CurrentMaidata == null) return;
        _ = PlayPause(Settings);
    }

    public async Task PlayPause(MajSetting settings)
    {
        if (!await CheckPlayerConnectionAndReconnect(true))
        {
            return;
        }

        switch (_playerConnection.State)
        {
            case ViewStatus.Playing:
                await _playerConnection.PauseAsync();
                return;
        }
        _playStartTime = TrackTime;
        _scrubViewMode = ScrubViewMode.None;
        if (_updateDirty) await PushUpdateAsync(force: true);
        await _playerConnection.SettingAsync(settings.ViewSetting, settings.VolumeSetting);
        await _playerConnection.PlayAsync(PlaybackMode.Normal, _playStartTime, PlaybackSpeed);
        _isLastPlayIncludeOp = false;
    }

    [RelayCommand]
    public void Stop() => Stop(true);

    public async void Stop(bool toStart = true)
    {
        if (_isStopping)
        {
            // A stop is already in flight; still record the stricter
            // reset intent so the pending OnPlayStopped returns to
            // _playStartTime instead of dropping the request.
            if (toStart)
                _isBackToStartOnPlayStop = true;
            return;
        }

        try
        {
            _isStopping = true;
            _isBackToStartOnPlayStop = toStart;

            if (!await CheckPlayerConnectionAndReconnect())
            {
                if (toStart)
                    TrackTime = _playStartTime;
                return;
            }

            await _playerConnection.StopAsync();
        }
        finally
        {
            _isStopping = false;
        }
    }

    public async void Pause()
    {
        if (!await CheckPlayerConnectionAndReconnect(true))
        {
            return;
        }

        switch (_playerConnection.State)
        {
            case ViewStatus.Playing:
                await _playerConnection.PauseAsync();
                return;
            case ViewStatus.Paused:
                return;
        }
    }

    //------player events

    private async void OnPlayStarted(object sender, MajWsResponseType e)
    {
        var cts = new CancellationTokenSource();
        var cancellationToken = cts.Token;
        Task trackingTask;
        lock (_playbackTrackingLock)
        {
            var previousCts = _playbackTrackingCts;
            _playbackTrackingCts = cts;
            previousCts?.Cancel();
            previousCts?.Dispose();

            Dispatcher.UIThread.Post(() =>
            {
                if (cancellationToken.IsCancellationRequested)
                    return;

                CurrentViewState = ViewStatus.Playing;
            });

            trackingTask = TrackPlaybackAsync(cancellationToken);
            _playbackTrackingTask = trackingTask;
        }

        WeakReferenceMessenger.Default.Send(new FocusEditorMsg());
        MajEnv.ActivateProcessWindow(Process.GetProcessesByName("MajdataViewX").FirstOrDefault());

        try
        {
            await trackingTask;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Start Read Play Time MMV Err:{ex}");
        }
    }

    private async void OnPlayStopped(object sender, MajWsResponseType e)
    {
        var trackingTask = CancelPlaybackTracking();
        try
        {
            await trackingTask;
        }
        catch (OperationCanceledException)
        {
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            CurrentViewState = ViewStatus.Idle;
            if (_isBackToStartOnPlayStop) TrackTime = _playStartTime;
        });

        // 播放中堆积的文本变更：停播后补发最新一份
        if (_updateDirty) await PushUpdateAsync(force: true);
    }

    private async void OnLoadRequired(object? sender, EventArgs e)
    {
        await EditorLoad(MaidataDir);
    }

    private void OnStopRequired(object? sender, EventArgs e)
    {
        Stop();
    }

    private void OnDisconnected(object? sender, EventArgs e)
    {
        CancelPlaybackTracking();
        Dispatcher.UIThread.Post(() => OnPropertyChanged(nameof(IsConnected)));
    }

    private void OnViewStateChanged(object? sender, ViewStatus e)
    {
        Dispatcher.UIThread.Post(() => CurrentViewState = e);
    }
    private async void OnViewError(object? sender, string? error)
    {
        ShowStatusMessage(error ?? string.Empty);
        await Task.Delay(3000);
        ResetStatusMessage();
    }

    //------playback tracking

    private async Task TrackPlaybackAsync(CancellationToken cancellationToken)
    {
        while (_playerConnection.State == ViewStatus.Playing &&
               _playerConnection.IsConnected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var trackTime = mmvAudioTime.ReadSingle(0);

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (cancellationToken.IsCancellationRequested)
                    return;

                TrackTime = trackTime;
                if (!IsFollowCursor)
                    return;

                var point = GetFollowCursorPoint(trackTime);
                if (point is not null)
                    RequestSeekToDocPos?.Invoke(point.Value);
            });

            await Task.Delay(16, cancellationToken);
        }
    }

    private Point? GetFollowCursorPoint(double trackTime)
    {
        var timings = CurrentMaidata.IsEmpty ? default : CurrentMaidata.GetChart(SelectedDifficulty).Timings;
        if (timings.Length == 0)
            return null;

        var index = FindTimingIndexAtOrBefore(timings, trackTime - Offset);
        if (index < 0)
            return null; // before the first note (lead-in / song-detail intro)

        var timing = timings[index];
        var markedOffset = MapFlatOffsetToMarked((int)timing.FumenPos);
        var (line, column) = GetMarkedLineColumn(markedOffset);
        return new Point(column, line - 1);
    }

    private Task CancelPlaybackTracking()
    {
        lock (_playbackTrackingLock)
        {
            var cts = _playbackTrackingCts;
            _playbackTrackingCts = null;
            cts?.Cancel();
            cts?.Dispose();
            return _playbackTrackingTask;
        }
    }

    private static int FindTimingIndexAtOrBefore(ReadOnlySpan<SimaiTiming> timings, double chartTime)
    {
        var low = 0;
        var high = timings.Length - 1;
        var result = -1;
        while (low <= high)
        {
            var middle = low + ((high - low) >> 1);
            if (timings[middle].Time <= chartTime)
            {
                result = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return result;
    }

    private async ValueTask DisposePlaybackAsync()
    {
        if (_disposed)
            return;

        _disposed = true;
        _chartUpdateTimer?.Stop();
        _chartUpdateTimer = null;
        var trackingTask = CancelPlaybackTracking();
        try
        {
            await trackingTask;
        }
        catch (OperationCanceledException)
        {
        }
        _playerConnection.OnPlayStarted -= OnPlayStarted;
        _playerConnection.OnPlayStopped -= OnPlayStopped;
        _playerConnection.OnLoadRequired -= OnLoadRequired;
        _playerConnection.OnStopRequired -= OnStopRequired;
        _playerConnection.OnDisconnected -= OnDisconnected;
        _playerConnection.OnViewStateChanged -= OnViewStateChanged;
        try
        {
            await _playerConnection.DisposeAsync();
        }
        finally
        {
            mmvAudioTime.Dispose();
            mmfAudioTime.Dispose();
        }
    }
}

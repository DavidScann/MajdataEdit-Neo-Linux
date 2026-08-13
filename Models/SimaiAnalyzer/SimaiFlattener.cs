namespace MajdataEdit_Neo.Models.SimaiAnalyzer;

/// <summary>
/// Public entry point for compiling marked simai (reservation syntax) into
/// plain simai. Playback, save, and export all go through this.
/// </summary>
public static class SimaiFlattener
{
    public static ReservationResult Flatten(string fumen) => SimaiReservationParser.Parse(fumen);
}

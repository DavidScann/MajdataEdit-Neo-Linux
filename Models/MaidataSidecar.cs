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
            var sidecar = JsonSerializer.Deserialize<MaidataSidecar>(File.ReadAllText(path));
            // A sidecar written by an older/foreign tool may carry a truncated or
            // null Charts array; normalize it so consumers can index safely.
            if (sidecar is null)
                return null;
            if (sidecar.Charts is null)
                sidecar.Charts = new string?[7];
            else if (sidecar.Charts.Length < 7)
            {
                var charts = new string?[7];
                Array.Copy(sidecar.Charts, charts, sidecar.Charts.Length);
                sidecar.Charts = charts;
            }
            return sidecar;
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

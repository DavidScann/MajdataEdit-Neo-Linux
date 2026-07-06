using System;
using System.IO;

namespace MajdataEdit_Neo.Base;

public static class MajEnv
{
    public static string MajBase => AppDomain.CurrentDomain.BaseDirectory;

    /// <summary>
    /// Per-user writable directory for settings, DB, crash logs.
    /// On Windows, uses the install directory (MajBase) for backwards compat.
    /// On Linux/macOS, uses XDG_CONFIG_HOME or ~/.config/MajdataEdit-Neo.
    /// </summary>
    public static string UserDataDir
    {
        get
        {
            if (OperatingSystem.IsWindows())
                return MajBase;

            var configRoot = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var dir = Path.Combine(configRoot, "MajdataEdit-Neo");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// <summary>
    /// Resolves a writable user-data path (settings, DB, logs).
    /// </summary>
    public static string GetUserDataPath(string relativePath) => Path.Combine(UserDataDir, relativePath);

    /// <summary>
    /// Resolves a read-only bundled asset path (grammars, images, etc).
    /// </summary>
    public static string GetPath(string relativePath) => Path.Combine(MajBase, relativePath);
}
using Semver;
using System;
using System.IO;
using System.Reflection;

namespace MajdataEdit_Neo.Base;

public static class MajEnv
{
    private const string ViewCompanyName = "bbben";
    private const string ViewProductName = "MajdataViewX";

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

    public static string MajdataViewPersistentDataPath
    {
        get
        {
            if (OperatingSystem.IsWindows())
            {
                var localAppData = Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData);
                var appData = Directory.GetParent(localAppData)?.FullName
                    ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                return Path.Combine(
                    appData,
                    "LocalLow",
                    ViewCompanyName,
                    ViewProductName);
            }

            if (OperatingSystem.IsMacOS())
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    "Library",
                    "Application Support",
                    ViewCompanyName,
                    ViewProductName);
            }

            var configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            if (string.IsNullOrWhiteSpace(configHome))
            {
                configHome = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".config");
            }
            return Path.Combine(
                configHome,
                "unity3d",
                ViewCompanyName,
                ViewProductName);
        }
    }

    public static string MajdataViewTimeFile =>
        Path.Combine(MajdataViewPersistentDataPath, "majdata_time.dat");

    public static string MajdataViewBassDllFile
    {
        get
        {
#if DEBUG
            if (OperatingSystem.IsWindows())
            {
                return GetPath("..\\..\\..\\runtimes\\win-x64\\native\\bass.dll");
            }
            else if (OperatingSystem.IsMacOS())
            {
                return GetPath("..\\..\\..\\runtimes\\osx\\native\\libbass.dylib");
            }
            else if (OperatingSystem.IsLinux())
            {
                return GetPath("..\\..\\..\\runtimes\\linux-x64\\native\\libbass.so");
            }
            else
            {
                throw new PlatformNotSupportedException("Unsupported platform for MajdataViewBassDllFile.");
            }
#else
            if (OperatingSystem.IsWindows())
            {
                // The Windows Mono player lives in the View/ subfolder to keep
                // its assembly probing away from the editor's .NET runtime DLLs.
                return GetPath("View\\MajdataViewX_Data\\Plugins\\x86_64\\bass.dll");
            }
            else if (OperatingSystem.IsMacOS())
            {
                return GetPath("MajdataViewX_Data/Plugins/x86_64/libbass.dylib");
            }
            else if (OperatingSystem.IsLinux())
            {
                return GetPath("MajdataViewX_Data/Plugins/x86_64/libbass.so");
            }
            else
            {
                throw new PlatformNotSupportedException("Unsupported platform for MajdataViewBassDllFile.");
            }
#endif
        }
    }

    // Writable files must live in the per-user data dir; the install dir is
    // read-only on Linux/macOS (e.g. /usr/lib or an immutable AppImage mount).
    public static string SettingsFile => GetUserDataPath("Settings.json");
    public static string CrashFile => GetUserDataPath("crash.log");
    public static string DatabaseFile => GetUserDataPath("editor.db");
    public static string CompletionFile => GetPath("completions.json");

    public static readonly string MAJDATA_VERSION_STRING = $"v{Assembly.GetExecutingAssembly().GetName().Version!.ToString(3)}";
    public static readonly SemVersion MAJDATA_VERSION = SemVersion.Parse(MAJDATA_VERSION_STRING, SemVersionStyles.Any);
}

using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace MajdataEdit_Neo.Models;

class FileIOManager
{
    public static async Task<IStorageFile?> DoOpenFilePickerAsync(FileOpenerType type)
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop ||
            desktop.MainWindow?.StorageProvider is not { } provider)
            throw new NullReferenceException("Missing StorageProvider instance.");
        FilePickerFileType fptype;
        switch (type)
        {
            case FileOpenerType.Maidata:
                fptype = new FilePickerFileType("Maidata") { Patterns = ["maidata.txt"] };
                break;
            case FileOpenerType.Track:
                // Single-pattern file filters don't survive Avalonia's UTF-16 round-trip
                // to the GTK backend on Linux, so we use a single glob and let the user
                // pick any file (the editor only needs the parent directory).
                fptype = new FilePickerFileType("Track") { Patterns = ["track.*"] };
                break;
            case FileOpenerType.Image:
                fptype = new FilePickerFileType("Image") { Patterns = ["*.jpg"] };
                break;
            case FileOpenerType.Video:
                fptype = new FilePickerFileType("Video") { Patterns = ["*.mp4"] };
                break;
            default:
                fptype = new FilePickerFileType("Null");
                break;
        }

        var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions()
        {
            Title = $"Open {Enum.GetName(typeof(FileOpenerType),type)}",
            FileTypeFilter = [fptype],
            AllowMultiple = false
        });

        if (files.Count == 0) Debug.WriteLine("FileSelection Canceled");

        return files?.Count >= 1 ? files[0] : null;
    }

    public static async Task<IStorageFolder?> DoOpenFolderPickerAsync(string title = "Open folder")
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop ||
            desktop.MainWindow?.StorageProvider is not { } provider)
            throw new NullReferenceException("Missing StorageProvider instance.");

        var folders = await provider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false
        });

        if (folders.Count == 0) Debug.WriteLine("FolderSelection Canceled");
        return folders?.Count >= 1 ? folders[0] : null;
    }

    public enum FileOpenerType
    {
        Maidata, Track, Image, Video
    }
}


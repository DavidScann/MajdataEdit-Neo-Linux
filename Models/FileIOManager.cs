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
                // No filter — show all files. GTK file picker with restrictive
                // patterns hides files due to MIME database issues on Linux.
                // The caller validates the selection anyway.
                fptype = new FilePickerFileType("All files") { Patterns = ["*"] };
                break;
            case FileOpenerType.Track:
                // No filter — show all files. Validation is done in the caller:
                // the editor only needs the parent directory of the selected file.
                // (Linux: GTK MIME filters are unreliable.)
                fptype = new FilePickerFileType("All files") { Patterns = ["*"] };
                break;
            case FileOpenerType.Image:
                fptype = new FilePickerFileType("Image") { Patterns = ["*.jpg", "*.jpeg", "*.png", "*.bmp", "*.webp"] };
                break;
            case FileOpenerType.Video:
                fptype = new FilePickerFileType("Video") { Patterns = ["*.mp4", "*.mkv", "*.avi", "*.mov", "*.webm"] };
                break;
            default:
                fptype = new FilePickerFileType("All files") { Patterns = ["*"] };
                break;
        }

        var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions()
        {
            Title = $"Open {Enum.GetName(typeof(FileOpenerType), type)}",
            FileTypeFilter = [fptype],
            AllowMultiple = false
        });

        if (files.Count == 0) Debug.WriteLine("FileSelection Canceled");

        return files?.Count >= 1 ? files[0] : null;
    }

    public enum FileOpenerType
    {
        Maidata, Track, Image, Video
    }
}


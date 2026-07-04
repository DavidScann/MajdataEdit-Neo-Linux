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
                // Simai convention is track.{mp3,ogg,wav,flac}, but the picker is
                // permissive: any audio file works since the editor just needs the
                // parent directory. MimeTypes is intentionally omitted because some
                // Linux setups (tracker/baloo/xdg-mime) don't tag the file as
                // audio/ogg even when the extension is .ogg, which would hide the
                // file from the picker.
                fptype = new FilePickerFileType("Track")
                {
                    Patterns = ["track.*", "*.mp3", "*.ogg", "*.wav", "*.flac", "*.opus"]
                };
                break;
            case FileOpenerType.Image:
                fptype = new FilePickerFileType("Image") { Patterns = ["*.jpg", "*.jpeg", "*.png", "*.bmp", "*.webp"] };
                break;
            case FileOpenerType.Video:
                fptype = new FilePickerFileType("Video") { Patterns = ["*.mp4", "*.mkv", "*.avi", "*.mov", "*.webm"] };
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

    public enum FileOpenerType
    {
        Maidata, Track, Image, Video
    }
}


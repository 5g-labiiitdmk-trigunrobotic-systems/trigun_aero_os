using System.IO;
using Microsoft.Win32;

namespace TrigunAeroOS.Desktop.ViewModels;

/// <summary>
/// Asks the person for a file to open or a place to save. The text passes through the Application
/// services, which validate it; the screens never parse files themselves.
/// </summary>
public interface IFileDialogs
{
    /// <summary>Returns the chosen file's text, or null if cancelled.</summary>
    Task<string?> OpenTextAsync(string title, string filter, long maxBytes);

    /// <summary>Returns false if cancelled.</summary>
    Task<bool> SaveTextAsync(string title, string filter, string suggestedName, string text);
}

/// <summary>Standard Windows open and save dialogs. File I/O runs off the UI thread.</summary>
public sealed class WindowsFileDialogs : IFileDialogs
{
    public async Task<string?> OpenTextAsync(string title, string filter, long maxBytes)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
        if (dialog.ShowDialog() != true)
        {
            return null;
        }

        var path = dialog.FileName;
        return await Task.Run(async () =>
        {
            var info = new FileInfo(path);
            if (info.Length > maxBytes)
            {
                throw new IOException($"The file is larger than {maxBytes / (1024 * 1024)} MB.");
            }

            return await File.ReadAllTextAsync(path).ConfigureAwait(false);
        }).ConfigureAwait(true);
    }

    public async Task<bool> SaveTextAsync(string title, string filter, string suggestedName, string text)
    {
        var dialog = new SaveFileDialog { Title = title, Filter = filter, FileName = suggestedName, OverwritePrompt = true };
        if (dialog.ShowDialog() != true)
        {
            return false;
        }

        var path = dialog.FileName;
        await Task.Run(() => File.WriteAllTextAsync(path, text)).ConfigureAwait(true);
        return true;
    }
}

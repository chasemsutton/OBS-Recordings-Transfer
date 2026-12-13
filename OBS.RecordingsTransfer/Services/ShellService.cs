using System.Diagnostics;
using System.IO;

namespace OBS.RecordingsTransfer.Services;

public static class ShellService
{
    /// <summary>Opens a folder in Explorer. Returns false when it does not exist or cannot be opened.</summary>
    public static bool OpenFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
            return false;

        try
        {
            if (!Directory.Exists(folder))
                return false;
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Opens Explorer with the file selected, or its folder if the file is gone.</summary>
    public static bool RevealFile(string? folder, string fileName)
    {
        if (string.IsNullOrWhiteSpace(folder))
            return false;

        try
        {
            var path = Path.Combine(folder, fileName);
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
                return true;
            }
        }
        catch
        {
            // Fall back to opening the folder.
        }

        return OpenFolder(folder);
    }
}

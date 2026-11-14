using System;
using System.IO;

namespace PeriPulse.Desktop;

internal sealed class HeadsetPollingSettings(string path)
{
    public static HeadsetPollingSettings ForCurrentUser() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PeriPulse", "g435-monitoring.txt"));

    public bool LoadAutomatic()
    {
        try
        {
            return File.ReadAllText(path).Trim() == "automatic";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public bool TrySave(bool automatic)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temporaryPath = path + ".tmp";
            File.WriteAllText(temporaryPath, automatic ? "automatic" : "manual");
            File.Move(temporaryPath, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

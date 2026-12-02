using System.ComponentModel;
using System.Diagnostics;

namespace Ovi.Cli;

public interface IClipboard
{
    /// <summary>Puts the text on the clipboard. False when this machine has no clipboard tool the CLI knows.</summary>
    bool TryCopy(string text);
}

/// <summary>Uses the platform's own command: pbcopy (macOS), clip (Windows), wl-copy or xclip (Linux).</summary>
public sealed class SystemClipboard : IClipboard
{
    public bool TryCopy(string text)
    {
        foreach (var (file, args) in Candidates())
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo(file, args)
                {
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                });
                if (process is null) continue;
                process.StandardInput.Write(text);
                process.StandardInput.Close();
                // wl-copy keeps running in the background to own the selection, so don't wait for it forever.
                if (!process.WaitForExit(3000)) return true;
                if (process.ExitCode == 0) return true;
            }
            catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
            {
                // Not installed (or not usable): try the next one.
            }
        }
        return false;
    }

    private static IEnumerable<(string File, string Args)> Candidates()
    {
        if (OperatingSystem.IsMacOS()) yield return ("pbcopy", "");
        else if (OperatingSystem.IsWindows()) yield return ("clip", "");
        else
        {
            yield return ("wl-copy", "");
            yield return ("xclip", "-selection clipboard");
        }
    }
}

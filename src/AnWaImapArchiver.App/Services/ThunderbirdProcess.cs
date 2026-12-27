using System.ComponentModel;
using System.Diagnostics;

namespace AnWaImapArchiver.Services;

/// <summary>Closes Thunderbird like a user does and starts it again. The process is never killed.</summary>
public static class ThunderbirdProcess
{
    private const string Name = "thunderbird";
    private static readonly TimeSpan s_timeout = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Asks all windows of Thunderbird to close and waits until it has ended. Returns the program file for
    /// <see cref="Start"/>, or null when it was not running. Throws <see cref="IOException"/> when it stays open, for
    /// example because of a question about an unsaved draft.
    /// </summary>
    public static async Task<string?> CloseAsync(CancellationToken cancellationToken)
    {
        string? file = null;
        var asked = new HashSet<nint>();
        var watch = Stopwatch.StartNew();
        while (true)
        {
            Process[] running = Find();
            try
            {
                if (running.Length == 0)
                {
                    return file;
                }

                foreach (Process process in running)
                {
                    file ??= FileOf(process);

                    // Every window is asked once: asking again would answer a question that Thunderbird shows.
                    if (process.MainWindowHandle is not 0 and var window && asked.Add(window))
                    {
                        process.CloseMainWindow();
                    }
                }
            }
            finally
            {
                foreach (Process process in running)
                {
                    process.Dispose();
                }
            }

            if (asked.Count == 0 || watch.Elapsed > s_timeout)
            {
                throw new IOException("Thunderbird ließ sich nicht schließen. Bitte dort offene Fragen beantworten, es selbst beenden und den Vorgang neu starten. Es wurde nichts geändert.");
            }

            await Task.Delay(300, cancellationToken).ConfigureAwait(false);
        }
    }

    public static bool Start(string file)
    {
        try
        {
            using Process? process = Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException)
        {
            return false;
        }
    }

    private static Process[] Find()
    {
        using Process own = Process.GetCurrentProcess();
        int session = own.SessionId;
        return [.. Process.GetProcessesByName(Name).Where(p => p.SessionId == session)];
    }

    private static string? FileOf(Process process)
    {
        try
        {
            return process.MainModule?.FileName;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }
}

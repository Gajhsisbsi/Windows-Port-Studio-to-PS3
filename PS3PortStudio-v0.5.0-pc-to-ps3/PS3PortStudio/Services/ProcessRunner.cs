using System.Diagnostics;
using System.IO;
using System.Text;

namespace PS3PortStudio.Services;

/// <summary>Outcome of running an external process.</summary>
public sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError)
{
    public bool Succeeded => ExitCode == 0;
    public string Combined => string.IsNullOrWhiteSpace(StandardError)
        ? StandardOutput
        : StandardOutput + Environment.NewLine + StandardError;
}

/// <summary>
/// Centralised helper to launch child processes without freezing the UI, capture their
/// output and give up on hung tools after a timeout.
/// </summary>
public static class ProcessRunner
{
    public static async Task<ProcessResult> RunAsync(
        string fileName,
        IEnumerable<string> arguments,
        string? workingDirectory = null,
        int timeoutMs = 15000,
        CancellationToken cancellationToken = default,
        Action<string>? onOutput = null)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);
        if (!string.IsNullOrWhiteSpace(workingDirectory)) startInfo.WorkingDirectory = workingDirectory;

        using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            stdout.AppendLine(e.Data);
            onOutput?.Invoke(e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            stderr.AppendLine(e.Data);
            onOutput?.Invoke("[stderr] " + e.Data);
        };

        if (!process.Start()) throw new InvalidOperationException($"Não foi possível iniciar '{fileName}'.");

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        // Some installers wait for stdin; closing it prevents hangs.
        try { process.StandardInput.Close(); } catch { /* ignore */ }

        using var timeoutSource = new CancellationTokenSource(timeoutMs);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);
        try
        {
            await process.WaitForExitAsync(linked.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            TryKill(process);
            throw new TimeoutException($"'{Path.GetFileName(fileName)}' não respondeu em {timeoutMs / 1000} segundos.");
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }

        return new ProcessResult(process.ExitCode, stdout.ToString(), stderr.ToString());
    }

    /// <summary>Runs a command and returns the first non-empty line of output, or null on failure.</summary>
    public static async Task<string?> TryQueryVersionAsync(
        string fileName,
        string versionArgument = "--version",
        int timeoutMs = 8000)
    {
        try
        {
            var result = await RunAsync(fileName, [versionArgument], timeoutMs: timeoutMs);
            var text = result.Combined;
            if (string.IsNullOrWhiteSpace(text)) return null;
            var line = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                           .Select(l => l.Trim())
                           .FirstOrDefault(l => l.Length > 0);
            return string.IsNullOrWhiteSpace(line) ? null : line;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Extracts the first semantic-looking version number (e.g. 3.31.4) from a text blob.</summary>
    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var match = System.Text.RegularExpressions.Regex.Match(
            text, @"(?<!\d)(\d{1,4})(?:\.(\d{1,4}))?(?:\.(\d{1,4}))?(?:\.(\d{1,4}))?");
        if (!match.Success) return null;
        var parts = new List<int>();
        for (var group = 1; group <= 4; group++)
        {
            var value = match.Groups[group];
            parts.Add(value.Success && int.TryParse(value.Value, out var parsed) ? parsed : 0);
        }
        while (parts.Count > 2 && parts[^1] == 0) parts.RemoveAt(parts.Count - 1);
        try { return new Version(parts[0], parts[1], parts[2]); }
        catch { return null; }
    }

    private static void TryKill(Process process)
    {
        try { if (!process.HasExited) process.Kill(true); } catch { /* ignore */ }
    }
}

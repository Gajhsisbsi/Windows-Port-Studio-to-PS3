using System.Diagnostics;
using System.IO;
using System.Text;

namespace PS3PortStudio.Services;

/// <summary>
/// Builds PS3 homebrew by invoking the real toolchain inside WSL
/// (wsl.exe → make with PS3DEV environment). Produces the ELF/self and can
/// package the result as a .pkg using PSL1GHT's pkg tooling.
/// </summary>
public sealed class Ps3BuildService
{
    private Process? _activeProcess;
    private readonly StringBuilder _log = new();

    public string LogText => _log.ToString();
    public event Action<string>? LineLogged;
    public bool IsRunning => _activeProcess is { HasExited: false };

    public void ClearLog() => _log.Clear();

    /// <summary>Path of the last produced ELF, when known.</summary>
    public string? LastElfPath { get; private set; }

    /// <summary>Runs "wsl -e bash -lc 'cd <dir> && make'".</summary>
    public async Task<int> BuildAsync(string projectRoot, Action<string> log, CancellationToken token)
    {
        if (!Directory.Exists(projectRoot))
            throw new DirectoryNotFoundException("A pasta do projeto não existe.");
        if (!File.Exists(Path.Combine(projectRoot, "Makefile")))
            throw new FileNotFoundException("O projeto não contém um Makefile PSL1GHT. Use o Analyzer → Gerar estrutura homebrew.");

        var wslPath = ToWslPath(projectRoot);
        _log.Clear();
        _log.AppendLine($"[{DateTime.Now:HH:mm:ss}] Compilando PS3 via WSL: {wslPath}");

        var script = $"cd '{wslPath}' && if [ -z \"$PS3DEV\" ]; then export PS3DEV=/usr/local/ps3dev; export PATH=$PS3DEV/bin:$PS3DEV/ppu/bin:$PATH; fi; make 2>&1";
        var exit = await RunWslAsync(script, projectRoot, log, token);
        if (exit == 0)
        {
            LastElfPath = Path.Combine(projectRoot, "EBOOT.BIN");
            _log.AppendLine($"[{DateTime.Now:HH:mm:ss}] BUILD PS3 CONCLUÍDO. Artefato: EBOOT.BIN / *.elf");
        }
        else
        {
            _log.AppendLine($"[{DateTime.Now:HH:mm:ss}] Build terminou com código {exit}. Corrija os erros acima e tente de novo.");
        }
        return exit;
    }

    /// <summary>
    /// Packages the built homebrew as a .pkg using PSL1GHT's pkg tools inside WSL.
    /// Expects the project to contain a build output; uses pkgutil when available.
    /// </summary>
    public async Task<int> PackageAsync(string projectRoot, Action<string> log, CancellationToken token)
    {
        var wslPath = ToWslPath(projectRoot);
        _log.AppendLine($"[{DateTime.Now:HH:mm:ss}] Empacotando .pkg via WSL…");
        var script =
            $"cd '{wslPath}' && if [ -z \"$PS3DEV\" ]; then export PS3DEV=/usr/local/ps3dev; export PATH=$PS3DEV/bin:$PS3DEV/ppu/bin:$PATH; fi; " +
            "if command -v pkgbuilder >/dev/null 2>&1; then pkgbuilder . || true; " +
            "elif command -v pkgutil >/dev/null 2>&1; then echo 'Use pkgutil com um diretório PS3_GAME estruturado (veja README).' && pkgutil --help; " +
            "else echo 'pkg tools não encontradas no WSL. Instale o PSL1GHT (make install).' >&2; exit 1; fi 2>&1";
        return await RunWslAsync(script, projectRoot, log, token);
    }

    /// <summary>Quick environment probe: does WSL have the PS3 toolchain on PATH?</summary>
    public async Task<(bool ok, string message)> ProbeToolchainAsync()
    {
        try
        {
            var result = await ProcessRunner.RunAsync("wsl.exe",
                ["bash", "-lc", "command -v ppu-gcc >/dev/null 2>&1 && echo OK || echo MISSING"],
                timeoutMs: 20000);
            var ok = result.StandardOutput.Contains("OK");
            return (ok, ok
                ? "ppu-gcc disponível no WSL."
                : "ppu-gcc não encontrado no WSL — instale a ps3toolchain (aba Dependencies).");
        }
        catch (Exception ex)
        {
            return (false, "WSL indisponível: " + ex.Message);
        }
    }

    private async Task<int> RunWslAsync(string shellCommand, string workingDir, Action<string> log, CancellationToken token)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo("wsl.exe")
            {
                Arguments = "-e bash -lc \"" + shellCommand.Replace("\"", "\\\"") + "\"",
                WorkingDirectory = workingDir,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            },
            EnableRaisingEvents = true
        };
        _activeProcess = process;
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            _log.AppendLine(e.Data);
            log(e.Data);
            LineLogged?.Invoke(e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            var line = "[stderr] " + e.Data;
            _log.AppendLine(line);
            log(line);
            LineLogged?.Invoke(line);
        };
        try
        {
            if (!process.Start()) throw new InvalidOperationException("Não foi possível iniciar o wsl.exe.");
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            using var registration = token.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch { } });
            await process.WaitForExitAsync(token);
            return process.ExitCode;
        }
        finally { _activeProcess = null; }
    }

    /// <summary>Converts a Windows path to the /mnt/c-style path used inside WSL.</summary>
    public static string ToWslPath(string windowsPath)
    {
        var full = Path.GetFullPath(windowsPath).TrimEnd(Path.DirectorySeparatorChar);
        if (full.Length >= 2 && full[1] == ':')
        {
            var drive = char.ToLowerInvariant(full[0]);
            var rest = full[2..].Replace('\\', '/');
            return $"/mnt/{drive}{rest}";
        }
        return full.Replace('\\', '/');
    }

    public void Cancel()
    {
        try { if (_activeProcess is { HasExited: false }) _activeProcess.Kill(true); } catch { }
    }
}

using System.IO;
using PS3PortStudio.Models;

namespace PS3PortStudio.Services;

/// <summary>Progress of a single dependency installation.</summary>
public sealed record DependencyInstallProgress(
    string DependencyId,
    string Phase,
    double? Fraction,
    string Message);

/// <summary>
/// Installs dependencies using winget (official Windows package manager) or a direct
/// download from the official site. Each install re-checks that the tool is genuinely
/// missing before doing anything, honouring the rule of never replacing existing tools.
/// </summary>
public sealed class DependencyInstaller
{
    public event Action<DependencyInstallProgress>? Progress;
    public event Action<string>? Log;

    private static readonly string DownloadRoot = Path.Combine(
        Path.GetTempPath(), "PS3PortStudio", "downloads");

    /// <summary>True when winget is usable on this machine.</summary>
    public async Task<bool> IsWingetAvailableAsync()
    {
        try
        {
            var result = await ProcessRunner.RunAsync("winget", ["--version"], timeoutMs: 10000);
            return result.Succeeded;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Installs a single dependency. Returns true on success.
    /// Refuses to touch anything that is already installed.
    /// </summary>
    public async Task<bool> InstallAsync(DependencyInfo dependency, CancellationToken cancellationToken)
    {
        var onLog = Log;
        var onProgress = Progress;

        // Safety gate: never touch an installed tool.
        var (existing, _) = await DependencyManager.DetectOnePublic(dependency);
        if (existing is not null && dependency.State is DependencyState.Installed)
        {
            onLog?.Invoke($"[{dependency.Name}] Já instalado em {existing}. Nada a fazer.");
            return true;
        }

        switch (dependency.InstallMethod)
        {
            case InstallMethod.Winget:
                return await InstallViaWingetAsync(dependency, cancellationToken);
            case InstallMethod.DirectDownload:
                return await InstallViaDownloadAsync(dependency, cancellationToken);
            case InstallMethod.Wsl:
            case InstallMethod.Manual:
            default:
                onLog?.Invoke($"[{dependency.Name}] Instalação manual necessária. {dependency.ManualInstructions}");
                return false;
        }
    }

    private async Task<bool> InstallViaWingetAsync(DependencyInfo dependency, CancellationToken cancellationToken)
    {
        var onLog = Log;
        var onProgress = Progress;

        if (string.IsNullOrWhiteSpace(dependency.WingetId))
        {
            onLog?.Invoke($"[{dependency.Name}] Sem ID winget configurado.");
            return false;
        }

        onProgress?.Invoke(new DependencyInstallProgress(dependency.Id, "install", null, $"Executando winget install {dependency.WingetId}"));
        onLog?.Invoke($"[{dependency.Name}] winget install {dependency.WingetId} …");

        try
        {
            var arguments = new List<string>
            {
                "install", "--id", dependency.WingetId,
                "--exact", "--accept-source-agreements", "--accept-package-agreements",
                "--silent", "--disable-interactivity"
            };
            var result = await ProcessRunner.RunAsync(
                "winget", arguments,
                timeoutMs: 30 * 60 * 1000,
                cancellationToken: cancellationToken,
                onOutput: line => onLog?.Invoke($"[winget] {line}"));

            if (!result.Succeeded)
            {
                onLog?.Invoke($"[{dependency.Name}] winget terminou com código {result.ExitCode}.");
                onLog?.Invoke($"[{dependency.Name}] Dica: se o winget falhar, instale manualmente de {dependency.OfficialUrl}");
                return false;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            onLog?.Invoke($"[{dependency.Name}] ERRO no winget: {ex.Message}");
            return false;
        }

        // Re-detect to confirm the install actually worked.
        var (path, version) = await DependencyManager.DetectOnePublic(dependency);
        var ok = path is not null;
        onProgress?.Invoke(new DependencyInstallProgress(dependency.Id, ok ? "done" : "failed", null,
            ok ? $"Instalado em {path}" : "winget terminou mas o executável não foi encontrado — pode ser necessário reiniciar o app"));
        onLog?.Invoke(ok
            ? $"[{dependency.Name}] Instalado com sucesso: {path} ({version})"
            : $"[{dependency.Name}] winget concluiu, mas a detecção falhou. Reinicie o aplicativo para atualizar o PATH.");
        return ok;
    }

    private async Task<bool> InstallViaDownloadAsync(DependencyInfo dependency, CancellationToken cancellationToken)
    {
        var onLog = Log;
        var onProgress = Progress;

        if (string.IsNullOrWhiteSpace(dependency.DirectDownloadUrl))
        {
            onLog?.Invoke($"[{dependency.Name}] Sem URL de download configurada.");
            return false;
        }

        using var downloader = new Downloader();
        var fileName = dependency.DirectDownloadUrl.Split('/').Last();
        var destination = Path.Combine(DownloadRoot, fileName);

        onProgress?.Invoke(new DependencyInstallProgress(dependency.Id, "download", 0, $"Baixando {fileName}"));
        onLog?.Invoke($"[{dependency.Name}] Baixando {dependency.DirectDownloadUrl}");

        try
        {
            var finalProgress = new Progress<DownloadProgress>(p =>
                onProgress?.Invoke(new DependencyInstallProgress(
                    dependency.Id, "download", p.Fraction,
                    $"Baixando {fileName} — {p.DownloadedBytes / 1024 / 1024} MB" +
                    (p.TotalBytes > 0 ? $" de {p.TotalBytes / 1024 / 1024} MB" : ""))));
            await downloader.DownloadAsync(dependency.DirectDownloadUrl, destination, finalProgress, null, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            onLog?.Invoke($"[{dependency.Name}] ERRO no download: {ex.Message}");
            onProgress?.Invoke(new DependencyInstallProgress(dependency.Id, "failed", null, ex.Message));
            return false;
        }

        onProgress?.Invoke(new DependencyInstallProgress(dependency.Id, "install", null, "Executando instalador…"));
        try
        {
            int exitCode;
            if (dependency.IsArchive)
            {
                var extractDir = Path.Combine(DownloadRoot, Path.GetFileNameWithoutExtension(fileName));
                Directory.CreateDirectory(extractDir);
                onLog?.Invoke($"[{dependency.Name}] Extraindo para {extractDir}");
                System.IO.Compression.ZipFile.ExtractToDirectory(destination, extractDir, overwriteFiles: true);
                onProgress?.Invoke(new DependencyInstallProgress(dependency.Id, "done", null, $"Extraído em {extractDir}"));
                onLog?.Invoke($"[{dependency.Name}] Extraído. Adicione {dependency.ArchiveBinarySubPath ?? "(raiz do arquivo)"} ao PATH se necessário.");
                return true;
            }
            else
            {
                var result = await ProcessRunner.RunAsync(destination, dependency.InstallArguments, timeoutMs: 30 * 60 * 1000, cancellationToken: cancellationToken);
                exitCode = result.ExitCode;
            }

            if (exitCode != 0)
            {
                onLog?.Invoke($"[{dependency.Name}] Instalador terminou com código {exitCode}.");
                onProgress?.Invoke(new DependencyInstallProgress(dependency.Id, "failed", null, $"exit code {exitCode}"));
                return false;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            onLog?.Invoke($"[{dependency.Name}] ERRO na instalação: {ex.Message}");
            onProgress?.Invoke(new DependencyInstallProgress(dependency.Id, "failed", null, ex.Message));
            return false;
        }

        var (detectedPath, detectedVersion) = await DependencyManager.DetectOnePublic(dependency);
        var success = detectedPath is not null;
        onProgress?.Invoke(new DependencyInstallProgress(dependency.Id, success ? "done" : "failed", null,
            success ? $"Instalado em {detectedPath}" : "Instalador concluiu mas detecção falhou (PATH pode exigir reinício)"));
        return success;
    }
}

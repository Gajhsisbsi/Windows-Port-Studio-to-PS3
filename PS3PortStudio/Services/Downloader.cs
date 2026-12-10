using System.IO;
using System.Net.Http;
using System.Security.Cryptography;

namespace PS3PortStudio.Services;

public sealed record DownloadProgress(long TotalBytes, long DownloadedBytes)
{
    public double? Fraction => TotalBytes > 0 ? (double)DownloadedBytes / TotalBytes : null;
}

/// <summary>
/// Small wrapper over HttpClient for downloading official installers with progress
/// reporting and optional SHA-256 verification.
/// </summary>
public sealed class Downloader : IDisposable
{
    private readonly HttpClient _http;

    public Downloader()
    {
        _http = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = System.Net.DecompressionMethods.All
        })
        {
            Timeout = TimeSpan.FromMinutes(15)
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("PS3WindowsPortStudio/0.4 (+https://github.com)");
    }

    public async Task<string> DownloadAsync(
        string url,
        string destinationFile,
        IProgress<DownloadProgress>? progress = null,
        string? expectedSha256 = null,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destinationFile)!);
        var tempFile = destinationFile + ".part";

        using (var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? -1;

            await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var output = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
            {
                var buffer = new byte[81920];
                long downloaded = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    downloaded += read;
                    progress?.Report(new DownloadProgress(total, downloaded));
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(expectedSha256))
        {
            var actual = await ComputeSha256Async(tempFile, cancellationToken);
            if (!string.Equals(actual, expectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(tempFile);
                throw new InvalidDataException(
                    $"Falha na verificação de integridade (SHA-256). Esperado: {expectedSha256}, obtido: {actual}.");
            }
        }

        if (File.Exists(destinationFile)) File.Delete(destinationFile);
        File.Move(tempFile, destinationFile);
        return destinationFile;
    }

    public static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public void Dispose() => _http.Dispose();
}

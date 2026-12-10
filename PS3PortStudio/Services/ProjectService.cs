using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using PS3PortStudio.Models;
using PS3PortStudio.Services;

namespace PS3PortStudio;

/// <summary>
/// Project management for the PC → PS3 workflow: import existing source folders,
/// clone repositories, classify source availability and export the ported tree.
/// </summary>
public sealed class ProjectService
{
    public string ProjectsRoot { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PS3PortStudio", "Projects");

    public ProjectService() => Directory.CreateDirectory(ProjectsRoot);

    /// <summary>Imports an existing folder as a project (does not move or copy files).</summary>
    public ProjectInfo Import(string path)
    {
        if (!Directory.Exists(path)) throw new DirectoryNotFoundException("A pasta selecionada não existe.");
        var project = new ProjectInfo(Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar)), path)
        {
            SourceKind = CodeAnalyzerService.DetectSourceKind(path)
        };
        return project;
    }

    /// <summary>Creates a new empty port project (kept under the studio's Projects root).</summary>
    public ProjectInfo Create(string name)
    {
        name = (name ?? "").Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, @"^[A-Za-z0-9_-]{2,48}$"))
            throw new ArgumentException("Use de 2 a 48 caracteres: letras sem acento, números, hífen ou underline.");
        var root = Path.Combine(ProjectsRoot, name);
        if (Directory.Exists(root)) throw new IOException("Já existe um projeto com esse nome.");
        Directory.CreateDirectory(root);
        foreach (var folder in new[] { "source", "assets", "docs", "build" })
            Directory.CreateDirectory(Path.Combine(root, folder));

        File.WriteAllText(Path.Combine(root, "README.md"), $"""
# {name}

Projeto de portabilidade **PC → PlayStation 3** gerenciado pelo PS3 Port Studio.

- `source/`: código-fonte a ser portado
- `assets/`: recursos (inclua ICON0.PNG 320x176 para o XMB)
- `docs/`: documentação do port
- `build/`: saída local (EBOOT.BIN, .elf, .pkg)

Um port exige código-fonte com direitos compatíveis, adaptação x86→PPU/SPU,
substituição de DirectX→RSX, áudio→cellAudio, entrada→cellPad e testes reais.
""");
        File.WriteAllText(Path.Combine(root, ".gitignore"),
            "build/*\n!build/.gitkeep\n*.o\n*.obj\n*.exe\n*.elf\n*.self\n*.pkg\n.ps3studio/\n");
        File.WriteAllText(Path.Combine(root, "build", ".gitkeep"), "");

        return new ProjectInfo(name, root) { SourceKind = ProjectSourceKind.HasSource };
    }

    /// <summary>Clones a Git repository into the projects root (requires git.exe).</summary>
    public async Task<ProjectInfo> CloneAsync(string repositoryUrl, IProgress<string>? progress, CancellationToken token)
    {
        var git = DependencyManager.FindExecutable("git.exe") ?? DependencyManager.FindExecutable("git");
        if (git is null)
            throw new InvalidOperationException("Git não encontrado no PATH. Instale pelo gerenciador de dependências.");

        // Derive a sane folder name from the URL.
        var tail = repositoryUrl.TrimEnd('/').Split('/').Last();
        if (tail.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) tail = tail[..^4];
        tail = System.Text.RegularExpressions.Regex.Replace(tail, @"[^A-Za-z0-9_-]", "-");
        if (tail.Length is < 2 or > 48) tail = "ClonedRepo";

        var root = Path.Combine(ProjectsRoot, tail);
        var attempt = 1;
        while (Directory.Exists(root))
        {
            attempt++;
            if (attempt > 99) throw new IOException("Não foi possível derivar um nome de pasta livre.");
            root = Path.Combine(ProjectsRoot, $"{tail}-{attempt}");
        }

        progress?.Report($"Clonando {repositoryUrl} → {root}");
        var result = await ProcessRunner.RunAsync(git,
            ["clone", "--progress", repositoryUrl, root],
            timeoutMs: 15 * 60 * 1000,
            cancellationToken: token,
            onOutput: line => progress?.Report(line));

        if (result.ExitCode != 0)
            throw new IOException($"git clone falhou (código {result.ExitCode}). Verifique a URL e suas credenciais.");

        progress?.Report("Clone concluído.");
        return new ProjectInfo(tail, root) { SourceKind = CodeAnalyzerService.DetectSourceKind(root) };
    }

    /// <summary>Detects the source kind on demand (re-classification).</summary>
    public void RefreshClassification(ProjectInfo project)
    {
        project.SourceKind = CodeAnalyzerService.DetectSourceKind(project.RootPath);
    }

    /// <summary>Opens a folder in Windows Explorer (creates it when missing).</summary>
    public void OpenInDir(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Não foi possível abrir a pasta: {ex.Message}", ex);
        }
    }

    public string ExportZip(ProjectInfo project, string destinationZip)
    {
        var root = Path.GetFullPath(project.RootPath).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var destination = Path.GetFullPath(destinationZip);
        if (destination.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Salve o ZIP fora da pasta do projeto.");
        if (File.Exists(destination)) File.Delete(destination);
        ZipFile.CreateFromDirectory(project.RootPath, destination, CompressionLevel.Optimal, false);
        return destination;
    }
}

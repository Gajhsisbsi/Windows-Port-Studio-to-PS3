using System.IO;
using System.Text;
using PS3PortStudio.Models;

namespace PS3PortStudio.Services;

/// <summary>
/// Builds the AI system prompt and project context for PC → PlayStation 3 porting.
/// </summary>
public static class ProjectContextBuilder
{
    private static readonly string[] TextExtensions =
    [
        ".c", ".h", ".cpp", ".hpp", ".cc", ".cxx", ".inl",
        ".cmake", ".txt", ".md", ".json", ".xml", ".yml", ".yaml", ".ini", ".py", ".sh", ".bat", ".ps1"
    ];

    private const int MaxFileBytes = 96 * 1024;
    private const int MaxTotalBytes = 400 * 1024;

    /// <summary>Specialist system prompt for PC → PS3 portability.</summary>
    public static string BuildSystemPrompt(ProjectInfo? project, string projectContext)
    {
        var sb = new StringBuilder();
        sb.AppendLine("""
            Você é o assistente de IA do PS3 Port Studio, especializado em PORTAR JOGOS DE PC PARA O PLAYSTATION 3.

            Direção do port: DO PC PARA O PS3 (não o contrário).
            - CPU: x86/x64 → PowerPC/PPU (big-endian, 32-bit) e, quando útil, as SPUs do Cell (memória local 256 KB, DMA explícito).
            - GPU: DirectX 9/11/12 ou OpenGL/Vulkan → RSX via GCM (PSL1GHT/tiny3d).
            - Áudio: XAudio2/WASAPI/DirectSound/OpenAL → cellAudio.
            - Entrada: XInput/DirectInput → cellPad (DualShock 3).
            - Sistema de arquivos: Win32 → sys_fs (cellFs*), caminhos minúsculos, sem letras de unidade.
            - Threads: Win32 threads → pthreads / sys_ppu_thread no PPU.
            - SIMD: SSE/AVX → AltiVec (VMX) no PPU ou intrinsics de SPU.
            - Memória: PS3 tem 256 MB de RAM do sistema + 256 MB de VRAM do RSX (sem swap). Auditar alocações.

            Suas tarefas:
            - Analisar código-fonte C/C++ e apontar incompatibilidades com o PS3.
            - Explicar erros de compilação da toolchain PS3 (ppu-gcc / PSL1GHT).
            - Propor adaptações concretas de APIs do PC para as do PS3, com código quando possível.
            - Ajudar a configurar a toolchain PS3 e o Makefile PSL1GHT.
            - Estruturar o plano de portabilidade e revisar progresso.

            Regras:
            - Seja técnico, direto e honesto. Não invente APIs do PS3 nem prometa automação mágica.
            - Se o projeto NÃO tiver código-fonte (só binários), diga claramente que portabilidade exige engenharia reversa/obtenção dos fontes e que isso está fora do escopo automático.
            - Para criação/edição de arquivos, mostre o conteúdo e AGUARDE autorização — a aplicação grava apenas quando o usuário aprova.
            - Nunca afirme que modificou arquivos por conta própria.
            """);

        if (project is not null)
        {
            sb.AppendLine();
            sb.AppendLine("## Projeto aberto");
            sb.AppendLine(projectContext);
        }
        else
        {
            sb.AppendLine();
            sb.AppendLine("Nenhum projeto aberto. Peça ao usuário para importar o código-fonte do jogo de PC em Project Manager.");
        }

        return sb.ToString();
    }

    public static string BuildProjectContext(ProjectInfo project, DependencyManager? dependencies = null, AnalysisReport? report = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Nome: {project.Name}");
        sb.AppendLine($"Caminho: {project.RootPath}");
        sb.AppendLine("Disponibilidade de fonte: " + project.SourceKind switch
        {
            ProjectSourceKind.HasSource => "código-fonte disponível",
            ProjectSourceKind.BinariesOnly => "apenas binários (exige engenharia reversa — fora do escopo automático)",
            _ => "desconhecida"
        });
        sb.AppendLine();

        sb.AppendLine("### Estrutura de arquivos");
        sb.AppendLine(BuildTree(project.RootPath, 400));
        sb.AppendLine();

        sb.AppendLine("### Arquivos principais");
        var total = 0;
        foreach (var file in EnumerateRelevantFiles(project.RootPath))
        {
            if (total >= MaxTotalBytes) break;
            try
            {
                var info = new FileInfo(file);
                var relative = Path.GetRelativePath(project.RootPath, file).Replace('\\', '/');
                var take = info.Length > MaxFileBytes ? 16 * 1024 : MaxFileBytes;
                sb.AppendLine($"\n--- {relative}{(info.Length > MaxFileBytes ? " (início)" : "")} ---");
                AppendFileHead(sb, file, take);
                total += (int)Math.Min(info.Length, MaxFileBytes);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        if (report is not null)
        {
            sb.AppendLine();
            sb.AppendLine("### Relatório de análise PC→PS3");
            sb.AppendLine($"Críticos: {report.CriticalCount} · Avisos: {report.WarningCount} · Infos: {report.InfoCount}");
            foreach (var finding in report.Findings.Take(40))
                sb.AppendLine($"- [{finding.Severity}] {finding.Title} ({finding.RelativePath}:{finding.Line}) → {finding.Suggestion.Summary}");
        }

        if (dependencies is not null)
        {
            sb.AppendLine();
            sb.AppendLine("### Ambiente (ferramentas)");
            var ok = dependencies.Dependencies.Where(d => d.State == DependencyState.Installed).Select(d => d.Name);
            var missing = dependencies.Dependencies.Where(d => d.State == DependencyState.NotInstalled).Select(d => d.Name);
            sb.AppendLine("Disponíveis: " + (ok.Any() ? string.Join(", ", ok) : "nenhuma"));
            sb.AppendLine("Faltando: " + (missing.Any() ? string.Join(", ", missing) : "nenhuma"));
        }

        return sb.ToString();
    }

    private static void AppendFileHead(StringBuilder sb, string file, int maxBytes)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            var buffer = new byte[Math.Min(maxBytes, stream.Length)];
            stream.Read(buffer);
            sb.AppendLine(Encoding.UTF8.GetString(buffer).TrimEnd());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            sb.AppendLine($"(não foi possível ler: {ex.Message})");
        }
    }

    private static readonly string[] SourceExtensions =
        [".c", ".h", ".cpp", ".hpp", ".cc", ".cxx", ".inl"];

    private static IEnumerable<string> EnumerateRelevantFiles(string root)
    {
        foreach (var file in new[] { Path.Combine(root, "Makefile"), Path.Combine(root, "README.md") })
            if (File.Exists(file)) yield return file;

        foreach (var folder in new[] { "source", "src", "include", "docs" })
        {
            var dir = Path.Combine(root, folder);
            if (!Directory.Exists(dir)) continue;
            foreach (var file in SafeEnumerate(dir))
                if (TextExtensions.Contains(Path.GetExtension(file).ToLowerInvariant()))
                    yield return file;
        }
    }

    private static IEnumerable<string> SafeEnumerate(string directory)
    {
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(directory, "*.*", SearchOption.AllDirectories); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { yield break; }

        var sorted = new List<string>();
        foreach (var file in files)
        {
            try { sorted.Add(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        foreach (var file in sorted.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            yield return file;
    }

    private static string BuildTree(string root, int maxEntries)
    {
        var sb = new StringBuilder();
        var count = 0;
        void Walk(string directory, string indent)
        {
            if (count >= maxEntries) return;
            try
            {
                var entries = Directory.EnumerateFileSystemEntries(directory)
                    .OrderBy(e => Directory.Exists(e) ? 0 : 1).ThenBy(e => e).Take(80);
                foreach (var entry in entries)
                {
                    if (count >= maxEntries) break;
                    var name = Path.GetFileName(entry);
                    if (name is "bin" or "obj" or ".git" or ".vs" or "build" or "node_modules") continue;
                    if (Directory.Exists(entry)) { sb.AppendLine($"{indent}{name}/"); count++; Walk(entry, indent + "  "); }
                    else { sb.AppendLine($"{indent}{name}"); count++; }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        sb.AppendLine($"{Path.GetFileName(root)}/");
        Walk(root, "  ");
        return sb.ToString();
    }
}

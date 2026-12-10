using System.IO;
using System.Text.RegularExpressions;
using PS3PortStudio.Models;

namespace PS3PortStudio.Services;

/// <summary>
/// Real source-code analyzer for PC → PS3 portability. Scans the project tree with
/// pattern rules and produces a severity-ranked report of incompatibilities
/// (graphics, audio, input, threads, SIMD, endianness, memory, dependencies).
/// This is genuine static scanning — not a simulation.
/// </summary>
public sealed class CodeAnalyzerService
{
    private static readonly string[] SourceExtensions =
    [
        ".c", ".h", ".cpp", ".hpp", ".cc", ".cxx", ".inl", ".m", ".mm"
    ];

    private static readonly string[] ProjectExtensions =
    [
        ".cmake", ".txt", ".json", ".xml", ".vcxproj", ".props", ".sln"
    ];

    private const long MaxFileBytes = 4 * 1024 * 1024;
    private const int MaxFiles = 4000;

    /// <summary>Determines whether the project has source code or only binaries.</summary>
    public static ProjectSourceKind DetectSourceKind(string rootPath)
    {
        var hasSource = false;
        var hasBinary = false;
        try
        {
            foreach (var file in Directory.EnumerateFiles(rootPath, "*.*", SearchOption.AllDirectories))
            {
                var ext = Path.GetExtension(file).ToLowerInvariant();
                var name = Path.GetFileName(file).ToLowerInvariant();

                if (SourceExtensions.Contains(ext)) { hasSource = true; }
                else if (ext is ".exe" or ".dll" or ".lib" or ".so" or ".pdb" or ".ipa" || name.EndsWith(".pak"))
                {
                    hasBinary = true;
                }

                if (hasSource) break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        return hasSource ? ProjectSourceKind.HasSource
             : hasBinary ? ProjectSourceKind.BinariesOnly
             : ProjectSourceKind.Unknown;
    }

    /// <summary>Runs the full analysis and returns the report.</summary>
    public AnalysisReport Analyze(ProjectInfo project, Action<string>? progress = null)
    {
        var findings = new List<AnalyzerFinding>();
        var filesScanned = 0;
        var linesScanned = 0L;

        foreach (var file in SafeEnumerateSources(project.RootPath))
        {
            if (filesScanned >= MaxFiles) break;
            try
            {
                var info = new FileInfo(file);
                if (info.Length > MaxFileBytes) continue;

                var relative = Path.GetRelativePath(project.RootPath, file).Replace('\\', '/');
                progress?.Invoke($"Analisando {relative}…");

                var text = File.ReadAllText(file);
                var lines = text.Split('\n');
                var isSource = SourceExtensions.Contains(Path.GetExtension(file).ToLowerInvariant());

                if (isSource)
                {
                    filesScanned++;
                    linesScanned += lines.Length;
                    ScanSourceFile(relative, lines, findings);
                }
                else
                {
                    ScanProjectFile(relative, text, findings);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        // Project-level heuristics
        if (!project.HasSourceKind(ProjectSourceKind.HasSource))
        {
            findings.Add(new AnalyzerFinding
            {
                Category = FindingCategory.Project,
                Severity = FindingSeverity.Critical,
                Title = "Projeto sem código-fonte",
                Detail = "Nenhum arquivo-fonte C/C++ foi encontrado. Sem os fontes, não existe portabilidade automatizada: é preciso obter o código original (licença compatível) ou fazer engenharia reversa fora do escopo deste estúdio.",
                RelativePath = "(projeto)",
                Suggestion = new AnalyzerSuggestion(
                    "Obter o código-fonte",
                    "Confirme com o detentor dos direitos se o código pode ser portado. Ferramentas de decompilação não são integradas aqui.")
            });
        }

        progress?.Invoke("Análise concluída.");
        return new AnalysisReport
        {
            ProjectName = project.Name,
            RootPath = project.RootPath,
            GeneratedAt = DateTime.Now,
            Findings = findings
                .OrderByDescending(f => f.Severity)
                .ThenBy(f => f.RelativePath)
                .ToList(),
            FilesScanned = filesScanned,
            LinesScanned = (int)Math.Min(linesScanned, int.MaxValue)
        };
    }

    // ------------------------------------------------------------------
    // Per-file scans
    // ------------------------------------------------------------------

    private void ScanSourceFile(string relativePath, string[] lines, List<AnalyzerFinding> findings)
    {
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];

            // --- Graphics APIs ---
            if (line.Contains("d3d11", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("D3D11", StringComparison.Ordinal) ||
                line.Contains("ID3D11", StringComparison.Ordinal))
                AddFinding(findings, relativePath, i + 1, FindingCategory.Graphics, FindingSeverity.Critical,
                    "Direct3D 11 detectado",
                    "O PS3 usa a GPU RSX, que não roda D3D11. É preciso reescrever a camada gráfica para RSX via PSL1GHT/tiny3d.",
                    "Substituir por RSX", "Use a API RSX do PSL1GHT (gcm_sys/rsx) ou a biblioteca tiny3d. Shaders HLSL precisam ser reescritos em Cg/RSX shaders.");

            else if (line.Contains("d3d9", StringComparison.OrdinalIgnoreCase) || line.Contains("IDirect3D9", StringComparison.Ordinal))
                AddFinding(findings, relativePath, i + 1, FindingCategory.Graphics, FindingSeverity.Critical,
                    "Direct3D 9 detectado",
                    "RSX não expõe D3D9. A camada de renderização precisa ser reescrita para o pipeline do RSX.",
                    "Substituir por RSX", "Mapeie o pipeline fixo do D3D9 para chamadas RSX/tiny3d; revisite estados, blend modes e formatos de textura.");

            else if (line.Contains("ID3D12", StringComparison.Ordinal) || line.Contains("dxgi", StringComparison.OrdinalIgnoreCase))
                AddFinding(findings, relativePath, i + 1, FindingCategory.Graphics, FindingSeverity.Critical,
                    "Direct3D 12 / DXGI detectado",
                    "D3D12 é exclusivo de Windows/Xbox. O RSX não tem equivalente direto de command lists.",
                    "Redesenhar render", "Concentre-se em uma camada de render própria sobre RSX; command buffers D3D12 não mapeiam 1:1.");

            else if (line.Contains("vulkan", StringComparison.OrdinalIgnoreCase) || line.Contains("VkInstance", StringComparison.Ordinal))
                AddFinding(findings, relativePath, i + 1, FindingCategory.Graphics, FindingSeverity.Critical,
                    "Vulkan detectado",
                    "Não existe driver Vulkan para RSX em homebrew. A camada gráfica deve ser reescrita.",
                    "Reescrever para RSX", "Porte para RSX/tiny3d via PSL1GHT; avaliar pipeline fixo pode simplificar a adaptação.");

            else if (line.Contains("wglSwapBuffers", StringComparison.OrdinalIgnoreCase) ||
                     line.Contains("OpenGL", StringComparison.OrdinalIgnoreCase) ||
                     line.Contains("glBegin", StringComparison.Ordinal))
                AddFinding(findings, relativePath, i + 1, FindingCategory.Graphics, FindingSeverity.Warning,
                    "OpenGL detectado",
                    "Não há driver OpenGL completo para RSX em homebrew. Render paths OpenGL precisam ser reescritos.",
                    "Portar para RSX", "Se o jogo usa pipeline fixo, mapeie para tiny3d; se usa shaders GLSL, reescreva-os.");

            // --- Audio ---
            if (line.Contains("XAudio2", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("IXAudio2", StringComparison.Ordinal))
                AddFinding(findings, relativePath, i + 1, FindingCategory.Audio, FindingSeverity.Critical,
                    "XAudio2 detectado",
                    "No PS3 o áudio sai via cellAudio (SS* API). A camada de mixagem precisa ser adaptada.",
                    "Portar para cellAudio", "Use cellAudioInit/cellAudioAdd2chData ou a libaudio do PSL1GHT. Mapeie vozes XAudio2 para streams cellAudio.");

            else if (line.Contains("WASAPI", StringComparison.OrdinalIgnoreCase) ||
                     line.Contains("IAudioClient", StringComparison.Ordinal))
                AddFinding(findings, relativePath, i + 1, FindingCategory.Audio, FindingSeverity.Critical,
                    "WASAPI detectado",
                    "WASAPI é exclusivo do Windows. Adapte para cellAudio.",
                    "Portar para cellAudio", "Reimplemente o backend de áudio com cellAudio; atente à latência e aos formatos (float/int16).");

            else if (line.Contains("OpenAL", StringComparison.OrdinalIgnoreCase) || line.Contains("alGenBuffers", StringComparison.Ordinal))
                AddFinding(findings, relativePath, i + 1, FindingCategory.Audio, FindingSeverity.Warning,
                    "OpenAL detectado",
                    "Não existe backend OpenAL oficial para PS3 homebrew. É preciso um backend cellAudio próprio.",
                    "Adaptar backend", "Escreva um driver OpenAL→cellAudio ou substitua chamadas OpenAL por cellAudio direto.");

            else if (line.Contains("DirectSound", StringComparison.OrdinalIgnoreCase))
                AddFinding(findings, relativePath, i + 1, FindingCategory.Audio, FindingSeverity.Critical,
                    "DirectSound detectado",
                    "DirectSound não existe no PS3. Reescreva a saída de áudio.",
                    "Portar para cellAudio", "Substitua buffers DirectSound por streams cellAudio.");

            // --- Input ---
            if (line.Contains("XInput", StringComparison.OrdinalIgnoreCase) ||
                line.Contains("XINPUT_", StringComparison.Ordinal))
                AddFinding(findings, relativePath, i + 1, FindingCategory.Input, FindingSeverity.Critical,
                    "XInput detectado",
                    "O PS3 usa cellPad (controles Sixaxis/DualShock 3). Mapeamento e vibração diferem.",
                    "Portar para cellPad", "Use cellPadGetInfo/cellPadGetData; mapeie botões XInput→cellPad e trate deadzones.");

            else if (line.Contains("DirectInput", StringComparison.OrdinalIgnoreCase) ||
                     line.Contains("IDirectInput8", StringComparison.Ordinal))
                AddFinding(findings, relativePath, i + 1, FindingCategory.Input, FindingSeverity.Critical,
                    "DirectInput detectado",
                    "Substitua por cellPad.",
                    "Portar para cellPad", "Recrie o poll de controles com cellPad; reintroduza remapeamento.");

            else if (line.Contains("GetAsyncKeyState", StringComparison.Ordinal) || line.Contains("GetKeyboardState", StringComparison.Ordinal))
                AddFinding(findings, relativePath, i + 1, FindingCategory.Input, FindingSeverity.Warning,
                    "Input de teclado Win32 detectado",
                    "O PS3 não tem teclado nativo no jogo. Adapte para gamepad (cellPad).",
                    "Remapear para gamepad", "Traduza controles de teclado para botões do DualShock 3.");

            // --- Filesystem ---
            if (line.Contains("CreateFile", StringComparison.Ordinal) ||
                line.Contains("ReadFile", StringComparison.Ordinal) ||
                line.Contains("WriteFile", StringComparison.Ordinal))
                AddFinding(findings, relativePath, i + 1, FindingCategory.Filesystem, FindingSeverity.Warning,
                    "File I/O Win32 detectado",
                    "O PS3 usa sys_fs (cellFsOpen/cellFsRead/cellFsWrite). Caminhos e casos diferem.",
                    "Abstrair file I/O", "Crie uma camada io_* que no PS3 chama cellFs*; padronize caminhos minúsculos.");

            else if (line.Contains("FindFirstFile", StringComparison.Ordinal))
                AddFinding(findings, relativePath, i + 1, FindingCategory.Filesystem, FindingSeverity.Warning,
                    "Enumeração de arquivos Win32",
                    "Use cellFsOpendir/cellFsReaddir no PS3.",
                    "Abstrair listagem", "Mapeie FindFirstFile/FindNextFile para cellFsOpendir/cellFsReaddir.");

            // --- Threads ---
            if (line.Contains("CreateThread", StringComparison.Ordinal) ||
                line.Contains("_beginthreadex", StringComparison.Ordinal))
                AddFinding(findings, relativePath, i + 1, FindingCategory.Threads, FindingSeverity.Warning,
                    "Threads Win32 detectadas",
                    "No PPU use pthreads (suportado pelo PSL1GHT) ou sys_ppu_thread.",
                    "Portar para pthreads", "Mapeie CreateThread→pthread_create, eventos/CRITICAL_SECTION para mutex/condvar pthread.");

            else if (line.Contains("SetThreadAffinityMask", StringComparison.Ordinal) ||
                     line.Contains("SetThreadPriority", StringComparison.Ordinal))
                AddFinding(findings, relativePath, i + 1, FindingCategory.Threads, FindingSeverity.Info,
                    "Afinidade/prioridade de thread",
                    "O scheduler do PS3 difere; afinidade de núcleo não é configurável como no Windows.",
                    "Revisar scheduling", "Deixe o scheduler do PPU decidir; considere expor trabalho às SPUs quando fizer sentido.");

            // --- SIMD ---
            if (line.Contains("_mm_", StringComparison.Ordinal))
                AddFinding(findings, relativePath, i + 1, FindingCategory.Simd, FindingSeverity.Critical,
                    "Intrinsics SSE detectados",
                    "O PPU tem AltiVec (VMX) e as SPUs têm instruções vetoriais próprias — SSE não existe.",
                    "Portar para AltiVec/SPU", "Mapeie _mm_* para vec_* (AltiVec) no PPU ou para SPU intrinsics; valide precisão.");

            else if (line.Contains("__m128", StringComparison.Ordinal) || line.Contains("__m256", StringComparison.Ordinal))
                AddFinding(findings, relativePath, i + 1, FindingCategory.Simd, FindingSeverity.Critical,
                    "Tipos SIMD x86 detectados",
                    "__m128/__m256 são específicos x86. Reescreva com vec_float4 (AltiVec) ou vetores SPU.",
                    "Portar vetores", "Substitua por tipos AltiVec; atenue o uso de AVX (não disponível).");

            // --- Inline assembly ---
            if (Regex.IsMatch(line, @"__asm\s*[{(]|\basm\s*volatile\b|\basm\s*\("))
                AddFinding(findings, relativePath, i + 1, FindingCategory.Assembly, FindingSeverity.Critical,
                    "Assembly x86 inline detectado",
                    "Assembly x86 não roda no PowerPC. Cada bloco precisa ser reescrito ou substituído.",
                    "Reescrever em C/intrinsics", "Prefira C portável ou intrinsics AltiVec; se for caminho crítico, considere mover para SPU.");

            // --- Endianness / memory model ---
            if (Regex.IsMatch(line, @"reinterpret_cast<\s*(uint16_t|uint32_t|uint64_t|short|int|long|float|double)\s*\*>") ||
                Regex.IsMatch(line, @"\(\s*(uint32_t|DWORD|int)\s*\*\s*\)\s*\w+\s*[\[\)]"))
                AddFinding(findings, relativePath, i + 1, FindingCategory.Endianness, FindingSeverity.Warning,
                    "Possível pressuposto de little-endian",
                    "O PPU do PS3 é big-endian. Casts diretos de bytes lidos de arquivo/rede invertem a ordem.",
                    "Usar conversão explícita", "Use leitura byte-a-byte com __builtin_bswap32/64 ou funções portáveis; teste com dados reais.");

            if (Regex.IsMatch(line, @"\bstatic\s+assert\s*\(\s*sizeof\s*\(\s*\w+\s*\*\s*\)\s*==\s*8") ||
                line.Contains("sizeof(void*) == 8") || line.Contains("IsWow64Process", StringComparison.Ordinal))
                AddFinding(findings, relativePath, i + 1, FindingCategory.Memory, FindingSeverity.Warning,
                    "Pressuposto de 64-bit detectado",
                    "O PPU é 32-bit (ponteiros de 4 bytes). Códigos que assumem ponteiros de 8 bytes quebram.",
                    "Revisar tipos", "Use uintptr_t e tipos de largura fixa; teste estrutura layouts com offsetof.");

            if (Regex.IsMatch(line, @"\bnew\s+\w+\s*\[\s*(\d{3,}|\w{2,})\s*\]") ||
                Regex.IsMatch(line, @"\b(malloc|VirtualAlloc)\s*\(\s*\d{7,}"))
                AddFinding(findings, relativePath, i + 1, FindingCategory.Memory, FindingSeverity.Info,
                    "Alocação grande detectada",
                    "O PS3 tem 256 MB para o jogo (256 MB RSX à parte). Alocações grandes podem não caber.",
                    "Auditar memória", "Meça o footprint; considere streaming e compressão; reserve texturas para VRAM do RSX.");

            // --- Windows-only headers/libs ---
            if (Regex.IsMatch(line, @"#\s*include\s*[<""]?(windows\.h|winuser\.h|winbase\.h|d3d\d+\.h|xinput\.h|dsound\.h|dxgi\.h)"))
                AddFinding(findings, relativePath, i + 1, FindingCategory.Dependencies, FindingSeverity.Critical,
                    "Header específico do Windows",
                    "Headers Windows não existem no SDK do PS3.",
                    "Isolar código de plataforma", "Crie abstrações (platform/renderer/audio) e implemente backend PS3 com PSL1GHT.");
        }
    }

    private void ScanProjectFile(string relativePath, string text, List<AnalyzerFinding> findings)
    {
        // Look at build system hints
        if (text.Contains("SDL", StringComparison.OrdinalIgnoreCase) && relativePath.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
            AddFinding(findings, relativePath, 0, FindingCategory.Dependencies, FindingSeverity.Warning,
                "SDL detectado no build",
                "SDL1.2 teve port PS3 comunitário; SDL2 não. Verifique qual versão é usada.",
                "Avaliar SDL PS3", "Se SDL1.2, considere o port ps3dev; caso contrário, crie backend próprio sobre PSL1GHT.");

        if (relativePath.EndsWith(".vcxproj", StringComparison.OrdinalIgnoreCase))
            AddFinding(findings, relativePath, 0, FindingCategory.Project, FindingSeverity.Info,
                "Projeto do Visual Studio",
                "O studio vai gerar Makefile PSL1GHT; o .vcxproj é mantido apenas como referência do código original.",
                "Converter para Makefile", "Liste fontes/includes do .vcxproj e gere o Makefile PSL1GHT equivalente.");

        if (text.Contains("boost", StringComparison.OrdinalIgnoreCase))
            AddFinding(findings, relativePath, 0, FindingCategory.Dependencies, FindingSeverity.Warning,
                "Boost referenciado",
                "Boost não é parte do SDK PS3; portar bibliotecas pesadas é custoso.",
                "Reduzir dependências", "Avalie substituir por std:: e utilitários próprios.");
    }

    private void AddFinding(List<AnalyzerFinding> findings, string path, int line,
        FindingCategory category, FindingSeverity severity, string title, string detail,
        string suggestionTitle, string suggestionDetail)
    {
        // Cap repeated findings of the same title per file to keep the report readable.
        var count = findings.Count(f => f.RelativePath == path && f.Title == title);
        if (count >= 3) return;

        findings.Add(new AnalyzerFinding
        {
            Category = category,
            Severity = severity,
            Title = title,
            Detail = detail,
            RelativePath = path,
            Line = line,
            Suggestion = new AnalyzerSuggestion(suggestionTitle, suggestionDetail)
        });
    }

    private static IEnumerable<string> SafeEnumerateSources(string root)
    {
        var files = new List<string>();
        try
        {
            foreach (var dir in new[] { root }
                         .Concat(Directory.GetDirectories(root, "*", SearchOption.AllDirectories)
                             .Where(d =>
                             {
                                 var name = Path.GetFileName(d);
                                 return name is not ("bin" or "obj" or ".git" or ".vs" or "build" or "node_modules");
                             }))
                         .Take(2000))
            {
                try
                {
                    foreach (var f in Directory.EnumerateFiles(dir))
                    {
                        var ext = Path.GetExtension(f).ToLowerInvariant();
                        if (SourceExtensions.Contains(ext) || ProjectExtensions.Contains(ext))
                            files.Add(f);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        return files.Take(MaxFiles);
    }
}

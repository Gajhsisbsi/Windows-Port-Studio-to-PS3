using System.IO;
using System.Text.Json;
using PS3PortStudio.Models;

namespace PS3PortStudio.Services;

/// <summary>
/// Manages the porting plan: generates tasks from an analysis report, persists the
/// plan as portplan.json inside the project, and tracks progress.
/// </summary>
public sealed class PortPlanService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>Loads the plan for a project, or returns null when none exists.</summary>
    public PortPlan? Load(ProjectInfo project)
    {
        try
        {
            if (!File.Exists(project.PlanFile)) return null;
            var json = File.ReadAllText(project.PlanFile);
            return JsonSerializer.Deserialize<PortPlan>(json);
        }
        catch
        {
            return null;
        }
    }

    public void Save(ProjectInfo project, PortPlan plan)
    {
        Directory.CreateDirectory(project.StudioDir);
        plan.ProjectName = project.Name;
        File.WriteAllText(project.PlanFile, JsonSerializer.Serialize(plan, JsonOptions));
    }

    /// <summary>Creates a plan from an analysis report (replaces any previous plan).</summary>
    public PortPlan BuildFromReport(AnalysisReport report)
    {
        var plan = new PortPlan { ProjectName = report.ProjectName };

        // Always start with the fixed pipeline tasks.
        plan.Tasks.Add(new PortTask
        {
            Title = "Instalar toolchain PS3 (WSL2 + ps3toolchain + PSL1GHT)",
            Description = "Sem o cross-compiler PPU/SPU e o SDK PSL1GHT não há build para PS3. Siga o Gerenciador de Dependências.",
            Category = "Ambiente",
            Priority = PortTaskPriority.Critical
        });
        plan.Tasks.Add(new PortTask
        {
            Title = "Gerar estrutura homebrew (Makefile PSL1GHT + main.c)",
            Description = "Criar o esqueleto que compila com ppu-gcc e produz um executável PS3.",
            Category = "Estrutura",
            Priority = PortTaskPriority.Critical
        });

        // Group findings by category and create one task per meaningful group.
        foreach (var group in report.Findings
                     .Where(f => f.Severity != FindingSeverity.Info || f.Category != FindingCategory.Project)
                     .GroupBy(f => f.Category))
        {
            var category = group.Key;
            var critical = group.Any(f => f.Severity == FindingSeverity.Critical);
            var count = group.Count();
            var first = group.First();

            plan.Tasks.Add(new PortTask
            {
                Title = $"Adaptar {CategoryName(category)} ({count} ocorrência{(count > 1 ? "s" : "")})",
                Description = $"{first.Title}: {first.Suggestion.Summary}. {first.Suggestion.Detail}",
                Category = category.ToString(),
                Priority = critical ? PortTaskPriority.Critical : PortTaskPriority.High,
                SourceFile = first.RelativePath
            });
        }

        // Closing tasks of the pipeline.
        plan.Tasks.Add(new PortTask
        {
            Title = "Compilar para PS3 (make no WSL) e corrigir erros",
            Description = "Iterar até gerar o executável PS3 sem erros; use o log do Build & Package.",
            Category = "Build",
            Priority = PortTaskPriority.High
        });
        plan.Tasks.Add(new PortTask
        {
            Title = "Validar no RPCS3 antes do console",
            Description = "Rodar o build no emulador para capturar crashes e problemas visuais cedo.",
            Category = "Validação",
            Priority = PortTaskPriority.Normal
        });
        plan.Tasks.Add(new PortTask
        {
            Title = "Empacotar .pkg e instalar no PS3 (HEN)",
            Description = "Gerar o pacote instalável e transferir para o console via FTP/HEN.",
            Category = "Empacotamento",
            Priority = PortTaskPriority.Normal
        });

        return plan;
    }

    /// <summary>Adds a custom task typed by the user.</summary>
    public void AddCustomTask(ProjectInfo project, string title, string description, PortTaskPriority priority)
    {
        var plan = Load(project) ?? new PortPlan { ProjectName = project.Name };
        plan.Tasks.Add(new PortTask
        {
            Title = title,
            Description = description,
            Category = "Personalizada",
            Priority = priority,
            IsCustom = true
        });
        Save(project, plan);
    }

    /// <summary>Cycles a task status (Pending → InProgress → Done → Skipped → Pending).</summary>
    public void AdvanceTask(ProjectInfo project, string taskId)
    {
        var plan = Load(project);
        if (plan is null) return;
        var task = plan.Tasks.FirstOrDefault(t => t.Id == taskId);
        if (task is null) return;

        task.Status = task.Status switch
        {
            PortTaskStatus.Pending => PortTaskStatus.InProgress,
            PortTaskStatus.InProgress => PortTaskStatus.Done,
            PortTaskStatus.Done => PortTaskStatus.Skipped,
            _ => PortTaskStatus.Pending
        };
        Save(project, plan);
    }

    public void RemoveTask(ProjectInfo project, string taskId)
    {
        var plan = Load(project);
        if (plan is null) return;
        plan.Tasks.RemoveAll(t => t.Id == taskId);
        Save(project, plan);
    }

    private static string CategoryName(FindingCategory category) => category switch
    {
        FindingCategory.Graphics => "a camada gráfica (DirectX/GL → RSX)",
        FindingCategory.Audio => "o áudio (→ cellAudio)",
        FindingCategory.Input => "a entrada (→ cellPad)",
        FindingCategory.Filesystem => "o sistema de arquivos (→ sys_fs)",
        FindingCategory.Threads => "as threads (→ pthreads PPU)",
        FindingCategory.Simd => "o código SIMD (SSE → AltiVec/SPU)",
        FindingCategory.Assembly => "o assembly x86 inline",
        FindingCategory.Endianness => "a endianness (little → big-endian)",
        FindingCategory.Memory => "o modelo de memória (64→32-bit)",
        FindingCategory.Dependencies => "as dependências de bibliotecas",
        FindingCategory.Project => "a estrutura do projeto",
        _ => "outros pontos"
    };
}

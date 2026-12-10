using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using PS3PortStudio.Models;
using PS3PortStudio.Services;

namespace PS3PortStudio;

/// <summary>
/// Main window for the PC → PlayStation 3 porting pipeline:
/// Import → Analyze → Plan → Dependencies → Build (WSL) → Test (RPCS3) → Package (PKG) → Console (HEN).
/// </summary>
public partial class MainWindow : Window
{
    private readonly ProjectService _projects = new();
    private readonly DependencyManager _dependencies = new();
    private readonly Ps3BuildService _ps3Build = new();
    private readonly CodeAnalyzerService _analyzer = new();
    private readonly PortPlanService _planner = new();
    private readonly HomebrewTemplateService _templates = new();
    private readonly AiSettings _aiSettings = AiSettings.Load();
    private AiChatService? _ai;
    private readonly List<ChatMessage> _chat = new();

    private ProjectInfo? _activeProject;
    private AnalysisReport? _lastReport;
    private CancellationTokenSource? _buildCancellation;
    private CancellationTokenSource? _cloneCancellation;

    private TextBox? _buildLogBox;
    private TextBox? _chatBox;

    // Brushes
    private static readonly Brush CardBorder = new SolidColorBrush(Color.FromRgb(36, 56, 78));
    private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(145, 162, 181));
    private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(72, 224, 194));
    private static readonly Brush Danger = new SolidColorBrush(Color.FromRgb(255, 107, 107));
    private static readonly Brush Success = new SolidColorBrush(Color.FromRgb(74, 222, 128));
    private static readonly Brush Warning = new SolidColorBrush(Color.FromRgb(251, 191, 36));

    public MainWindow()
    {
        InitializeComponent();
        _ai = new AiChatService(_aiSettings);
        BuildNavigation();
        SelectNav(0);
    }

    // ════════════════════════════ Navigation ════════════════════════════

    private void BuildNavigation()
    {
        var stack = new StackPanel();
        AddNav(stack, "⌂  Dashboard", ShowDashboard);
        AddNav(stack, "▣  Projeto", () => ShowProjectManager());
        AddNav(stack, "✎  Analyzer", ShowAnalyzer);
        AddNav(stack, "☰  Plano de Port", ShowPlan);
        AddNav(stack, "⚙  Dependências", ShowDependencies);
        AddNav(stack, "⇧  Build & PKG", ShowBuild);
        AddNav(stack, "✦  Assistente IA", ShowAi);
        AddNav(stack, "▤  Academy", ShowAcademy);
        AddNav(stack, "◉  Console (HEN)", ShowConsole);
        NavigationPanel.Content = stack;
    }

    private readonly List<RadioButton> _navButtons = [];

    private void AddNav(StackPanel parent, string label, Action onSelect)
    {
        var radio = new RadioButton
        {
            Content = label,
            Style = (Style)FindResource("NavBtn"),
            GroupName = "nav",
            Margin = new Thickness(0, 2, 0, 2)
        };
        radio.Checked += (_, _) => onSelect();
        parent.Children.Add(radio);
        _navButtons.Add(radio);
    }

    private void SelectNav(int index)
    {
        if (index >= 0 && index < _navButtons.Count) _navButtons[index].IsChecked = true;
    }

    private void SetPage(string title, string subtitle, UIElement content)
    {
        HeaderTitle.Text = title;
        HeaderSubtitle.Text = subtitle;
        ActiveProjectLabel.Text = _activeProject?.Name ?? "—";
        SideStatus.Text = _activeProject is null
            ? "Nenhum projeto aberto"
            : $"Projeto: {_activeProject.Name}\nFontes: {(_activeProject.SourceKind == ProjectSourceKind.HasSource ? "sim" : _activeProject.SourceKind == ProjectSourceKind.BinariesOnly ? "não (só binários)" : "?")}";
        PageHost.Content = WrapScroll(content);
    }

    private static ScrollViewer WrapScroll(UIElement content) => new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Content = content
    };

    private void SetStatus(string message) => StatusText.Text = message;

    // ════════════════════════════ 1. DASHBOARD ════════════════════════════

    private void ShowDashboard()
    {
        var sp = new StackPanel();

        // Hero
        var hero = new StackPanel();
        hero.Children.Add(Txt("Leve jogos de PC ao PlayStation 3.", 23, true));
        hero.Children.Add(Txt("Pipeline completo: importar o código-fonte, analisar incompatibilidades (DirectX → RSX, x86 → PPU/SPU), planejar adaptações, compilar com a toolchain PS3, validar no RPCS3 e empacotar .pkg para o console.", 12.5, false, Muted));
        var heroActions = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        heroActions.Children.Add(ActionButton("＋ Novo port", () => { SelectNav(1); ShowProjectManager(true); }, true));
        heroActions.Children.Add(ActionButton("Importar pasta…", ImportFolder));
        heroActions.Children.Add(ActionButton("Verificar ferramentas", async () => { SelectNav(4); await CheckDependenciesAsync(); }));
        hero.Children.Add(heroActions);
        sp.Children.Add(Card(hero));

        // Pipeline status of the active project
        var pipeline = new StackPanel();
        pipeline.Children.Add(Txt("Pipeline do projeto", 16, true));
        if (_activeProject is null)
        {
            pipeline.Children.Add(Txt("Abra ou importe um projeto para ver o progresso.", 12, false, Muted));
        }
        else
        {
            var plan = _planner.Load(_activeProject);
            var reportExists = File.Exists(_activeProject.ReportFile);
            var steps = new (string label, bool done)[]
            {
                ("Projeto importado", true),
                ("Análise de compatibilidade", reportExists),
                ("Plano de port gerado", plan?.Tasks.Count > 0),
                ("Estrutura homebrew", _activeProject.IsPs3Homebrew),
                ("Build PS3 (WSL)", File.Exists(Path.Combine(_activeProject.RootPath, "EBOOT.BIN"))),
                ("Empacotado (.pkg)", Directory.EnumerateFiles(_activeProject.RootPath, "*.pkg", SearchOption.AllDirectories).Any())
            };
            var grid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            for (var i = 0; i < 3; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            for (var i = 0; i < 2; i++) grid.RowDefinitions.Add(new RowDefinition());
            for (var i = 0; i < steps.Length; i++)
            {
                var (label, done) = steps[i];
                var chip = new Border
                {
                    Background = done ? new SolidColorBrush(Color.FromRgb(20, 45, 38)) : (Brush)FindResource("PanelAlt"),
                    BorderBrush = done ? Success : CardBorder,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(12, 9, 12, 9),
                    Margin = new Thickness(0, 0, 10, 10),
                    Child = new StackPanel
                    {
                        Children =
                        {
                            Txt((done ? "✓ " : "○ ") + label, 12.5, done, done ? Success : Muted)
                        }
                    }
                };
                Grid.SetRow(chip, i / 3);
                Grid.SetColumn(chip, i % 3);
                grid.Children.Add(chip);
            }
            pipeline.Children.Add(grid);
            if (plan is { Tasks.Count: > 0 })
                pipeline.Children.Add(Txt($"Progresso do plano: {plan.DoneCount}/{plan.TotalCount} tarefas concluídas ({plan.ProgressPercent:0}%).", 12, false, Accent));
        }
        sp.Children.Add(Card(pipeline));

        // Stats
        var stats = new Grid { Margin = new Thickness(0, 2, 0, 12) };
        for (var i = 0; i < 3; i++) stats.ColumnDefinitions.Add(new ColumnDefinition());
        var known = _dependencies.Dependencies.Count(d => d.State != DependencyState.Unknown);
        var ok = _dependencies.Dependencies.Count(d => d.State == DependencyState.Installed);
        stats.Children.Add(StatCard("PROJETOS", _projects.ProjectsRoot != null && Directory.Exists(_projects.ProjectsRoot)
            ? Directory.GetDirectories(_projects.ProjectsRoot).Length.ToString() : "0", "na raiz do estúdio", 0));
        stats.Children.Add(StatCard("TOOLCHAIN", known == 0 ? "não verificada" : $"{ok}/{_dependencies.Dependencies.Count}",
            "WSL2 + PPU/SPU GCC + PSL1GHT", 1));
        stats.Children.Add(StatCard("IA", _ai is { IsConfigured: true } ? "pronta" : "não configurada",
            "Assistente PC → PS3", 2));
        sp.Children.Add(stats);

        // Honesty
        var honesty = new StackPanel();
        honesty.Children.Add(Txt("O que isto é — e o que não é", 16, true));
        honesty.Children.Add(Txt(
            "Isto é um ambiente de engenharia de portabilidade: análise estática real do código-fonte, plano de trabalho, toolchain PS3 no WSL, build e empacotamento. " +
            "NÃO é um conversor automático de executáveis: portar exige código-fonte com direitos compatíveis e adaptação substancial (arquitetura, gráficos, áudio, entrada, memória). " +
            "Projetos sem código-fonte são classificados como 'exigem engenharia reversa' e ficam fora do fluxo automático.",
            12.5, false, Muted));
        sp.Children.Add(Card(honesty));

        SetPage("Dashboard", "Pipeline de portabilidade PC → PlayStation 3.", sp);
    }

    private UIElement StatCard(string label, string value, string hint, int column)
    {
        var stack = new StackPanel();
        stack.Children.Add(Txt(label, 10.5, true, Muted));
        stack.Children.Add(Txt(value, 20, true, Accent));
        stack.Children.Add(Txt(hint, 10.5, false, Muted));
        var card = Card(stack, new Thickness(0, 0, 12, 0));
        Grid.SetColumn(card, column);
        return card;
    }

    // ════════════════════════════ 2. PROJECT MANAGER ════════════════════════════

    private void ImportFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Selecione a pasta do jogo/projeto de PC" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            _activeProject = _projects.Import(dialog.FolderName);
            _lastReport = null;
            SetStatus($"Projeto importado: {_activeProject.Name} — fontes: {_activeProject.SourceKind}");
            ShowProjectManager();
        }
        catch (Exception ex) { ShowError("Não foi possível importar", ex); }
    }

    private void ShowProjectManager(bool focusCreate = false)
    {
        var sp = new StackPanel();

        // Import / clone / create
        var create = new StackPanel();
        create.Children.Add(Txt("Trazer o jogo de PC", 17, true));
        create.Children.Add(Txt("Importe a pasta com o código-fonte (o app não move nem copia nada), clone um repositório Git ou crie um port vazio. O projeto é classificado automaticamente: com código-fonte, ou apenas binários (exige engenharia reversa).", 12, false, Muted));

        var actions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        actions.Children.Add(ActionButton("Importar pasta…", ImportFolder, true));
        create.Children.Add(actions);

        // Clone
        var urlBox = new TextBox { Text = "https://github.com/usuario/jogo", Width = 420 };
        var cloneErr = Txt("", 11.5, false, Danger);
        var cloneBtn = ActionButton("Clonar repositório", async () =>
        {
            try
            {
                cloneErr.Text = "";
                SetStatus("Clonando repositório…");
                var progress = new Progress<string>(line => SetStatus(line));
                _cloneCancellation = new CancellationTokenSource();
                _activeProject = await _projects.CloneAsync(urlBox.Text.Trim(), progress, _cloneCancellation.Token);
                _lastReport = null;
                SetStatus($"Clonado: {_activeProject.Name}");
                ShowProjectManager();
            }
            catch (OperationCanceledException) { SetStatus("Clone cancelado."); }
            catch (Exception ex) { cloneErr.Text = ex.Message; SetStatus("Falha no clone."); }
            finally { _cloneCancellation?.Dispose(); _cloneCancellation = null; }
        });
        var cloneRow = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = true };
        DockPanel.SetDock(cloneBtn, Dock.Right);
        cloneRow.Children.Add(cloneBtn);
        cloneRow.Children.Add(urlBox);
        create.Children.Add(cloneRow);
        create.Children.Add(cloneErr);

        // Create empty
        var nameBox = new TextBox { Text = "MeuPortPS3", Width = 260 };
        var createErr = Txt("", 11.5, false, Danger);
        var createBtn = ActionButton("Criar port vazio", () =>
        {
            try
            {
                _activeProject = _projects.Create(nameBox.Text);
                _lastReport = null;
                SetStatus($"Projeto criado: {_activeProject.Name}");
                ShowProjectManager();
            }
            catch (Exception ex) { createErr.Text = ex.Message; }
        });
        var createRow = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = false };
        DockPanel.SetDock(createBtn, Dock.Right);
        createRow.Children.Add(nameBox);
        createRow.Children.Add(createBtn);
        create.Children.Add(createRow);
        create.Children.Add(createErr);
        sp.Children.Add(Card(create));

        // Active project details
        if (_activeProject is not null)
        {
            var active = new StackPanel();
            active.Children.Add(Txt($"Projeto ativo: {_activeProject.Name}", 16, true));
            active.Children.Add(Txt(_activeProject.RootPath, 11.5, false, Muted));
            var kindText = _activeProject.SourceKind switch
            {
                ProjectSourceKind.HasSource => "✓ Código-fonte disponível — pode entrar no pipeline de port.",
                ProjectSourceKind.BinariesOnly => "⚠ Apenas binários — port exige engenharia reversa, fora do escopo automático.",
                _ => "? Classificação desconhecida — execute o Analyzer."
            };
            active.Children.Add(Txt(kindText, 12.5, false,
                _activeProject.SourceKind == ProjectSourceKind.HasSource ? Success : Warning));

            var activeActions = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            activeActions.Children.Add(ActionButton("Abrir pasta", () => _projects.OpenInDir(_activeProject.RootPath)));
            activeActions.Children.Add(ActionButton("Reclassificar fontes", () =>
            {
                _projects.RefreshClassification(_activeProject);
                SetStatus("Classificação atualizada.");
                ShowProjectManager();
            }));
            activeActions.Children.Add(ActionButton("Exportar ZIP", ExportProject));
            activeActions.Children.Add(ActionButton("Ir para o Analyzer", () => { SelectNav(2); ShowAnalyzer(); }, true));
            active.Children.Add(activeActions);
            sp.Children.Add(Card(active));
        }

        // Studio projects list
        var list = new StackPanel();
        list.Children.Add(Txt("Projetos do estúdio", 15, true));
        var listDir = _projects.ProjectsRoot;
        if (Directory.Exists(listDir))
        {
            foreach (var dir in Directory.GetDirectories(listDir).OrderBy(d => d))
            {
                var name = Path.GetFileName(dir);
                var isActive = _activeProject?.RootPath == dir;
                var row = new DockPanel { Margin = new Thickness(0, 4, 0, 2) };
                var buttons = new StackPanel { Orientation = Orientation.Horizontal };
                buttons.Children.Add(ActionButton(isActive ? "★ Ativo" : "Abrir", () =>
                {
                    _activeProject = _projects.Import(dir);
                    _lastReport = null;
                    SetStatus("Projeto ativo: " + _activeProject.Name);
                    ShowProjectManager();
                }, !isActive));
                DockPanel.SetDock(buttons, Dock.Right);
                row.Children.Add(buttons);
                row.Children.Add(Txt(name + (isActive ? "  (ativo)" : ""), 12.5, isActive));
                list.Children.Add(row);
            }
        }
        sp.Children.Add(Card(list));

        SetPage("Projeto", "Importe, clone ou crie o port a partir do código-fonte de PC.", sp);
        if (focusCreate) urlBox.Focus();
    }

    // ════════════════════════════ 3. ANALYZER ════════════════════════════

    private void ShowAnalyzer()
    {
        var sp = new StackPanel();

        var header = new StackPanel();
        header.Children.Add(Txt("Analyzer — compatibilidade PC → PS3", 18, true));
        header.Children.Add(Txt("Varredura estática real do código: DirectX/OpenGL/Vulkan, XAudio2/WASAPI, XInput/DirectInput, Win32 file I/O, threads Win32, intrinsics SSE/AVX, assembly x86 inline, pressupostos de endianness e 64-bit, dependências. Cada achado vem com severidade e sugestão de adaptação.", 12, false, Muted));

        if (_activeProject is null)
        {
            header.Children.Add(Txt("Nenhum projeto ativo — importe o código na aba Projeto.", 12.5, false, Warning));
            sp.Children.Add(Card(header));
            SetPage("Analyzer", "Análise de compatibilidade com o PlayStation 3.", sp);
            return;
        }

        var btnRow = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        btnRow.Children.Add(ActionButton("▶ Analisar projeto", async () => await RunAnalysisAsync(), true));
        btnRow.Children.Add(ActionButton("Gerar estrutura homebrew (PSL1GHT)", () =>
        {
            try
            {
                var created = _templates.Scaffold(_activeProject!, _activeProject!.Name, "");
                SetStatus(created.Count > 0
                    ? $"Estrutura criada: {string.Join(", ", created)}"
                    : "Estrutura já existia (nada sobrescrito).");
                ShowAnalyzer();
            }
            catch (Exception ex) { ShowError("Falha ao gerar estrutura", ex); }
        }));
        btnRow.Children.Add(ActionButton("Salvar relatório (JSON)", SaveReport));
        header.Children.Add(btnRow);
        sp.Children.Add(Card(header));

        // Source-kind banner
        if (_activeProject.SourceKind == ProjectSourceKind.BinariesOnly)
        {
            sp.Children.Add(Card(new StackPanel
            {
                Children =
                {
                    Txt("⚠ Projeto sem código-fonte", 14, true, Warning),
                    Txt("Foram encontrados apenas binários. Portabilidade automática não é possível: é preciso obter o código-fonte original (com licença compatível) ou fazer engenharia reversa — o que está fora do escopo deste estúdio. O Analyzer continua disponível para o que houver de texto/projeto.", 12, false, Muted)
                }
            }));
        }

        // Report
        if (_lastReport is not null)
        {
            var report = _lastReport;
            var summary = new StackPanel();
            summary.Children.Add(Txt($"Relatório gerado em {report.GeneratedAt:dd/MM/yyyy HH:mm}", 13, true));
            summary.Children.Add(Txt($"{report.FilesScanned} arquivos · {report.LinesScanned:N0} linhas · {report.Findings.Count} achados: {report.CriticalCount} críticos, {report.WarningCount} avisos, {report.InfoCount} infos", 12, false, Muted));
            sp.Children.Add(Card(summary));

            var generatePlanBtn = ActionButton("✚ Gerar plano de port a partir destes achados", () =>
            {
                var plan = _planner.BuildFromReport(report);
                _planner.Save(_activeProject!, plan);
                SetStatus($"Plano gerado com {plan.Tasks.Count} tarefas.");
                SelectNav(3);
                ShowPlan();
            }, true);
            sp.Children.Add(Card(new StackPanel { Children = { Txt("Próxima etapa", 13, true), generatePlanBtn } }));

            foreach (var finding in report.Findings.Take(200))
            {
                var color = finding.Severity switch
                {
                    FindingSeverity.Critical => Danger,
                    FindingSeverity.Warning => Warning,
                    _ => Muted
                };
                var fs = new StackPanel();
                var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
                titleRow.Children.Add(Txt($"[{finding.Severity}] {finding.Title}", 13, true, color));
                titleRow.Children.Add(Txt($"   {finding.RelativePath}:{finding.Line}", 10.5, false, Muted));
                fs.Children.Add(titleRow);
                fs.Children.Add(Txt(finding.Detail, 11.5, false, Muted));
                fs.Children.Add(Txt("→ " + finding.Suggestion.Summary + ": " + finding.Suggestion.Detail, 11.5, false, Accent));
                sp.Children.Add(Card(fs));
            }
        }
        else if (File.Exists(_activeProject.ReportFile))
        {
            sp.Children.Add(Card(Txt("Existe um relatório salvo. Rode a análise novamente para atualizar, ou gere o plano direto na aba Plano de Port.", 12, false, Muted)));
        }

        SetPage("Analyzer", "Identifique incompatibilidades do código de PC com o PS3.", sp);
    }

    private async Task RunAnalysisAsync()
    {
        if (_activeProject is null) { MessageBox.Show("Importe um projeto primeiro."); return; }
        SetStatus("Analisando projeto…");
        try
        {
            var report = await Task.Run(() => _analyzer.Analyze(_activeProject, line => Dispatcher.Invoke(() => SetStatus(line))));
            _lastReport = report;
            Directory.CreateDirectory(_activeProject.StudioDir);
            await File.WriteAllTextAsync(_activeProject.ReportFile,
                JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            SetStatus($"Análise concluída: {report.CriticalCount} críticos, {report.WarningCount} avisos.");
        }
        catch (Exception ex) { ShowError("Falha na análise", ex); SetStatus("Análise falhou."); }
        ShowAnalyzer();
    }

    private void SaveReport()
    {
        if (_lastReport is null) { MessageBox.Show("Nenhum relatório para salvar."); return; }
        var dialog = new SaveFileDialog
        {
            Title = "Salvar relatório de análise",
            Filter = "Arquivo JSON (*.json)|*.json",
            FileName = $"{_lastReport.ProjectName}-analise-ps3.json"
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(_lastReport, new JsonSerializerOptions { WriteIndented = true }));
            SetStatus("Relatório salvo: " + dialog.FileName);
        }
        catch (Exception ex) { ShowError("Falha ao salvar relatório", ex); }
    }

    // ════════════════════════════ 4. PLAN ════════════════════════════

    private void ShowPlan()
    {
        var sp = new StackPanel();

        if (_activeProject is null)
        {
            sp.Children.Add(Card(Txt("Nenhum projeto ativo.", 13, false, Warning)));
            SetPage("Plano de Port", "Checklist de adaptação do jogo.", sp);
            return;
        }

        var plan = _planner.Load(_activeProject);
        var header = new StackPanel();
        header.Children.Add(Txt("Plano de Port", 18, true));

        if (plan is null || plan.Tasks.Count == 0)
        {
            header.Children.Add(Txt("Nenhum plano ainda. Rode o Analyzer e clique em \"Gerar plano de port\" para criar o checklist automaticamente.", 12, false, Muted));
            var goAnalyze = ActionButton("Ir para o Analyzer", () => { SelectNav(2); ShowAnalyzer(); }, true);
            header.Children.Add(goAnalyze);
            sp.Children.Add(Card(header));
            SetPage("Plano de Port", "Checklist de adaptação do jogo.", sp);
            return;
        }

        header.Children.Add(Txt($"{plan.DoneCount}/{plan.TotalCount} concluídas · {plan.SkippedCount} ignoradas · progresso {plan.ProgressPercent:0}%", 13, true, Accent));
        header.Children.Add(Txt("Clique no status de uma tarefa para avançá-la: pendente → em progresso → concluída → ignorada.", 11.5, false, Muted));

        var progressBar = new ProgressBar
        {
            Value = plan.ProgressPercent,
            Maximum = 100,
            Height = 10,
            Foreground = Accent,
            Background = (Brush)FindResource("PanelAlt"),
            BorderBrush = CardBorder,
            Margin = new Thickness(0, 8, 0, 0)
        };
        header.Children.Add(progressBar);
        sp.Children.Add(Card(header));

        foreach (var task in plan.Tasks)
        {
            var statusGlyph = task.Status switch
            {
                PortTaskStatus.Pending => "○",
                PortTaskStatus.InProgress => "◐",
                PortTaskStatus.Done => "✓",
                _ => "—"
            };
            var statusColor = task.Status switch
            {
                PortTaskStatus.Done => Success,
                PortTaskStatus.InProgress => Warning,
                _ => Muted
            };
            var priorityColor = task.Priority switch
            {
                PortTaskPriority.Critical => Danger,
                PortTaskPriority.High => Warning,
                _ => Muted
            };

            var card = new StackPanel();
            var titleRow = new DockPanel { LastChildFill = true };
            var advanceBtn = new Button
            {
                Content = statusGlyph + " " + task.Status,
                FontSize = 11,
                Padding = new Thickness(10, 5, 10, 5),
                Foreground = statusColor,
                Background = (Brush)FindResource("PanelAlt"),
                BorderBrush = CardBorder
            };
            advanceBtn.Click += (_, _) =>
            {
                _planner.AdvanceTask(_activeProject!, task.Id);
                SetStatus($"Tarefa atualizada: {task.Title}");
                ShowPlan();
            };
            DockPanel.SetDock(advanceBtn, Dock.Right);
            titleRow.Children.Add(advanceBtn);

            var titleBlock = new StackPanel();
            var titleLine = new StackPanel { Orientation = Orientation.Horizontal };
            titleLine.Children.Add(Txt(task.Title, 13, true));
            if (task.Priority is PortTaskPriority.Critical or PortTaskPriority.High)
                titleLine.Children.Add(Txt($"   [{task.Priority}]", 10.5, true, priorityColor));
            titleBlock.Children.Add(titleLine);
            titleRow.Children.Add(titleBlock);
            card.Children.Add(titleRow);
            card.Children.Add(Txt(task.Description, 11.5, false, Muted));
            if (!string.IsNullOrEmpty(task.SourceFile))
                card.Children.Add(Txt("Origem: " + task.SourceFile, 10.5, false, Muted));
            sp.Children.Add(Card(card));
        }

        // Add custom task
        var custom = new StackPanel();
        custom.Children.Add(Txt("Adicionar tarefa manual", 13, true));
        var customTitle = new TextBox { Text = "", Width = 420 };
        var customDesc = new TextBox { Text = "", Width = 420 };
        var customErr = Txt("", 11.5, false, Danger);
        var addBtn = ActionButton("Adicionar", () =>
        {
            var title = customTitle.Text.Trim();
            if (title.Length == 0) { customErr.Text = "Informe um título."; return; }
            _planner.AddCustomTask(_activeProject!, title, customDesc.Text.Trim(), PortTaskPriority.Normal);
            SetStatus("Tarefa adicionada.");
            ShowPlan();
        });
        var customRow1 = new DockPanel { Margin = new Thickness(0, 6, 0, 0), LastChildFill = true };
        DockPanel.SetDock(addBtn, Dock.Right);
        customRow1.Children.Add(customTitle);
        customRow1.Children.Add(addBtn);
        custom.Children.Add(customRow1);
        custom.Children.Add(customDesc);
        custom.Children.Add(customErr);
        sp.Children.Add(Card(custom));

        SetPage("Plano de Port", "Checklist de adaptação — do código de PC ao homebrew de PS3.", sp);
    }

    // ════════════════════════════ 5. DEPENDENCIES ════════════════════════════

    private async Task CheckDependenciesAsync()
    {
        SetStatus("Verificando ferramentas…");
        var result = await _dependencies.DetectAllAsync();
        var ok = result.Count(d => d.State == DependencyState.Installed);
        var missing = result.Count(d => d.State == DependencyState.NotInstalled);
        var outdated = result.Count(d => d.State == DependencyState.VersionMismatch);
        SetStatus($"Verificação: {ok} OK · {outdated} incompatíveis · {missing} ausentes.");
        ShowDependencies();
    }

    private void ShowDependencies()
    {
        var sp = new StackPanel();

        var header = new StackPanel();
        header.Children.Add(Txt("Dependências — toolchain PS3 primeiro", 18, true));
        header.Children.Add(Txt(
            "Para portar PC → PS3, o essencial é a toolchain PS3 no WSL (PPU/SPU GCC + PSL1GHT), o make e o RPCS3 para validação. " +
            "Ferramentas Windows (Git, Python) são auxiliares. Instalação via winget quando existe pacote oficial; a toolchain PS3 é compilada dentro do WSL conforme instruções — nunca substituímos algo já instalado.", 12, false, Muted));
        var btns = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        btns.Children.Add(ActionButton("Instalar o que falta", async () => await InstallSelectedAsync(), true));
        btns.Children.Add(ActionButton("Verificar tudo", async () => await CheckDependenciesAsync()));
        btns.Children.Add(ActionButton("Testar WSL + toolchain", async () =>
        {
            var (ok, message) = await _ps3Build.ProbeToolchainAsync();
            MessageBox.Show(message, ok ? "Toolchain OK" : "Toolchain ausente",
                MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }));
        header.Children.Add(btns);
        sp.Children.Add(Card(header));

        var deps = _dependencies.Dependencies;
        if (deps.All(d => d.State == DependencyState.Unknown))
            sp.Children.Add(Card(Txt("Clique em \"Verificar tudo\" para detectar o que está instalado.", 12.5, false, Warning)));

        sp.Children.Add(SectionTitle("TOOLCHAIN PS3 (essencial)", "Compilar homebrew para o console — vive no WSL/Ubuntu."));
        foreach (var dep in deps.Where(d => d.Category == DependencyCategory.Ps3Core))
            sp.Children.Add(DependencyCard(dep));

        sp.Children.Add(SectionTitle("VALIDAÇÃO E EMPACOTAMENTO", "RPCS3 e ferramentas de pacote .pkg."));
        foreach (var dep in deps.Where(d => d.Category == DependencyCategory.Ps3Tools))
            sp.Children.Add(DependencyCard(dep));

        sp.Children.Add(SectionTitle("AUXILIARES WINDOWS", "Úteis para importar código e automatizar tarefas."));
        foreach (var dep in deps.Where(d => d.Category == DependencyCategory.Windows))
            sp.Children.Add(DependencyCard(dep));

        var logBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11.5,
            Height = 130,
            Text = _dependencies.LastLog
        };
        sp.Children.Add(Card(new StackPanel { Children = { Txt("Registro (log)", 14, true), logBox } }));

        SetPage("Dependências", "Ferramentas para portar e compilar para PS3.", sp);
    }

    private async Task InstallSelectedAsync()
    {
        var outdated = _dependencies.GetOutdated();
        if (outdated.Count == 0)
        {
            MessageBox.Show("Nada a instalar automaticamente.", "Em dia", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new Window
        {
            Title = "Selecionar dependências para instalar",
            Width = 540, Height = 440,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Background = (Brush)FindResource("Bg"),
            ResizeMode = ResizeMode.NoResize
        };
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(Txt("Escolha quais instalar (itens do WSL mostram instruções):", 13, false, Muted));
        var checkboxes = new List<(CheckBox Box, DependencyInfo Dep)>();
        foreach (var dep in outdated)
        {
            var box = new CheckBox
            {
                Content = $"{dep.Name} ({(dep.State == DependencyState.VersionMismatch ? "versão antiga" : "ausente")})",
                IsChecked = dep.InstallMethod == InstallMethod.Winget,
                Margin = new Thickness(0, 8, 0, 0),
                Foreground = (Brush)FindResource("MainText")
            };
            checkboxes.Add((box, dep));
            panel.Children.Add(box);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(ActionButton("Instalar selecionadas", () => dialog.DialogResult = true, true));
        buttons.Children.Add(ActionButton("Cancelar", () => dialog.DialogResult = false));
        panel.Children.Add(buttons);
        dialog.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        if (dialog.ShowDialog() != true) return;

        var selected = checkboxes.Where(c => c.Box.IsChecked == true).Select(c => c.Dep).ToList();
        if (selected.Count == 0) return;

        foreach (var dep in selected)
        {
            SetStatus($"Instalando {dep.Name}…");
            try
            {
                var ok = await _dependencies.InstallAsync(dep, CancellationToken.None);
                SetStatus(ok ? $"{dep.Name}: instalado." : $"{dep.Name}: não instalada automaticamente — veja o log.");
            }
            catch (Exception ex) { ShowError($"Falha ao instalar {dep.Name}", ex); }
            ShowDependencies();
        }
        await CheckDependenciesAsync();
    }

    private UIElement DependencyCard(DependencyInfo dep)
    {
        var stack = new StackPanel();
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
        titleRow.Children.Add(Txt(dep.Name, 14.5, true));
        var (glyph, color) = dep.State switch
        {
            DependencyState.Installed => ("✓ instalado", Success),
            DependencyState.InstalledThisSession => ("✓ instalado agora", Success),
            DependencyState.VersionMismatch => ("⚠ versão antiga", Warning),
            DependencyState.InstallFailed => ("✗ falhou", Danger),
            DependencyState.NotInstalled => ("● ausente", Warning),
            _ => ("? não verificado", Muted)
        };
        titleRow.Children.Add(Txt("   " + glyph, 13, true, color));
        stack.Children.Add(titleRow);
        stack.Children.Add(Txt(dep.Purpose, 11.5, false, Muted));
        if (dep.DetectedPath is not null)
            stack.Children.Add(Txt("Local: " + dep.DetectedPath, 10.5, false, Muted));
        if (dep.DetectedVersion is not null)
            stack.Children.Add(Txt("Versão: " + dep.DetectedVersion, 10.5, false, Muted));

        var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        if (dep.State is DependencyState.NotInstalled or DependencyState.VersionMismatch or DependencyState.InstallFailed)
        {
            actions.Children.Add(ActionButton("Instalar", async () =>
            {
                SetStatus($"Instalando {dep.Name}…");
                try
                {
                    var ok = await _dependencies.InstallAsync(dep, CancellationToken.None);
                    SetStatus(ok ? $"{dep.Name}: instalado." : $"{dep.Name}: veja o log.");
                }
                catch (Exception ex) { ShowError($"Falha ao instalar {dep.Name}", ex); }
                ShowDependencies();
            }, dep.InstallMethod == InstallMethod.Winget));
        }
        actions.Children.Add(ActionButton("Site oficial", () => OpenUrl(dep.OfficialUrl)));
        stack.Children.Add(actions);

        if (dep.InstallMethod is InstallMethod.Wsl or InstallMethod.Manual && dep.ManualInstructions is not null)
        {
            var installBox = new TextBox
            {
                IsReadOnly = true,
                Text = dep.ManualInstructions,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11,
                Background = (Brush)FindResource("PanelAlt"),
                BorderBrush = CardBorder,
                Foreground = (Brush)FindResource("MainText"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0),
                Padding = new Thickness(10)
            };
            stack.Children.Add(installBox);
        }

        return Card(stack);
    }

    private UIElement SectionTitle(string title, string subtitle)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 6, 0, 8) };
        stack.Children.Add(Txt(title, 13, true, Accent));
        stack.Children.Add(Txt(subtitle, 11, false, Muted));
        return stack;
    }

    // ════════════════════════════ 6. BUILD & PKG ════════════════════════════

    private void ShowBuild()
    {
        var sp = new StackPanel();

        var header = new StackPanel();
        header.Children.Add(Txt("Build PS3 & Empacotamento", 18, true));
        header.Children.Add(Txt(
            "A compilação roda de verdade dentro do WSL: wsl.exe → make com a toolchain PS3 (ppu-gcc + PSL1GHT). O resultado é o ELF/EBOOT.BIN do PS3; o empacotamento gera o .pkg instalável.", 12, false, Muted));

        if (_activeProject is null)
        {
            header.Children.Add(Txt("Nenhum projeto ativo.", 12.5, false, Warning));
            sp.Children.Add(Card(header));
            SetPage("Build & PKG", "Compile com a toolchain PS3 e gere o pacote.", sp);
            return;
        }

        header.Children.Add(Txt($"Projeto: {_activeProject.Name} — {_activeProject.RootPath}", 12.5, true));
        if (!_activeProject.IsPs3Homebrew)
            header.Children.Add(Txt("⚠ Nenhum Makefile PSL1GHT detectado. Use o Analyzer → Gerar estrutura homebrew.", 12, false, Warning));

        var probeBtn = ActionButton("Testar WSL + toolchain", async () =>
        {
            var (ok, message) = await _ps3Build.ProbeToolchainAsync();
            AppendBuildLog(message);
            SetStatus(message);
        });
        var btns = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        btns.Children.Add(ActionButton("▶ Compilar PS3", async () => await StartBuildAsync(), true));
        btns.Children.Add(ActionButton("Empacotar .pkg", async () => await StartPackageAsync(), true));
        btns.Children.Add(ActionButton("Cancelar", () => { _buildCancellation?.Cancel(); _ps3Build.Cancel(); SetStatus("Cancelando…"); }));
        btns.Children.Add(probeBtn);
        btns.Children.Add(ActionButton("Abrir pasta build", () =>
        {
            var dir = Path.Combine(_activeProject.RootPath, "build");
            _projects.OpenInDir(dir);
        }));
        btns.Children.Add(ActionButton("Exportar ZIP", ExportProject));
        header.Children.Add(btns);
        sp.Children.Add(Card(header));

        _buildLogBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            Height = 360,
            Text = _ps3Build.LogText
        };
        sp.Children.Add(Card(new StackPanel { Children = { Txt("Saída do build", 15, true), _buildLogBox } }));

        SetPage("Build & PKG", "Compile o homebrew com a toolchain PS3 no WSL.", sp);
    }

    private void AppendBuildLog(string line)
    {
        if (_buildLogBox is null) return;
        _buildLogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {line}{Environment.NewLine}");
        _buildLogBox.ScrollToEnd();
    }

    private async Task StartBuildAsync()
    {
        if (_activeProject is null) { MessageBox.Show("Selecione um projeto primeiro."); return; }
        if (_ps3Build.IsRunning) { MessageBox.Show("Já existe um build em execução."); return; }

        _buildCancellation = new CancellationTokenSource();
        SetStatus("Build PS3 em execução (WSL)…");
        try
        {
            var exit = await _ps3Build.BuildAsync(
                _activeProject.RootPath,
                line => Dispatcher.Invoke(() => AppendBuildLog(line)),
                _buildCancellation.Token);
            SetStatus(exit == 0 ? "Build PS3 concluído (EBOOT.BIN gerado)." : $"Build falhou com código {exit}.");
        }
        catch (OperationCanceledException) { SetStatus("Build cancelado."); }
        catch (Exception ex) { ShowError("Falha no build PS3", ex); SetStatus("Build falhou."); }
        finally { _buildCancellation?.Dispose(); _buildCancellation = null; }
    }

    private async Task StartPackageAsync()
    {
        if (_activeProject is null) { MessageBox.Show("Selecione um projeto primeiro."); return; }
        _buildCancellation = new CancellationTokenSource();
        SetStatus("Empacotando .pkg…");
        try
        {
            var exit = await _ps3Build.PackageAsync(
                _activeProject.RootPath,
                line => Dispatcher.Invoke(() => AppendBuildLog(line)),
                _buildCancellation.Token);
            SetStatus(exit == 0 ? "Empacotamento concluído." : "Empacotamento falhou — veja o log.");
        }
        catch (Exception ex) { ShowError("Falha no empacotamento", ex); }
        finally { _buildCancellation?.Dispose(); _buildCancellation = null; }
    }

    private void ExportProject()
    {
        if (_activeProject is null) { MessageBox.Show("Selecione um projeto primeiro."); return; }
        var dialog = new SaveFileDialog
        {
            Title = "Exportar projeto",
            Filter = "Arquivo ZIP (*.zip)|*.zip",
            FileName = _activeProject.Name + ".zip"
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var path = _projects.ExportZip(_activeProject, dialog.FileName);
            SetStatus("Exportado: " + path);
        }
        catch (Exception ex) { ShowError("Falha ao exportar ZIP", ex); }
    }

    // ════════════════════════════ 7. AI ASSISTANT ════════════════════════════

    private void ShowAi()
    {
        var sp = new StackPanel();

        var configured = _ai is { IsConfigured: true };
        sp.Children.Add(Card(new StackPanel
        {
            Children =
            {
                Txt(configured ? "✓ IA configurada — especialista em PC → PS3" : "✗ IA não configurada", 14, true, configured ? Success : Warning),
                Txt(configured
                    ? "O assistente recebe a estrutura do projeto, o código relevante e o relatório do Analyzer em cada pergunta."
                    : "Configure provedor, modelo e chave abaixo. Sem chave real não há respostas — o assistente não simula IA.", 12, false, Muted)
            }
        }));

        sp.Children.Add(Card(BuildAiConfig()));
        sp.Children.Add(Card(BuildAiChat()));

        SetPage("Assistente IA", "Especialista em portabilidade PC → PlayStation 3.", sp);
    }

    private UIElement BuildAiConfig()
    {
        var stack = new StackPanel();
        stack.Children.Add(Txt("Configuração do provedor", 15, true));
        stack.Children.Add(Txt("Endpoints compatíveis com OpenAI (OpenAI, OpenRouter, Groq, Gemini-compat, Ollama local…) e a API Messages da Anthropic. A chave é guardada criptografada com DPAPI do Windows.", 11.5, false, Muted));

        var providerCombo = new ComboBox { Width = 300, Margin = new Thickness(0, 6, 0, 6) };
        foreach (var provider in AiProviders.All)
            providerCombo.Items.Add(provider.DisplayName);
        var providerIndex = AiProviders.All.ToList().FindIndex(p => p.Id == _aiSettings.ProviderId);
        providerCombo.SelectedIndex = providerIndex >= 0 ? providerIndex : 0;

        var urlBox = new TextBox { Text = _aiSettings.BaseUrl, Width = 420 };
        var modelBox = new TextBox { Text = _aiSettings.Model, Width = 260 };
        var keyBox = new PasswordBox { Width = 420 };
        var hasKey = SecureStore.HasSecret("ai_api_key");

        var grid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        for (var i = 0; i < 2; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (var i = 0; i < 4; i++) grid.RowDefinitions.Add(new RowDefinition());
        void Place(UIElement element, int row, int column = 0)
        {
            Grid.SetRow(element, row); Grid.SetColumn(element, column); grid.Children.Add(element);
        }
        Place(Txt("Provedor:", 12.5, true, Muted), 0, 0); Place(providerCombo, 0, 1);
        Place(Txt("Base URL (vazio = padrão):", 12.5, true, Muted), 1, 0); Place(urlBox, 1, 1);
        Place(Txt("Modelo:", 12.5, true, Muted), 2, 0); Place(modelBox, 2, 1);
        Place(Txt(hasKey ? "Chave (existe uma salva):" : "Chave de API:", 12.5, true, Muted), 3, 0); Place(keyBox, 3, 1);
        stack.Children.Add(grid);

        var buttons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        buttons.Children.Add(ActionButton("Salvar configuração", () =>
        {
            try
            {
                _aiSettings.ProviderId = AiProviders.All[Math.Max(0, providerCombo.SelectedIndex)].Id;
                _aiSettings.BaseUrl = urlBox.Text.Trim();
                _aiSettings.Model = modelBox.Text.Trim();
                if (keyBox.Password.Length > 0)
                    SecureStore.SaveSecret("ai_api_key", keyBox.Password);
                _aiSettings.Save();
                _ai = new AiChatService(_aiSettings);
                SetStatus("Configuração da IA salva.");
                ShowAi();
            }
            catch (Exception ex) { ShowError("Falha ao salvar", ex); }
        }, true));
        var selectedProvider = AiProviders.All[Math.Max(0, providerCombo.SelectedIndex)];
        if (!string.IsNullOrEmpty(selectedProvider.KeyUrl))
            buttons.Children.Add(ActionButton("Obter chave", () => OpenUrl(selectedProvider.KeyUrl)));
        stack.Children.Add(buttons);
        return stack;
    }

    private UIElement BuildAiChat()
    {
        var stack = new StackPanel();
        stack.Children.Add(Txt("Conversa com o especialista PC → PS3", 15, true));
        stack.Children.Add(Txt("Exemplos: \"analise este projeto e liste o que impede o build PS3\" · \"converta esta chamada D3D11 para RSX\" · \"explique este erro do ppu-gcc\". Propostas de arquivos (// FILE: caminho) só são gravadas com sua aprovação.", 11.5, false, Muted));

        _chatBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontSize = 13,
            Height = 300,
            Margin = new Thickness(0, 8, 0, 0),
            Text = RenderChat()
        };
        stack.Children.Add(_chatBox);

        var input = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 64,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        var send = ActionButton("Enviar (Ctrl+Enter)", () => SendChat(input), true);
        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(send, Dock.Right);
        row.Children.Add(send);
        row.Children.Add(input);
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter && e.KeyboardDevice.Modifiers.HasFlag(System.Windows.Input.ModifierKeys.Control))
            {
                e.Handled = true;
                SendChat(input);
            }
        };
        stack.Children.Add(row);

        var clearRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        clearRow.Children.Add(ActionButton("Limpar conversa", () => { _chat.Clear(); if (_chatBox is not null) _chatBox.Text = RenderChat(); }));
        stack.Children.Add(clearRow);
        return stack;
    }

    private string RenderChat()
    {
        if (_chat.Count == 0)
            return "Pergunte ao especialista PC → PS3. Ele enxerga o projeto aberto, o relatório do Analyzer e o estado do ambiente.";
        var sb = new StringBuilder();
        foreach (var message in _chat)
        {
            sb.AppendLine(message.Role switch
            {
                ChatRole.User => "▸ Você:",
                ChatRole.Assistant => "✦ Assistente:",
                ChatRole.Error => "✗ Erro:",
                _ => "• Sistema:"
            });
            sb.AppendLine(message.Content);
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private async void SendChat(TextBox input)
    {
        var text = input.Text.Trim();
        if (text.Length == 0) return;

        if (_ai is null || !_ai.IsConfigured)
        {
            _chat.Add(ChatMessage.Error("Configure o provedor e a chave de API acima. Sem conexão real não há respostas."));
            RefreshChat();
            return;
        }

        _chat.Add(ChatMessage.User(text));
        input.Clear();
        RefreshChat();
        SetStatus("Consultando a IA…");

        AnalysisReport? report = _lastReport;
        if (report is null && _activeProject is not null && File.Exists(_activeProject.ReportFile))
        {
            try { report = JsonSerializer.Deserialize<AnalysisReport>(File.ReadAllText(_activeProject.ReportFile)); }
            catch { report = null; }
        }

        var context = _activeProject is not null
            ? ProjectContextBuilder.BuildProjectContext(_activeProject, _dependencies, report)
            : "";
        var systemPrompt = ProjectContextBuilder.BuildSystemPrompt(_activeProject, context);
        var conversation = _chat.Where(m => m.Role is ChatRole.User or ChatRole.Assistant).ToList();

        try
        {
            var messages = new List<ChatMessage> { ChatMessage.System(systemPrompt) };
            messages.AddRange(conversation);
            var reply = await _ai.SendAsync(messages, CancellationToken.None);
            _chat.Add(ChatMessage.Assistant(reply));
            SetStatus("Resposta recebida.");
            DetectFileProposals(reply);
        }
        catch (Exception ex)
        {
            _chat.Add(ChatMessage.Error("Falha ao consultar o provedor: " + ex.Message));
            SetStatus("Erro na consulta da IA.");
        }
        RefreshChat();
    }

    private void DetectFileProposals(string reply)
    {
        var matches = System.Text.RegularExpressions.Regex.Matches(
            reply, @"//\s*FILE:\s*([^\r\n]+)\r?\n([\s\S]*?)(?=//\s*FILE:|$)");
        foreach (System.Text.RegularExpressions.Match match in matches)
        {
            var relativePath = match.Groups[1].Value.Trim();
            var fileContent = match.Groups[2].Value.TrimEnd();
            if (relativePath.Length == 0 || fileContent.Length == 0) continue;

            if (_activeProject is null)
            {
                _chat.Add(ChatMessage.System($"Proposta de '{relativePath}' ignorada: nenhum projeto ativo."));
                continue;
            }

            var fullPath = Path.Combine(_activeProject.RootPath, relativePath);
            _chat.Add(ChatMessage.System($"PROPOSTA DE ARQUIVO: {relativePath} → {fullPath} (aprovação necessária)"));
            var approve = MessageBox.Show(
                $"O assistente propõe escrever:\n\n{fullPath}\n\nAprovar a gravação?",
                "Autorizar escrita de arquivo", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (approve == MessageBoxResult.Yes)
            {
                try
                {
                    var directory = Path.GetDirectoryName(fullPath);
                    if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                    File.WriteAllText(fullPath, fileContent);
                    _chat.Add(ChatMessage.System($"✓ Arquivo gravado: {relativePath}"));
                    SetStatus("Arquivo gravado: " + relativePath);
                }
                catch (Exception ex) { _chat.Add(ChatMessage.Error($"Falha ao gravar '{relativePath}': {ex.Message}")); }
            }
            else _chat.Add(ChatMessage.System("✗ Gravação recusada."));
        }
    }

    private void RefreshChat()
    {
        if (_chatBox is null) return;
        _chatBox.Text = RenderChat();
        _chatBox.ScrollToEnd();
    }

    // ════════════════════════════ 8. ACADEMY ════════════════════════════

    private void ShowAcademy()
    {
        var sp = new StackPanel();
        void Lesson(string title, string body)
        {
            var stack = new StackPanel();
            stack.Children.Add(Txt(title, 14.5, true, Accent));
            stack.Children.Add(Txt(body, 12.5, false, Muted));
            sp.Children.Add(Card(stack));
        }

        Lesson("01 · Direção do port: PC → PS3",
            "O alvo é o PlayStation 3: CPU Cell (PPU PowerPC big-endian 32-bit + SPUs), GPU RSX, 256 MB de RAM + 256 MB de VRAM. O código de PC (x86/x64, DirectX, Win32) precisa ser adaptado para esse hardware.");
        Lesson("02 · CPU: x86/x64 → PPU",
            "Revise endianness (little → big), ponteiros (64 → 32 bits), alinhamento, ABI e atomics. Assembly x86 não roda: reescreva em C/intrinsics. Vale a pena perfilar para decidir o que move para SPU.");
        Lesson("03 · SPUs do Cell",
            "As SPUs têm 256 KB de memória local e DMA explícito. Movam-se para lá apenas cargas densas e paralelas (física, áudio, partículas). Overhead de DMA pode anular o ganho.");
        Lesson("04 · Gráficos: DirectX/GL → RSX",
            "O RSX via GCM (PSL1GHT/tiny3d) substitui D3D/OpenGL. Estados, formatos de textura e shaders precisam ser recriados; não há tradução automática de HLSL/GLSL.");
        Lesson("05 · Áudio e entrada",
            "XAudio2/WASAPI → cellAudio; XInput/DirectInput → cellPad. Mantenha remapeamento de controles e cuide de latência de áudio (buffers do cellAudio).");
        Lesson("06 · Memória: o limite real",
            "256 MB de sistema + 256 MB de VRAM, sem swap. Meça o footprint do jogo de PC, reduza texturas, faça streaming de assets e reserve VRAM para o que importa.");
        Lesson("07 · Toolchain e build",
            "A toolchain PS3 (ppu-gcc/spu-gcc) é compilada em Linux — no Windows, WSL2 é o caminho. PSL1GHT fornece libc e APIs; o Makefile do homebrew inclui ppu_rules.");
        Lesson("08 · Testes e empacotamento",
            "Valide no RPCS3 antes do console; depois gere o .pkg e instale via HEN no SEU console. Teste regressões, memória e performance no hardware real.");
        Lesson("09 · Sem fonte, sem port automático",
            "Com apenas o executável, resta engenharia reversa (decompilação), com questões legais próprias — fora do escopo deste estúdio. Prefira projetos com código-fonte e licença compatível.");

        var docs = new StackPanel();
        docs.Children.Add(Txt("Referências", 16, true));
        var refs = new WrapPanel();
        refs.Children.Add(ActionButton("PSL1GHT", () => OpenUrl("https://github.com/ps3dev/PSL1GHT")));
        refs.Children.Add(ActionButton("ps3toolchain", () => OpenUrl("https://github.com/ps3dev/ps3toolchain")));
        refs.Children.Add(ActionButton("PS3Dev Wiki", () => OpenUrl("https://www.psdevwiki.com/ps3/")));
        refs.Children.Add(ActionButton("RPCS3", () => OpenUrl("https://rpcs3.net/")));
        docs.Children.Add(refs);
        sp.Children.Add(Card(docs));

        SetPage("Academy", "Fundamentos para portar jogos de PC ao PS3.", sp);
    }

    // ════════════════════════════ 9. CONSOLE (HEN) ════════════════════════════

    private void ShowConsole()
    {
        var sp = new StackPanel();

        var header = new StackPanel();
        header.Children.Add(Txt("Console — instalar o port no PS3", 18, true));
        header.Children.Add(Txt("Etapa final: transferir o .pkg gerado para o seu PS3 com HEN e instalá-lo. Este estúdio não ativa HEN nem altera firmware — apenas auxilia a transferência.", 12, false, Muted));
        sp.Children.Add(Card(header));

        // Generated artifacts
        if (_activeProject is not null)
        {
            var artifacts = new StackPanel();
            artifacts.Children.Add(Txt("Artefatos gerados", 15, true));
            var pkgFiles = Directory.EnumerateFiles(_activeProject.RootPath, "*.pkg", SearchOption.AllDirectories).ToList();
            var elfFiles = Directory.EnumerateFiles(_activeProject.RootPath, "EBOOT.BIN", SearchOption.AllDirectories).ToList();
            if (pkgFiles.Count == 0 && elfFiles.Count == 0)
            {
                artifacts.Children.Add(Txt("Nenhum EBOOT.BIN ou .pkg ainda — rode o Build & PKG primeiro.", 12, false, Muted));
            }
            else
            {
                foreach (var file in elfFiles)
                    artifacts.Children.Add(Txt("ELF: " + Path.GetRelativePath(_activeProject.RootPath, file), 11.5, false, Accent));
                foreach (var file in pkgFiles)
                    artifacts.Children.Add(Txt("PKG: " + Path.GetRelativePath(_activeProject.RootPath, file), 11.5, false, Success));
            }
            sp.Children.Add(Card(artifacts));
        }

        // FTP
        var ftp = new StackPanel();
        ftp.Children.Add(Txt("Transferir via FTP", 16, true));
        ftp.Children.Add(Txt("Com um servidor FTP ativo no PS3 (webMAN MOD / multiMAN), informe o IP e a porta. Abrimos o endereço no Explorer para você copiar o .pkg.", 12, false, Muted));
        var hostBox = new TextBox { Text = "192.168.1.100", Width = 200 };
        var portBox = new TextBox { Text = "21", Width = 90 };
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition());
        void Place(UIElement element, int row, int column) { Grid.SetRow(element, row); Grid.SetColumn(element, column); grid.Children.Add(element); }
        Place(Txt("IP do PS3:", 12, true, Muted), 0, 0); Place(hostBox, 0, 1);
        Place(Txt("Porta:", 12, true, Muted), 1, 0); Place(portBox, 1, 1);
        ftp.Children.Add(grid);
        ftp.Children.Add(ActionButton("Abrir FTP no Explorer", () =>
        {
            if (!int.TryParse(portBox.Text, out var port) || port is < 1 or > 65535)
            {
                MessageBox.Show("Informe uma porta entre 1 e 65535.");
                return;
            }
            OpenUrl($"ftp://{hostBox.Text.Trim()}:{port}/");
        }, true));
        sp.Children.Add(Card(ftp));

        var guide = new StackPanel();
        guide.Children.Add(Txt("Instalar no PS3 com HEN", 16, true));
        guide.Children.Add(Txt(
            "1. Habilite HEN no console (ps3xploit) e o servidor FTP.\n" +
            "2. Copie o .pkg para /dev_hdd0/packages/ (ou pen drive em FAT32).\n" +
            "3. No XMB: Game → Install Package Files e confirme.\n" +
            "4. Inicie o homebrew pela coluna de jogos. Valide vídeo, áudio e controles.",
            12.5, false, Muted));
        guide.Children.Add(Txt("Use somente com homebrew próprio e jogos cujos direitos você tem. O estúdio não contorna proteções nem gera conteúdo assinado.", 11.5, false, Warning));
        sp.Children.Add(Card(guide));

        var docs = new StackPanel();
        docs.Children.Add(Txt("Documentação", 15, true));
        var links = new WrapPanel();
        links.Children.Add(ActionButton("PS3Xploit / HEN", () => OpenUrl("https://www.ps3xploit.me/")));
        links.Children.Add(ActionButton("webMAN MOD", () => OpenUrl("https://github.com/aldostools/webMAN-MOD")));
        docs.Children.Add(links);
        sp.Children.Add(Card(docs));

        SetPage("Console", "Transfira e instale o pacote no PlayStation 3.", sp);
    }

    // ════════════════════════════ Helpers ════════════════════════════

    private static Border Card(UIElement content, Thickness? margin = null) => new()
    {
        Background = new SolidColorBrush(Color.FromRgb(19, 29, 42)),
        BorderBrush = CardBorder,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(18),
        Margin = margin ?? new Thickness(0, 0, 0, 14),
        Child = content
    };

    private static TextBlock Txt(string text, double size = 14, bool bold = false, Brush? color = null) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        Foreground = color ?? new SolidColorBrush(Color.FromRgb(232, 238, 245)),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 2, 0, 4)
    };

    private static Button ActionButton(string label, Action action, bool primary = false)
    {
        var button = new Button
        {
            Content = label,
            Margin = new Thickness(0, 4, 8, 4),
            Padding = new Thickness(14, 9, 14, 9),
            FontWeight = FontWeights.SemiBold
        };
        if (primary)
        {
            button.Background = Accent;
            button.Foreground = new SolidColorBrush(Color.FromRgb(6, 22, 25));
            button.BorderBrush = Accent;
        }
        button.Click += (_, _) => action();
        return button;
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show("Não foi possível abrir: " + ex.Message, "Erro", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private static void ShowError(string title, Exception ex) =>
        MessageBox.Show(ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Error);

    protected override void OnClosed(EventArgs e)
    {
        _buildCancellation?.Cancel();
        _ps3Build.Cancel();
        _cloneCancellation?.Cancel();
        base.OnClosed(e);
    }
}

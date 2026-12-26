using System.ComponentModel;
using System.Windows.Input;
using Maus.App.Appearance;
using Maus.App.ViewModels.Workshop;
using Maus.Core.Follow;
using Maus.Core.Platform;
using Maus.Core.Preferences;
using Maus.Core.Reporting;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>
/// Carte de l'accueil, simple ou complet, après un écran bleu ou un arrêt brutal : ce que Windows a noté, où chercher d'abord et le bouton
/// de l'outil. Le journal de Windows est lu une fois, après l'ouverture de la fenêtre, hors de son fil et sans droits. Elle ne touche ni au
/// verdict, ni au score, ni au nombre de points ; « J'ai compris » la retire jusqu'au plantage suivant.
/// </summary>
public sealed partial class MainViewModel
{
    private LastCrash? _lastCrash;
    private ICommand? _openLastCrashTool;
    private ICommand? _dismissLastCrash;

    /// <summary>La lecture elle-même ; remplaçable pour les tests.</summary>
    internal Func<LastCrash?> LastCrashSource { get; set; } = () => LastCrash.Read(new WindowsEventLogReader(), DateTimeOffset.Now);

    /// <summary>Un test de MAUS arrêté brutalement a déjà son bandeau, qui parle en général du même arrêt : jamais les deux à la fois.</summary>
    public bool ShowLastCrash => _lastCrash is not null && !Workshop.HasCrashNotice;

    public string? LastCrashTitle => _lastCrash?.Title;

    public string? LastCrashWhen => _lastCrash is { } crash ? ShownText.For(crash.CodeText is { } code ? crash.WhenText + " " + code + "." : crash.WhenText) : null;

    /// <summary>Sans piste, rien à relativiser.</summary>
    public string? LastCrashCause => _lastCrash is { } crash ? ShownText.For(crash.Family == CrashFamily.Unknown ? crash.Cause : crash.Cause + " " + LastCrash.Caution) : null;

    public string? LastCrashFirstStep => _lastCrash is { } crash
        ? ShownText.For(LastCrashNeedsAudit && !IsRunning ? crash.FirstStep + " " + AnswerNeedsAudit : crash.FirstStep)
        : null;

    public string? LastCrashToolLabel => LastCrashNeedsAudit ? AuditButtonText : _lastCrash?.ToolLabel;

    /// <summary>L'état des disques vient de l'audit : avant lui, le bouton le lance au lieu d'ouvrir une page vide.</summary>
    private bool LastCrashNeedsAudit => _lastCrash is { Tool: CrashTool.DiskHealth } && !HasAudit;

    /// <summary>Faux pendant l'audit que ce bouton lancerait : il tourne déjà.</summary>
    public bool CanOpenLastCrashTool => !(LastCrashNeedsAudit && IsRunning);

    public ICommand OpenLastCrashToolCommand => _openLastCrashTool ??= new ParameterCommand(_ => OpenLastCrashTool());

    public ICommand DismissLastCrashCommand => _dismissLastCrash ??= new ParameterCommand(_ =>
    {
        if (_lastCrash is { } crash)
        {
            RememberLastCrash(CrashNotice.DateOf(crash));
            _lastCrash = null;
            NotifyLastCrash();
        }
    });

    /// <summary>À l'ouverture, une fois la fenêtre dessinée.</summary>
    internal async Task ShowLastCrashAsync(UserPreferences preferences, bool firstOpening)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        var notice = CrashNotice.AtOpening(await Task.Run(LastCrashSource), preferences.LastCrashUnderstood, firstOpening, DateTimeOffset.Now);
        if (notice.ToNote is { } old)
        {
            RememberLastCrash(old);
        }

        if (notice.ToShow is { } crash)
        {
            FillLastCrash(crash);
            if (ShowLastCrash && SelectedTab == TabHome)
            {
                Announce(Announcer.Join(LastCrashTitle, LastCrashWhen));
            }
        }
    }

    /// <summary>Changement de langue : la carte pas encore comprise reste, dans la nouvelle langue.</summary>
    private void KeepLastCrashOf(MainViewModel replaced)
    {
        if (replaced._lastCrash is { } crash)
        {
            FillLastCrash(crash);
        }
    }

    private void FillLastCrash(LastCrash crash)
    {
        if (_lastCrash is null)
        {
            PropertyChanged += OnLastCrashContextChanged;
            Workshop.PropertyChanged += OnLastCrashContextChanged;
        }

        _lastCrash = crash;
        NotifyLastCrash();
    }

    private void OnLastCrashContextChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(WorkshopViewModel.HasCrashNotice) or nameof(HomeAuditLabel) or nameof(IsHomeSimple) or nameof(IsRunning))
        {
            NotifyLastCrash();
        }
    }

    private void NotifyLastCrash()
    {
        foreach (var name in new[] { nameof(ShowLastCrash), nameof(LastCrashTitle), nameof(LastCrashWhen), nameof(LastCrashCause), nameof(LastCrashFirstStep), nameof(LastCrashToolLabel), nameof(CanOpenLastCrashTool) })
        {
            OnPropertyChanged(name);
        }
    }

    private void RememberLastCrash(DateTimeOffset at) => SaveDisplayChoice(p => p with { LastCrashUnderstood = at });

    /// <summary>Le bon endroit de MAUS, sans rien y lancer : seule la réparation de Windows commence, par sa question habituelle.</summary>
    private void OpenLastCrashTool()
    {
        if (!CanOpenLastCrashTool)
        {
            return;
        }

        if (LastCrashNeedsAudit)
        {
            if (RunAuditCommand.CanExecute(null))
            {
                RunAuditCommand.Execute(null);
            }

            return;
        }

        switch (_lastCrash?.Tool)
        {
            case CrashTool.MemoryTest:
                OpenTests(WorkshopViewModel.FamilyRam).Execute(null);
                break;
            case CrashTool.Drivers:
                OpenWorkshop(WorkshopViewModel.SectionDrivers);
                break;
            case CrashTool.DiskHealth:
                ShowModuleFindings("M11", conformingToo: true);
                break;
            case CrashTool.RepairWindows:
                RepairWindowsOnItsPage();
                break;
            case CrashTool.Temperatures:
                OpenWorkshop(WorkshopViewModel.SectionLive);
                break;
            case CrashTool.CrashTimeline:
                ShowCrashCard();
                break;
        }
    }

    /// <summary>« Réparer les fichiers de Windows », par sa question habituelle. Déjà en cours, sa fenêtre fermée : son avancement revient, rien n'est relancé.</summary>
    private void RepairWindowsOnItsPage() =>
        RunOnFixesPage(!RepairWindowsCommand.CanExecute(null) && CanReviewRepair ? ReviewRepairCommand : RepairWindowsCommand);

    /// <summary>Un outil de la page Corrections, demandé d'une autre page. Sa page d'abord : l'avancement et le compte rendu s'y lisent.</summary>
    private void RunOnFixesPage(ICommand command)
    {
        SelectedTab = TabFixes;
        if (command.CanExecute(null))
        {
            command.Execute(null);
        }
    }
}

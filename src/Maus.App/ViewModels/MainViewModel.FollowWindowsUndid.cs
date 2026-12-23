using System.Collections.ObjectModel;
using System.Windows.Input;
using Maus.App.Appearance;
using Maus.Core;
using Maus.Core.Diagnostics;
using Maus.Core.Fixes;
using Maus.Core.Follow;
using Maus.Core.Platform;
using Maus.Core.Reporting;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>Une correction que le journal ne dit pas annulée, dans la carte « Windows a-t-il défait mes réglages ? ».</summary>
public sealed record WindowsUndidRow(Tone Tone, string State, string Title, string Detail)
{
    public override string ToString() => Title;

    public string Detail { get; } = ShownText.WithSignsKept(Detail)!;
}

/// <summary>
/// Suivi, « Windows a-t-il défait mes réglages ? » : le journal comparé au dernier audit. Ouvrir la carte ne lance aucun audit
/// et ne demande aucune autorisation : sans droits, le journal n'est pas lu, et la carte le dit. Rien n'est réappliqué d'ici.
/// </summary>
public sealed partial class MainViewModel
{
    private bool _windowsUndidShown;

    /// <summary>Corrections qui ne sont plus en place ou non contrôlées : toujours visibles.</summary>
    public ObservableCollection<WindowsUndidRow> WindowsUndidRows { get; } = [];

    /// <summary>Corrections en place, comptées dans le résumé : leur liste est repliée.</summary>
    public ObservableCollection<WindowsUndidRow> WindowsUndidInPlaceRows { get; } = [];

    public bool HasWindowsUndidInPlaceRows => WindowsUndidInPlaceRows.Count > 0;

    public string WindowsUndidSummary { get; private set; } = string.Empty;

    public string WindowsUndidNotice { get; private set; } = string.Empty;

    public bool HasWindowsUndidNotice => WindowsUndidNotice.Length > 0;

    public string WindowsUndidBuildNote { get; private set; } = string.Empty;

    public bool HasWindowsUndidBuildChange { get; private set; }

    public bool HasWindowsUndidPlainBuildNote => !HasWindowsUndidBuildChange && WindowsUndidBuildNote.Length > 0;

    public string WindowsUndidNextStep { get; private set; } = string.Empty;

    public bool HasWindowsUndidNextStep => WindowsUndidNextStep.Length > 0;

    /// <summary>Sans droits : le journal ne se lit pas, et un audit sans droits ne le permettrait pas davantage. Seul le bouton des droits est proposé.</summary>
    public bool WindowsUndidNeedsRights { get; private set; }

    public bool WindowsUndidCanAudit => !WindowsUndidNeedsRights;

    /// <summary>Lire le journal ne demandera aucune autorisation : moteur en marche, ou MAUS lancé en administrateur.</summary>
    internal Func<bool> CanReadJournalSilently { get; set; } = () => EngineHost.OnDemand is not { IsElevatedRunning: false };

    /// <summary>Version actuelle de Windows, ou <c>null</c> si elle n'a pas pu être lue.</summary>
    internal Func<string?> ReadWindowsBuild { get; set; } = ReadCurrentWindowsBuild;

    private ICommand? _windowsUndidRecheck;

    /// <summary>Recoche ce qui n'est plus en place et ouvre les corrections : rien n'est écrit, la décision reste à l'utilisateur.</summary>
    public ICommand WindowsUndidRecheckCommand => _windowsUndidRecheck ??= new AsyncCommand(() =>
    {
        RecheckComeBackCommand.Execute(null);
        SelectedTab = TabFixes;
    });

    /// <summary>La carte s'affiche : lit le journal seulement si cela ne demande aucune autorisation, et ne lance jamais d'audit.</summary>
    internal async Task ShowWindowsUndidAsync()
    {
        _windowsUndidShown = true;
        string? failure = null;
        if (!_journalRead && !IsWriting && CanReadJournalSilently())
        {
            try
            {
                // Met aussi la carte à jour. Moteur arrêté entre-temps : rien n'est demandé, la carte le dit ci-dessous.
                await RefreshJournalAsync(withoutAsking: true);
                if (_journalRead)
                {
                    return;
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                CrashLog.Write(ex, "lecture du journal pour le suivi");
                failure = T("Le journal des corrections n'a pas pu être lu : {0}", ErrorText.For(ex));
            }
        }

        await UpdateWindowsUndidAsync(failure);
    }

    private async Task UpdateWindowsUndidAsync(string? failure = null)
    {
        var canRead = CanReadJournalSilently();
        var build = await Task.Run(ReadWindowsBuild);
        if (_journalRead)
        {
            MarkComeBack([.. Sessions.Select(s => s.Session)]);
        }

        var planKnown = PlanKnown;
        var report = FixHolds(build);

        WindowsUndidRows.Clear();
        WindowsUndidInPlaceRows.Clear();
        foreach (var fix in report.Fixes)
        {
            (fix.State == FixHoldState.InPlace ? WindowsUndidInPlaceRows : WindowsUndidRows).Add(RowOf(fix, report.CheckedAt));
        }

        WindowsUndidNeedsRights = !canRead;
        WindowsUndidNotice = ShownText.WithSignsKept(failure ?? _journalNotice ?? _journalListing?.SetAsideNotice) ?? string.Empty;
        WindowsUndidBuildNote = ShownText.WithSignsKept(BuildNoteOf(report))!;
        HasWindowsUndidBuildChange = report.BuildChanged;
        WindowsUndidSummary = ShownText.WithSignsKept(SummaryOf(report, canRead))!;
        WindowsUndidNextStep = ShownText.WithSignsKept(NextStepOf(report, canRead, planKnown))!;
        foreach (var name in new[]
        {
            nameof(HasWindowsUndidInPlaceRows), nameof(WindowsUndidNeedsRights), nameof(WindowsUndidCanAudit), nameof(WindowsUndidNotice), nameof(HasWindowsUndidNotice),
            nameof(WindowsUndidBuildNote), nameof(HasWindowsUndidBuildChange), nameof(HasWindowsUndidPlainBuildNote),
            nameof(WindowsUndidSummary), nameof(WindowsUndidNextStep), nameof(HasWindowsUndidNextStep),
        })
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>Le plan ne vaut que pour un audit complet de cette ouverture : un PC bloqué n'en prépare aucun, cela ne dirait rien.</summary>
    private bool PlanKnown => _currentSnapshot is not null && _lastContext is { IsElevated: true, BlockingReason: null, ElevatedAsAnotherUser: false };

    /// <summary>Les corrections proposées, telles que le dernier audit les a préparées ; <c>null</c> si aucun plan ne vaut pour lui (<see cref="PlanKnown"/>).</summary>
    private List<PlannedChange>? KnownPlan => PlanKnown ? [.. Changes.Select(c => c.Change)] : null;

    /// <summary>Le journal tel qu'il a été lu, comparé au dernier audit gardé (carte de cette page et carte « MAUS a 3 mois »).</summary>
    private FixHoldReport FixHolds(string? build) => WindowsUndid.Compare(
        [.. Sessions.Select(s => s.Session)],
        WindowsUndid.LastAudit(_snapshots),
        KnownPlan,
        _accountSid,
        build);

    private string SummaryOf(FixHoldReport report, bool canRead)
    {
        if (!_journalRead)
        {
            // « Pas lu » n'est jamais « tout va bien ».
            return canRead
                ? T("MAUS ne peut pas répondre pour l'instant : le journal des corrections n'a pas été lu.")
                : T("Non lu sans droits administrateur : le journal des corrections n'est pas lisible, MAUS ne peut donc pas dire si elles tiennent. Cela ne veut pas dire que tout va bien.");
        }

        if (report.Fixes.Count == 0)
        {
            if (_journalNotice is not null)
            {
                return T("MAUS ne peut pas répondre pour l'instant : le journal des corrections n'a pas été lu en entier.");
            }

            // Séances mises de côté : attendre n'y changera rien, et l'avis de la carte dit lesquelles manquent.
            return _journalListing?.SetAsideNotice is null
                ? T("Le journal ne contient aucune correction encore appliquée : il n'y a rien à contrôler. Après vos premières corrections (page Corrections), cette carte dira si elles tiennent, par exemple après une mise à jour de Windows.")
                : T("Aucune correction encore appliquée dans les séances que MAUS peut lire : cette carte n'a rien à contrôler.");
        }

        // Seuls les comptes qui existent : « 0 n'est plus en place » se lirait de travers. Ce qui n'est pas contrôlé est toujours dit.
        string? Part(FixHoldState state, string one, string many) => report.Count(state) is > 0 and var count ? Plural(count, one, many) : null;
        return T(
            "{0} : {1}.",
            Plural(report.Fixes.Count, T("Sur {0} correction que vous n'avez pas annulée"), T("Sur {0} corrections que vous n'avez pas annulées")),
            string.Join(", ", new[]
            {
                Part(FixHoldState.NotInPlace, T("{0} n'est plus en place"), T("{0} ne sont plus en place")),
                Part(FixHoldState.InPlace, T("{0} est toujours en place"), T("{0} sont toujours en place")),
                Part(FixHoldState.NotChecked, T("{0} non contrôlée"), T("{0} non contrôlées")),
            }.OfType<string>()));
    }

    private static string BuildNoteOf(FixHoldReport report)
    {
        if (report.CheckedAt is not { } at)
        {
            return report.CurrentBuild is { } current ? T("Windows : build {0}. Aucun audit gardé pour comparer.", current) : T("Aucun audit gardé pour comparer.");
        }

        var when = at.LocalDateTime;
        if (!report.KnowsBothBuilds)
        {
            return T("Dernier audit lancé à la main : le {0:g}. La version de Windows n'a pas pu être comparée.", when);
        }

        return report.BuildChanged
            ? T("Windows a changé de version depuis le dernier audit lancé à la main, celui du {0:g} (build {1} → {2}). Les états ci-dessous datent d'avant ce changement : relancez l'audit pour savoir si vos corrections tiennent encore.", when, report.AuditBuild!, report.CurrentBuild!)
            : T("Dernier audit lancé à la main : le {0:g}. Windows n'a pas changé de version depuis (build {1}).", when, report.CurrentBuild!);
    }

    private string NextStepOf(FixHoldReport report, bool canRead, bool planKnown)
    {
        if (!canRead)
        {
            return _journalRead
                ? T("Les droits administrateur sont refermés : cette liste vient de la dernière lecture du journal. Il faut les rouvrir pour un nouveau contrôle : Windows demandera votre autorisation, seulement après votre clic.")
                : T("« Toutes les fonctionnalités » permet de lire le journal : Windows demandera votre autorisation, seulement après votre clic.");
        }

        if (HasComeBackChanges)
        {
            return T("Rien n'est réappliqué tout seul : ce bouton coche de nouveau ces corrections et ouvre la page Corrections, à vous de décider. Si vous aviez changé un de ces réglages exprès, décochez-le.");
        }

        return report.Count(FixHoldState.NotInPlace) > 0 && !planKnown
            ? T("Relancez l'audit : les corrections qui ne sont plus en place seront de nouveau proposées dans la page Corrections, si vous voulez les réappliquer.")
            : string.Empty;
    }

    private static WindowsUndidRow RowOf(FixHold fix, DateTimeOffset? checkedAt)
    {
        var applied = fix.AppliedOn.ToLocalTime().ToString("d", Culture);
        var when = checkedAt?.LocalDateTime ?? default;
        return fix.State switch
        {
            FixHoldState.InPlace => new(Tone.Mint, T("En place"), fix.Title, T("Appliquée le {0}. En place au dernier contrôle, le {1:g}.", applied, when)),
            FixHoldState.NotInPlace => new(Tone.Sand, T("N'est plus en place"), fix.Title, WithNote(T("Appliquée le {0}. Le dernier contrôle, le {1:g}, ne la voit plus en place : elle a pu être annulée par Windows, une mise à jour, un autre programme ou vous-même, ou ne pas avoir pris effet. MAUS ne peut pas savoir lequel.", applied, when), fix.EffectNote)),
            _ => new(Tone.Grey, T("Non contrôlée"), fix.Title, NotCheckedText(fix.Reason, applied, when)),
        };
    }

    private static string WithNote(string text, string? note) => note is null ? text : text + " " + T("Noté au moment de la correction : {0}", note);

    private static string NotCheckedText(NotCheckedReason reason, string applied, DateTime when) => reason switch
    {
        NotCheckedReason.NoAudit => T("Appliquée le {0}. Aucun audit gardé pour la contrôler : lancez l'audit.", applied),
        NotCheckedReason.AppliedSinceAudit => T("Appliquée le {0}, après le dernier audit du {1:g} : pas encore contrôlée.", applied, when),
        NotCheckedReason.ModuleNotRead => T("Appliquée le {0}. Le dernier audit, le {1:g}, n'a pas lu cette partie du PC.", applied, when),
        NotCheckedReason.ValueNotRead => T("Appliquée le {0}. Le dernier audit, le {1:g}, n'a pas pu lire ce réglage.", applied, when),
        NotCheckedReason.NotSaidByAudit => T("Appliquée le {0}. Le dernier audit, le {1:g}, ne permet pas de dire si elle tient encore ; il ne propose pas de la refaire.", applied, when),
        NotCheckedReason.OtherAccount => T("Appliquée le {0} par un autre compte de ce PC, dans son profil : ouvrez MAUS depuis ce compte pour la contrôler.", applied),
        NotCheckedReason.AuditOfOtherAccount => T("Appliquée le {0}. Le dernier audit, le {1:g}, a été fait avec un autre compte administrateur : il n'a pas lu le profil de ce compte-ci.", applied, when),
        NotCheckedReason.MarkedWanted => T("Appliquée le {0}. Le constat dont elle dépend est marqué « voulu » : MAUS ne la contrôle pas tant que cette marque reste.", applied),
        _ => T("Appliquée le {0}. Le résumé du dernier audit, le {1:g}, ne permet pas de le dire : relancez l'audit.", applied, when),
    };

    private static string? ReadCurrentWindowsBuild()
    {
        try
        {
            return WindowsInfo.Read(new WindowsRegistryReader()).FullBuild;
        }
        catch (Exception ex) when (ex is MausAccessDeniedException or System.IO.IOException or UnauthorizedAccessException or DataSourceUnavailableException)
        {
            Breadcrumbs.Add("version de Windows illisible pour le suivi");
            return null;
        }
    }
}

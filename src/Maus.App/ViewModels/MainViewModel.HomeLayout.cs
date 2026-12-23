using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Threading;
using Maus.App.Appearance;
using Maus.Core;
using Maus.Core.Diagnostics;
using Maus.Core.Preferences;
using Maus.Core.Reporting;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>Une ligne de la carte « Votre PC en un coup d'œil » : composant, nom lu par l'audit et état des constats qui le concernent.</summary>
public sealed record GlanceItem(string Label, string Value, FindingStatus Status, string Icon)
{
    public override string ToString() => AccessibleName;

    public string AccessibleName => T("{0} : {1}", Label, Value + " · " + State);

    /// <summary>L'état en mot et en pictogramme : la couleur n'est jamais le seul signal.</summary>
    public string State => Labels.Of(Status);

    public string StateIcon => StatusGlyphs.Of(Status);

    public Tone Tone => Pastel.OfStatus(Status);
}

/// <summary>Une correction proposée sous le score : ce qu'elle rapporte, et le bouton qui la coche.</summary>
public sealed record BestFixRow(string Title, string Gain, System.Windows.Input.ICommand Fix)
{
    /// <summary>Le bouton pour le lecteur d'écran : ce qu'il fait, puis de quelle correction il s'agit.</summary>
    public string FixName => T("{0} : {1}", Ui.FixThis, Title);

    public override string ToString() => Title;
}

/// <summary>
/// Accueil simple, ou complet en mode technicien (0.8.6, un seul interrupteur) : rien n'est retiré, seulement rangé dans
/// l'Atelier, les Corrections et la barre de gauche ; score qui se remplit à la fin de l'audit ; « Quoi de neuf » en carte ; carte « Votre PC en un coup d'œil »
/// faite avec ce que l'audit a déjà lu (aucune nouvelle lecture du système). Depuis la 0.8.7, l'accueil simple n'a qu'une façon
/// d'entrer dans les outils, la liste « Que se passe-t-il ? » ; les cartes d'outils et les familles M·A·U·S sont dans l'accueil complet.
/// </summary>
public sealed partial class MainViewModel
{
    private const int ScoreAnimationMilliseconds = 900;
    private double _displayedScore = -1;
    private DispatcherTimer? _scoreTimer;
    private bool _homeComplete = AppearanceManager.Current.TechnicianMode;

    /// <summary>Accueil complet (toutes les cartes), réservé au mode technicien ; sinon l'accueil simple.</summary>
    public bool IsHomeComplete => _homeComplete;

    public bool IsHomeSimple => !IsHomeComplete;

    /// <summary>
    /// « Voir les constats », dans les deux accueils : la seule porte de l'accueil vers les Constats. Effacé à l'étape 2 du
    /// parcours, où le bouton principal porte déjà ce nom.
    /// </summary>
    public bool ShowSeeFindingsButton => HasAudit && !ShowReadFindingsButton;

    /// <summary>« Relancer l'audit » : l'accueil simple n'a qu'un bouton principal, « Corriger maintenant » s'il y a des corrections.</summary>
    public bool ShowRerunButton => HasAudit && (IsHomeComplete || !HasProposedChanges);

    /// <summary>
    /// Score affiché (anneau et chiffre) : il monte jusqu'au score à la fin de l'audit, sauf si les animations sont coupées.
    /// Avant tout audit dans cette fenêtre : celui du dernier audit gardé, en gris (<see cref="IsPastScore"/>), ou rien.
    /// </summary>
    public double DisplayedScore => HasScore ? _displayedScore : _pastScore;

    /// <summary>Tant que les choix d'affichage changent ailleurs (Paramètres), l'accueil suit.</summary>
    private void HookAppearance() => AppearanceManager.Changed += OnAppearanceChanged;

    private void UnhookAppearance()
    {
        AppearanceManager.Changed -= OnAppearanceChanged;
        _scoreTimer?.Stop();
    }

    private void OnAppearanceChanged(object? sender, EventArgs e)
    {
        _homeComplete = AppearanceManager.Current.TechnicianMode;
        foreach (var name in new[] { nameof(IsHomeComplete), nameof(IsHomeSimple), nameof(ShowRerunButton), nameof(ShowDriverCard), nameof(Symptoms) })
        {
            OnPropertyChanged(name);
        }

        NotifyNavBar();
    }

    private void SaveDisplayChoice(Func<UserPreferences, UserPreferences> change) =>
        Task.Run(() =>
        {
            try
            {
                PreferencesStore.Update(change);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or Maus.Core.Fixes.JournalUnsafeException or Maus.Core.Engine.Broker.EngineException)
            {
                // Non enregistré : le choix vaut pour cette ouverture de MAUS.
            }
        }).Forget("accueil : enregistrement d'un choix d'affichage");

    /// <summary>Les corrections qui rapportent le plus, calculées sur le dernier audit.</summary>
    public ObservableCollection<BestFixRow> BestFixes { get; } = [];

    public bool HasBestFixes => BestFixes.Count > 0;

    /// <summary>« 64 → 71 (+7) » après des corrections ; vide dès l'audit suivant.</summary>
    public string ScoreDeltaText { get; private set; } = string.Empty;

    public bool HasScoreDelta => ScoreDeltaText.Length > 0;

    /// <summary>Audit complet, et ni constat à traiter ni contrôle indéterminé.</summary>
    public bool IsAllGreen { get; private set; }

    /// <summary>État des pilotes graphiques en une ligne ; vide si l'audit n'en a lu aucun.</summary>
    public string DriverLine { get; private set; } = string.Empty;

    public bool ShowDriverCard => IsHomeComplete && DriverLine.Length > 0;

    /// <summary>Page officielle du fabricant, donnée par le constat d'un pilote à vérifier.</summary>
    public Uri? DriverPage { get; private set; }

    public bool HasDriverPage => DriverPage is not null;

    private ICommand? _openDriverPage;

    public ICommand OpenDriverPageCommand => _openDriverPage ??= new AsyncCommand(() =>
    {
        if (DriverPage is { } page)
        {
            ShellLauncher.OpenUrl(page);
        }
    });

    /// <summary>Corrections à proposer, état des pilotes et « tout est vert » après un audit ou un changement de constat.</summary>
    private void RefreshHomeInsights()
    {
        BestFixes.Clear();
        foreach (var gain in HealthScore.BestGains(_results, f => ChangesFor(f).Any()))
        {
            var finding = gain.Finding;
            BestFixes.Add(new BestFixRow(
                finding.Title,
                gain.Points switch
                {
                    1 => T("environ +1 point"),
                    > 0 => T("environ +{0} points", gain.Points),
                    _ => T("à corriger pour lever le plafond du score"),
                },
                new AsyncCommand(() =>
                {
                    ((IFindingActions)this).Fix(finding);
                })));
        }

        var findings = _results.SelectMany(r => r.Findings).ToList();
        DriverLine = HealthScore.DriverLine(findings) ?? string.Empty;
        DriverPage = findings
            .Where(f => f.Id.StartsWith("M09.driver.", StringComparison.Ordinal) && f.Status != FindingStatus.Ok)
            .Select(f => LinkText.FirstLink(f.Advice))
            .FirstOrDefault(link => link is not null);
        IsAllGreen = HasAudit && !IsScorePartial && NothingToHandle && findings.All(f => f.Status != FindingStatus.Unknown);
        ScoreDeltaText = string.Empty;
        foreach (var name in new[] { nameof(HasBestFixes), nameof(DriverLine), nameof(ShowDriverCard), nameof(DriverPage), nameof(HasDriverPage), nameof(IsAllGreen), nameof(ScoreDeltaText), nameof(HasScoreDelta) })
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>Après des corrections : montre le passage d'un score à l'autre à côté de l'anneau, qui avance déjà de lui-même.</summary>
    private void ShowScoreDelta(int before, int after)
    {
        ScoreDeltaText = T("{0} → {1} ({2:+0;-0;=})", before, after, after - before);
        OnPropertyChanged(nameof(ScoreDeltaText));
        OnPropertyChanged(nameof(HasScoreDelta));
    }

    /// <summary>Fait monter le score affiché jusqu'au nouveau score (environ une seconde, en ralentissant à la fin).</summary>
    private void AnimateScore(int target)
    {
        _scoreTimer?.Stop();
        var from = Math.Max(0, _displayedScore);
        if (target < 0 || !Motion.IsEnabled || System.Windows.Application.Current is null || Math.Abs(target - from) < 0.5)
        {
            SetDisplayedScore(target);
            return;
        }

        var started = DateTime.UtcNow;
        _scoreTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        _scoreTimer.Tick += (_, _) =>
        {
            var progress = Math.Min(1, (DateTime.UtcNow - started).TotalMilliseconds / ScoreAnimationMilliseconds);
            var eased = 1 - Math.Pow(1 - progress, 3);
            SetDisplayedScore(from + ((target - from) * eased));
            if (progress >= 1)
            {
                _scoreTimer?.Stop();
                SetDisplayedScore(target);
            }
        };
        _scoreTimer.Start();
    }

    private void SetDisplayedScore(double value)
    {
        _displayedScore = value;
        OnPropertyChanged(nameof(DisplayedScore));
        OnPropertyChanged(nameof(ScoreText));
    }

    // ----- Quoi de neuf, en carte sur l'accueil -----

    private IReadOnlyList<Views.VersionNews> _whatsNew = [];
    private string? _whatsNewVersion;

    /// <summary>Dernière version vue avant cette mise à jour, pour refaire la carte dans une autre langue.</summary>
    private string? _whatsNewSince;

    /// <summary>Version à noter comme vue quand l'accueil aura montré sa carte ; <c>null</c> : rien à noter.</summary>
    private string? _whatsNewToRemember;

    /// <summary>Une entrée par version sautée, la plus récente d'abord.</summary>
    public IReadOnlyList<Views.VersionNews> WhatsNew => _whatsNew;

    public bool ShowWhatsNew => _whatsNew.Count > 0;

    public string WhatsNewTitle => T("Quoi de neuf dans MAUS {0}", _whatsNewVersion ?? string.Empty);

    /// <summary>
    /// Après une mise à jour : les nouveautés des versions installées depuis <paramref name="lastSeen"/>, en carte, jusqu'à « Compris ».
    /// </summary>
    public void ShowWhatsNewFor(string version, string? lastSeen)
    {
        FillWhatsNew(version, lastSeen);
        _whatsNewToRemember = ShowWhatsNew ? version : null;
        Maus.Core.Diagnostics.BackgroundTasks.Forget(RememberNewsIfShownAsync(), "nouveautés : version vue");
    }

    private void FillWhatsNew(string version, string? lastSeen)
    {
        _whatsNewVersion = version;
        _whatsNewSince = lastSeen;
        _whatsNew = Views.VersionNotes.Since(lastSeen, version);
        OnPropertyChanged(nameof(WhatsNew));
        OnPropertyChanged(nameof(ShowWhatsNew));
        OnPropertyChanged(nameof(WhatsNewTitle));
    }

    /// <summary>
    /// Changement de langue : la carte pas encore fermée est refaite, dans la nouvelle langue. Rien n'est noté ici, avant que la fenêtre
    /// soit affichée : ce qui restait à noter l'est quand la personne ouvre l'accueil, ou clique « Compris ».
    /// </summary>
    private void KeepWhatsNewOf(MainViewModel replaced)
    {
        if (replaced is { ShowWhatsNew: true, _whatsNewVersion: { } version })
        {
            FillWhatsNew(version, replaced._whatsNewSince);
            _whatsNewToRemember = replaced._whatsNewToRemember;
        }
    }

    /// <summary>
    /// La version n'est notée comme vue que quand l'accueil est affiché avec la carte : MAUS peut rouvrir sur l'Atelier ou le Benchmark, et la
    /// carte doit alors attendre l'accueil, ou l'ouverture suivante. « Compris », sur l'accueil, la note si ce n'est pas encore fait.
    /// </summary>
    private Task RememberNewsIfShownAsync()
    {
        if (_whatsNewToRemember is not { } version || SelectedTab != TabHome)
        {
            return Task.CompletedTask;
        }

        _whatsNewToRemember = null;
        return Task.Run(() =>
        {
            try
            {
                PreferencesStore.Update(p => p with { LastSeenVersion = version });
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or Maus.Core.Fixes.JournalUnsafeException or Maus.Core.Engine.Broker.EngineException)
            {
                // Non enregistré : les nouveautés reviendront à la prochaine ouverture.
                Maus.Core.Diagnostics.Breadcrumbs.Add("nouveautés : version vue non enregistrée");
            }
        });
    }

    public ICommand DismissWhatsNewCommand => _dismissWhatsNew ??= new ParameterCommand(_ =>
    {
        _whatsNew = [];
        OnPropertyChanged(nameof(WhatsNew));
        OnPropertyChanged(nameof(ShowWhatsNew));
        Maus.Core.Diagnostics.BackgroundTasks.Forget(RememberNewsIfShownAsync(), "nouveautés : version vue");
    });

    private ICommand? _dismissWhatsNew;

    public ICommand OpenWhatsNewPageCommand => _openWhatsNewPage ??= new ParameterCommand(_ =>
    {
        if (_whatsNewVersion is { } version)
        {
            ShellLauncher.OpenUrl(new Uri(ProjectLinks.Repository + "/releases/tag/" + Uri.EscapeDataString(version)));
        }
    });

    private ICommand? _openWhatsNewPage;

    // ----- Votre PC en un coup d'œil -----

    /// <summary>Processeur, carte graphique, mémoire et disques, avec la couleur des constats qui les concernent.</summary>
    public ObservableCollection<GlanceItem> Glance { get; } = [];

    public bool HasGlance => Glance.Count > 0;

    /// <summary>Recalculée après chaque audit, seulement avec ce qu'il a lu.</summary>
    private void RefreshGlance()
    {
        Glance.Clear();
        if (_lastContext is { } context)
        {
            var findings = _results.SelectMany(r => r.Findings).ToList();
            foreach (var item in BuildGlance(context.Hardware, findings))
            {
                Glance.Add(item);
            }
        }

        OnPropertyChanged(nameof(HasGlance));
    }

    internal static IEnumerable<GlanceItem> BuildGlance(Maus.Core.Hardware.HardwareProfile hardware, IReadOnlyList<Finding> findings)
    {
        if (!string.IsNullOrWhiteSpace(hardware.Cpu.Name) && hardware.Cpu != Maus.Core.Hardware.CpuInfo.Unknown)
        {
            yield return new(T("Processeur"), hardware.Cpu.Name.Trim(), StatusOf(Concerning(findings, "M16.cpu", "M08.intel-microcode")), "");
        }

        var gpu = hardware.Gpus.FirstOrDefault(g => !g.IsIntegrated) ?? (hardware.Gpus.Count > 0 ? hardware.Gpus[0] : null);
        if (gpu is not null)
        {
            // Les écrans ne comptent ici que pour un écart : un HDR illisible ou un écran conforme ne dit rien de la carte.
            yield return new(T("Carte graphique"), gpu.Name.Trim(), StatusOf(Concerning(findings, "M09.", "M16.gpu").Concat(Concerning(findings, "M14.").Where(IsDeviation))), "");
        }

        if (findings.FirstOrDefault(f => f.Id == "M10.capacity")?.Current is { Length: > 0 } memory)
        {
            // La tension des barrettes (module 16) ne compte ici que pour un écart : un BIOS peut ne pas la donner.
            yield return new(T("Mémoire"), memory, StatusOf(Concerning(findings, "M10.").Concat(Concerning(findings, "M16.memory-voltage").Where(IsDeviation))), "");
        }

        // M11.disks n'existe que si la liste des disques n'a pas pu être lue. Le bridage du processeur (M11.firmware-throttling) n'est pas un disque.
        if (findings.FirstOrDefault(f => f.Id is "M11.system-disk" or "M11.disks") is { } disk)
        {
            var disks = Concerning(findings, "M11.disk", "M11.system-disk", "M11.free-space", "M11.trim").ToList();
            yield return new(T("Disques"), DisksValue(disk, disks), StatusOf(disks), "");
        }
    }

    /// <summary>
    /// Le disque de Windows, puis les contrôles qui donnent son état à la ligne : elle juge tous les disques du PC, et l'écart
    /// d'un autre disque ne doit pas se lire comme celui du disque de Windows.
    /// </summary>
    private static string DisksValue(Finding windowsDisk, List<Finding> disks)
    {
        var value = T("Disque de Windows : {0}", windowsDisk.Current ?? T("non lu"));
        var status = StatusOf(disks);
        var causes = disks.Where(f => f.Status == status && (f != windowsDisk || f.Current is not null)).ToList();
        if (status == FindingStatus.Unknown)
        {
            // Un disque peut donner sa température et ses heures, mais pas ses erreurs : il a été lu, en partie.
            var unread = Titles(causes.Where(f => f.Current is null));
            var partly = Titles(causes.Where(f => f.Current is not null));
            return value + (unread.Length > 0 ? " · " + T("Non lu : {0}", unread) : string.Empty) + (partly.Length > 0 ? " · " + T("Lu en partie : {0}", partly) : string.Empty);
        }

        return causes.Count > 0 && disks.Any(IsDeviation) ? value + " · " + T("À vérifier : {0}", Titles(causes)) : value;

        static string Titles(IEnumerable<Finding> findings) => string.Join(" · ", findings.Select(f => f.Title));
    }

    private static bool IsDeviation(Finding finding) => finding.Status is FindingStatus.Problem or FindingStatus.Warning or FindingStatus.Improvable;

    private static IEnumerable<Finding> Concerning(IReadOnlyList<Finding> findings, params string[] prefixes) =>
        findings.Where(f => prefixes.Any(p => f.Id.StartsWith(p, StringComparison.Ordinal)));

    /// <summary>
    /// État du plus grave des constats concernés. « Conforme » demande un vrai conforme et rien d'indéterminé : une simple fiche
    /// d'identité reste une information, et ce qui n'a pas pu être lu est dit indéterminé.
    /// </summary>
    private static FindingStatus StatusOf(IEnumerable<Finding> related)
    {
        var statuses = related.Select(f => f.Status).ToList();
        var worst = statuses.Count == 0 ? FindingStatus.Unknown : statuses.MaxBy(s => s.Rank());
        return worst == FindingStatus.Info && statuses.Contains(FindingStatus.Ok) ? FindingStatus.Ok : worst;
    }
}

using Maus.Core.Modules.M11Health;
using Maus.Core.Modules.M12Startup;
using Maus.Core.Workshop;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Simple;

/// <summary>« Par quoi commencer » : une seule action, et le module dont les constats aident à la faire (<c>null</c> : tout est déjà à l'écran).</summary>
public sealed record SlowPcStep(string Text, string? ModuleId);

/// <summary>
/// « Pourquoi mon PC est lent ? » : ce que le dernier test a déjà vu et qui peut expliquer un PC lent, à lire pendant la minute de mesure,
/// puis une seule action à faire en premier. MAUS constate, il ne prouve pas : aucune phrase n'affirme de cause ni ne promet de gain. Un
/// point marqué « voulu » n'est pas repris, une lecture impossible est dite.
/// </summary>
public sealed class SlowPcAnswer
{
    private const string HealthModule = "M11";
    private const string StartupModule = "M12";

    /// <summary>Les constats des disques (<see cref="HardwareHealthModule"/>) : « M11.disk-0-health », « M11.disk-0-nvme »…</summary>
    private const string DiskPrefix = "M11.disk-";
    private const string DiskHealthSuffix = "-health";
    private const string DiskJournalSuffix = "-nvme";

    private readonly string? _failingDisk;
    private readonly string? _lowSpace;
    private readonly bool _onHardDisk;
    private readonly bool _optionalAtStartup;

    private SlowPcAnswer(IReadOnlyList<ModuleResult> results, DateTimeOffset at)
    {
        Title = T("Ce que le test a vu (test du {0})", at.ToString("g", Culture));
        var findings = results.SelectMany(r => r.Findings).ToList();
        var lines = new List<string>();
        var fine = new List<string>();
        var unread = new List<string>();

        // Un même disque a plusieurs constats : il est jugé et nommé une seule fois.
        var disks = findings.Where(f => DiskOf(f) is not null).ToLookup(f => DiskOf(f)!, StringComparer.Ordinal);
        var bad = disks.Where(d => d.Any(f => Deviates(f) && (IsFailing(f) || ReadErrors(f) > 0))).ToList();
        var watched = disks.Where(d => d.Any(Deviates)).Except(bad).ToList();
        if (bad.Count > 0)
        {
            lines.Add(T("Le test a signalé un problème de disque : {0}. Un disque en mauvais état peut expliquer un PC lent, et peut perdre des fichiers.", Names(bad)));
        }

        if (watched.Count > 0)
        {
            lines.Add(T("Le test a signalé un point à surveiller sur un disque ({0}) : voyez les constats de la santé du matériel.", Names(watched)));
        }

        _failingDisk = bad.Where(d => d.Any(f => Deviates(f) && IsFailing(f))).ToList() is { Count: > 0 } failing ? Names(failing) : null;
        var health = disks.SelectMany(d => d).Where(f => f.Id.EndsWith(DiskHealthSuffix, StringComparison.Ordinal)).ToList();
        if (health.Count == 0 || health.Exists(f => f.Status == FindingStatus.Unknown))
        {
            unread.Add(T("l'état des disques"));
        }
        else
        {
            // Windows peut dire sain un disque dont personne n'a lu les erreurs : son avis reste dit, sans passer pour un contrôle complet.
            var uncounted = disks.Where(d => !d.Any(f => ReadErrors(f) is not null)).ToList();
            if (uncounted.Count > 0)
            {
                unread.Add(T("les compteurs d'erreurs de disque ({0})", Names(uncounted)));
            }

            if (bad.Count == 0 && watched.Count == 0 && !disks.SelectMany(d => d).Any(f => f.AcknowledgedFrom is not null))
            {
                fine.Add(uncounted.Count > 0 ? T("l'état des disques selon Windows") : T("l'état des disques"));
            }
        }

        if (Look(HardwareHealthModule.FreeSpaceId, T("la place libre")) is { } space)
        {
            _lowSpace = space.Current;
            lines.Add(T("Il reste peu de place sur le disque de Windows : {0}. Cela peut expliquer un PC lent.", space.Current));
        }

        if (Look(HardwareHealthModule.SystemDiskId, T("le type du disque de Windows")) is not null)
        {
            _onHardDisk = true;
            lines.Add(T("Windows est sur un disque dur : cela peut expliquer un démarrage lent et des programmes longs à s'ouvrir."));
        }

        var startup = new List<string>();
        switch (findings.Find(f => f.Id == StartupAppsModule.BootTimeId))
        {
            case { Status: not FindingStatus.Unknown, AcknowledgedFrom: null } boot:
                startup.Add(T("Dernier démarrage mesuré par Windows : {0}.", boot.Current));
                break;
            case null or { AcknowledgedFrom: null }:
                unread.Add(T("la durée du démarrage"));
                break;
        }

        _optionalAtStartup = findings.Exists(StartupAppsModule.LaunchesSomethingOptional);
        switch (findings.Find(f => f.Id == StartupAppsModule.SummaryId))
        {
            case null or { Status: FindingStatus.Unknown }:
                unread.Add(T("les programmes lancés avec Windows"));
                break;
            case { AcknowledgedFrom: null } summary:
                var count = StartupAppsModule.CountLaunches(findings);
                if (summary.ProfileSetAside)
                {
                    unread.Add(T("les programmes lancés avec votre session"));
                }

                // Une source du démarrage (registre, dossier, applications du Store) que Windows n'a pas laissé lire : le décompte ne l'a pas.
                if (findings.Exists(f => f.Id.StartsWith(StartupAppsModule.SourceUnreadPrefix, StringComparison.Ordinal) && f is { Status: FindingStatus.Unknown, AcknowledgedFrom: null }))
                {
                    unread.Add(T("une partie des programmes lancés avec Windows"));
                }

                startup.Add((summary.ProfileSetAside ? T("Programmes lancés avec Windows pour tous les comptes : {0}.", count) : T("Programmes lancés avec Windows : {0}.", count))
                    + (_optionalAtStartup ? T(" Ils peuvent expliquer une ouverture de session lente.") : string.Empty));
                break;
        }

        if (startup.Count > 0)
        {
            lines.Add(string.Join(" ", startup));
        }

        if (fine.Count > 0)
        {
            lines.Add(T("Rien à signaler pour : {0}.", string.Join(", ", fine)));
        }

        if (unread.Count > 0)
        {
            lines.Add(T("Pas lu par ce test : {0}.", string.Join(", ", unread)));
        }

        Lines = lines;

        // Le constat s'il s'écarte de ce qui est attendu ; sinon, il est rangé parmi ce qui va, ou ce qui n'a pas été lu.
        Finding? Look(string id, string name)
        {
            var finding = findings.Find(f => f.Id == id);
            if (finding is null or { Status: FindingStatus.Unknown, AcknowledgedFrom: null })
            {
                unread.Add(name);
            }
            else if (finding is { Status: FindingStatus.Ok })
            {
                fine.Add(name);
            }

            return finding is not null && Deviates(finding) ? finding : null;
        }
    }

    public string Title { get; }

    /// <summary>Une phrase par sujet, dans l'ordre de <see cref="OrderNote"/>, puis ce qui va et ce qui n'a pas été lu.</summary>
    public IReadOnlyList<string> Lines { get; }

    /// <summary>À la place de ce rappel, quand aucun test n'a été fait depuis l'ouverture de la fenêtre.</summary>
    public static string NoTestText => T("Pas encore de test dans cette fenêtre : MAUS ne peut donc rien rappeler ici du disque ni du démarrage.");

    /// <summary>Aucune source ne publie cet ordre : la phrase est affichée avec l'action (principe 7).</summary>
    public static string OrderNote => T("Une seule action à la fois, dans un ordre choisi par MAUS : l'état des disques, ce qui est surchargé pendant la minute, la place libre, le type du disque, puis le démarrage.");

    /// <summary>Le rappel du dernier test ; <c>null</c> si aucun n'a été fait depuis l'ouverture de la fenêtre.</summary>
    public static SlowPcAnswer? From(IReadOnlyList<ModuleResult> results, DateTimeOffset? at)
    {
        ArgumentNullException.ThrowIfNull(results);

        return at is { } tested ? new SlowPcAnswer(results, tested) : null;
    }

    /// <summary>L'action à faire en premier, d'après le dernier test et la minute de mesure ; <c>null</c> : rien ne ressort.</summary>
    public static SlowPcStep? FirstStep(SlowPcAnswer? seen, IReadOnlyList<SlownessCause> causes)
    {
        ArgumentNullException.ThrowIfNull(causes);

        if (seen?._failingDisk is { } disk)
        {
            return new(T("Copiez d'abord vos fichiers importants sur un autre support : le test a signalé un disque en mauvais état ({0}).", disk), HealthModule);
        }

        return causes.Min(c => c.Kind) switch
        {
            SlownessKind.Memory => new(T("Fermez les programmes dont vous n'avez pas besoin : la mémoire vive est presque pleine."), null),
            SlownessKind.Disk => new(T("Laissez finir ce qui occupe le disque (une mise à jour ou une copie, par exemple), ou fermez le programme qui s'en sert le plus, si vous n'en avez pas besoin."), null),
            SlownessKind.Cpu => new(T("Laissez finir ce qui occupe le processeur (une mise à jour ou une analyse antivirus, par exemple), ou fermez le programme qui s'en sert le plus, si vous n'en avez pas besoin."), null),
            SlownessKind.Heat => new(T("Si le processeur chauffe aussi au repos, vérifiez son refroidissement : grilles dégagées, ventilateurs qui tournent."), null),
            SlownessKind.Gpu => new(T("Si vous n'êtes pas dans un jeu, cherchez dans la liste quel programme utilise la carte graphique."), null),
            _ when seen?._lowSpace is { } space => new(T("Libérez de la place sur le disque de Windows : {0}.", space), HealthModule),
            _ when seen?._onHardDisk == true => new(T("Voyez si Windows peut passer sur un SSD : il est sur un disque dur."), HealthModule),
            _ when seen?._optionalAtStartup == true => new(T("Regardez les programmes lancés avec Windows : le test en a trouvé dont vous pouvez sans doute vous passer au démarrage."), StartupModule),
            _ => null,
        };
    }

    private static bool Deviates(Finding finding) =>
        finding is { AcknowledgedFrom: null, Status: FindingStatus.Problem or FindingStatus.Warning or FindingStatus.Improvable };

    /// <summary>
    /// Le disque lui-même lâche, d'après Windows ou d'après lui : ses fichiers passent avant la lenteur. Une usure, une température ou la
    /// panne d'un dispositif annexe d'un SSD (gravité moindre) sont dites, sans prendre cette place.
    /// </summary>
    private static bool IsFailing(Finding disk) =>
        disk.Id.EndsWith(DiskHealthSuffix, StringComparison.Ordinal)
        || (disk.Status == FindingStatus.Problem
            && (disk.Severity == Severity.Critical || !disk.Id.EndsWith(DiskJournalSuffix, StringComparison.Ordinal)));

    /// <summary>« 0 » pour « M11.disk-0-health » ; <c>null</c> pour un constat qui ne porte pas sur un disque précis (« M11.disk-reliability »).</summary>
    private static string? DiskOf(Finding finding) =>
        finding.Id.StartsWith(DiskPrefix, StringComparison.Ordinal) && finding.Id.LastIndexOf('-') is var end && end > DiskPrefix.Length
            ? finding.Id[DiskPrefix.Length..end]
            : null;

    /// <summary>Erreurs que le disque n'a pas pu corriger, d'après ses compteurs ou son journal ; <c>null</c> : non lues.</summary>
    private static double? ReadErrors(Finding disk) =>
        disk.Measures is { } measures && measures.TryGetValue(MeasureHistory.Errors, out var errors) ? errors : null;

    /// <summary>Deux disques du même modèle gardent ce qui les distingue : la personne doit savoir lequel est en cause.</summary>
    private static string Names(IEnumerable<IGrouping<string, Finding>> disks) =>
        string.Join(", ", disks.Select(d => d.Select(f => f.MeasuredLabel ?? f.MeasuredItem).FirstOrDefault(name => name is not null) ?? d.First().Title));
}

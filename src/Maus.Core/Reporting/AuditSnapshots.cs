using System.Text.Json;
using System.Text.Json.Serialization;
using Maus.Core.Localization;
using Maus.Core.Platform;
using Maus.Core.Preferences;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Reporting;

/// <summary>Un constat tel qu'il était lors d'un audit passé (l'état et la valeur lue, sans les explications).</summary>
/// <param name="Acknowledged">Marqué « voulu » à cet audit : <paramref name="Status"/> reste son état d'origine, pour la comparaison, mais la carte « Dernier audit » ne le signale pas.</param>
/// <param name="Enabled">Entrée de démarrage : activée ou désactivée ; <c>null</c> pour un autre constat, ou un résumé écrit avant ce champ.</param>
/// <param name="Item">
/// Appareil que le constat désigne, tel que le matériel se nomme (<see cref="Finding.MeasuredItem"/> : écran, disque, carte graphique),
/// quand son identifiant ne dit que sa place (« écran 1 », « disque 0 ») ; <c>null</c> pour un autre constat, ou un résumé écrit avant ce
/// champ (0.8.7.1).
/// </param>
/// <param name="French">
/// Titre français, la langue source de MAUS, d'un audit fait dans une autre langue : il se traduit dans n'importe laquelle. <c>null</c> : audit
/// en français, titre qui n'est pas un texte de MAUS (un programme au démarrage), ou résumé écrit avant ce champ.
/// </param>
/// <param name="HasOwnCause">Voir <see cref="Finding.HasOwnCause"/> ; <c>false</c> aussi pour un résumé écrit avant ce champ.</param>
/// <param name="IsChoice">
/// Voir <see cref="Finding.IsChoice"/> : <paramref name="Status"/> est alors une simple information, marque « voulu » ou non, mais la valeur n'est
/// pas celle que MAUS pose. <c>false</c> aussi pour un résumé écrit avant ce champ, où un tel réglage était encore une optimisation.
/// </param>
/// <param name="WantedAt">
/// Date d'une marque « voulu » posée après cet audit, quand le constat relu ce jour-là avait encore le même état d'origine, sur le même
/// appareil ; <c>null</c> sinon (voir <see cref="AuditSnapshot.WithLaterMarksOf"/>).
/// </param>
public sealed record SnapshotFinding(string Id, string ModuleId, string Title, FindingStatus Status, [property: JsonIgnore] string? Current = null, bool Acknowledged = false, bool? Enabled = null, string? Item = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? French = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool HasOwnCause = false, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsChoice = false, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? WantedAt = null);

/// <summary>Résumé d'un audit gardé sur ce PC, pour le comparer aux suivants et le retrouver à l'ouverture (0.8.6).</summary>
/// <param name="Score">Score sur 100, ou <see cref="NoScore"/> pour un audit de la semaine sans droits.</param>
/// <param name="Weekly">Audit de la semaine, sans réseau : il se montre, mais ne se compare pas aux audits lancés à la main.</param>
/// <param name="MausVersion">Version de MAUS qui a fait l'audit : un contrôle ajouté par une version suivante n'est pas un changement du PC. <c>null</c> : résumé écrit avant ce champ.</param>
/// <param name="Tasks">Tâches tierces lancées à l'ouverture de session (voir <see cref="Follow.WhatChanged.KeptTasks"/>). <c>null</c> : non lues, ou résumé écrit avant ce champ.</param>
/// <param name="Drivers">Pilotes hors Microsoft (voir <see cref="Follow.WhatChanged.KeptDrivers"/>). <c>null</c> : non lus, ou résumé écrit avant ce champ. Si ce que ces deux listes gardent change un jour, changer le nom du champ : l'ancienne liste ne se comparerait plus à la nouvelle.</param>
/// <param name="OtherAccount">Fait avec un autre compte administrateur : le registre et les dossiers « de l'utilisateur » lus sont les siens, une absence n'y prouve rien.</param>
/// <param name="LaptopChoice">Choix du portable suivi par cet audit (<see cref="LaptopPowerChoice"/>), gardé comme un texte : celui d'une version plus récente se relit aussi. <c>null</c> : résumé écrit avant ce champ.</param>
/// <param name="GameProfile">Profil de jeu choisi que suit cet audit, ou <see cref="DeducedGameProfile"/> ; <c>null</c> : résumé écrit avant ce champ.</param>
/// <param name="Language">Langue des titres dans le fichier ; <c>null</c> : résumé écrit avant ce champ. Relus, ils sont dans la langue d'aujourd'hui.</param>
public sealed record AuditSnapshot(DateTimeOffset At, string Build, int Score, IReadOnlyList<SnapshotFinding> Findings, bool IsPartial = false, bool Weekly = false, string? MausVersion = null, IReadOnlyList<FollowedItem>? Tasks = null, IReadOnlyList<FollowedItem>? Drivers = null, bool OtherAccount = false, string? Language = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LaptopChoice = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? GameProfile = null)
{
    /// <summary>Pas de score gardé : des contrôles n'ont pas été lus, le chiffre paraîtrait meilleur que la réalité.</summary>
    public const int NoScore = -1;

    /// <summary>Aucun profil de jeu choisi : MAUS l'a déduit du PC.</summary>
    public const int DeducedGameProfile = 0;

    [JsonIgnore]
    public bool HasScore => Score >= 0;

    /// <summary>Audit de la semaine sans droits : des contrôles restent non lus.</summary>
    [JsonIgnore]
    public bool WithoutRights => Weekly && !HasScore;

    /// <summary>Ce que l'audit a pu lire : lancé à la main, de la semaine avec droits (sans réseau), de la semaine sans droits. Une absence ne vaut que face à un audit qui ne lit pas plus.</summary>
    [JsonIgnore]
    public int ReadingLevel => !Weekly ? 2 : HasScore ? 1 : 0;

    /// <param name="results">Les résultats de l'audit.</param>
    /// <param name="build">Version de Windows lue par l'audit.</param>
    /// <param name="at">Date de l'audit.</param>
    /// <param name="choices">Les choix que ces résultats suivent ; <c>null</c> s'ils ne sont pas connus : ils ne se comparent alors pas.</param>
    public static AuditSnapshot From(IReadOnlyCollection<ModuleResult> results, string build, DateTimeOffset at, UserPreferences? choices = null)
    {
        ArgumentNullException.ThrowIfNull(results);
        return new(at, build, HealthScore.Compute(results),
            [.. results.SelectMany(r => r.Findings.Select(f => new SnapshotFinding(f.Id, r.ModuleId, f.Title, f.IsChoice ? f.Status : f.AcknowledgedFrom ?? f.Status, f.Current, f.AcknowledgedFrom is not null, f.Enabled, f.MeasuredItem, FrenchTitle(f), f.HasOwnCause, f.IsChoice)))],
            HealthScore.Explain([.. results]).IsPartial,
            MausVersion: AppVersion.Display,
            Tasks: Followed(results, Follow.WhatChanged.TasksFindingId),
            Drivers: Followed(results, Follow.WhatChanged.DriversFindingId),
            Language: Texts.Language,
            LaptopChoice: choices?.LaptopPower.ToString(),
            GameProfile: choices is null ? null : choices.GameBarProfile ?? DeducedGameProfile);
    }

    /// <summary>
    /// Le même audit avec les marques « voulu » de ces résultats, relus après un choix : l'état et la valeur constatés à l'audit ne
    /// changent pas. Un constat absent de ces résultats garde sa marque.
    /// </summary>
    /// <param name="results">Les résultats relus.</param>
    /// <param name="marks">Les marques enregistrées : elles donnent la date de celles posées depuis cet audit.</param>
    public AuditSnapshot WithMarksOf(IEnumerable<ModuleResult> results, IReadOnlyCollection<Acknowledgement> marks)
    {
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(marks);
        var read = results.SelectMany(r => r.Findings.Select(f => (Key: (r.ModuleId, f.Id), Finding: f))).DistinctBy(x => x.Key).ToDictionary(x => x.Key, x => x.Finding);
        return this with
        {
            Findings =
            [
                .. Findings.Select(f => !read.TryGetValue((f.ModuleId, f.Id), out var now) ? f
                    : f with { Acknowledged = now.AcknowledgedFrom is not null, WantedAt = now.AcknowledgedFrom == f.Status && now.MeasuredItem == f.Item ? MarkedAt(f.Id) : null }),
            ],
        };

        DateTimeOffset? MarkedAt(string id) => marks.FirstOrDefault(m => m.FindingId == id)?.At is { } at && at > At ? at : null;
    }

    /// <summary>
    /// Cet audit de la semaine, pour l'affichage seulement : un constat y est « voulu » aussi quand la personne l'a marqué après lui, depuis
    /// une fenêtre qui montrait encore un audit plus ancien, et que MAUS l'a relu alors dans le même état, sur le même appareil. Le
    /// résumé gardé de la semaine ne change pas. Une marque plus ancienne que lui ne compte pas : il l'a déjà comparée à ce qu'il a lu.
    /// </summary>
    /// <param name="kept">Les audits gardés, du plus ancien au plus récent.</param>
    public AuditSnapshot WithLaterMarksOf(IReadOnlyList<AuditSnapshot> kept)
    {
        ArgumentNullException.ThrowIfNull(kept);
        if (!Weekly || kept.LastOrDefault(s => !s.Weekly && s.At < At) is not { OtherAccount: false } before)
        {
            return this;
        }

        var later = before.Findings.Where(f => f.Acknowledged && f.WantedAt > At).Select(f => (f.ModuleId, f.Id, f.Status, f.Item)).ToHashSet();
        return later.Count == 0 ? this : this with { Findings = [.. Findings.Select(f => later.Contains((f.ModuleId, f.Id, f.Status, f.Item)) ? f with { Acknowledged = true } : f)] };
    }

    private static string? FrenchTitle(Finding finding) =>
        Texts.Language == "fr" || Follow.WhatChanged.IsStartupEntry(finding.Id) ? null : KeptTitles.FrenchOf(finding.Title, Texts.Language);

    private static IReadOnlyList<FollowedItem>? Followed(IReadOnlyCollection<ModuleResult> results, string findingId) =>
        results.SelectMany(r => r.Findings).FirstOrDefault(f => f.Id == findingId)?.Followed;

    /// <summary>
    /// Résumé de l'audit de la semaine. Sans droits (le cas normal : la tâche n'en a pas), des contrôles restent gris : le résumé garde
    /// les constats lus, pas de chiffre. Un module en erreur ou en délai dépassé le rend partiel (<see cref="IsPartial"/>) : il est gardé
    /// quand même, l'alerte de cet audit y mène.
    /// </summary>
    public static AuditSnapshot ForWeeklyAudit(IReadOnlyCollection<ModuleResult> results, string build, DateTimeOffset at, bool elevated, UserPreferences? choices = null)
    {
        var summary = From(results, build, at, choices);
        return summary with { Score = elevated ? summary.Score : NoScore, Weekly = true };
    }
}

/// <summary>Sens d'un changement entre deux audits.</summary>
public enum AuditChangeKind
{
    Worse,
    Better,
    New,
    Gone,

    /// <summary>
    /// Présent dans un seul des deux audits, sans qu'on puisse conclure : MAUS a changé de version (c'est peut-être un contrôle
    /// ajouté ou retiré), ou l'audit qui ne le montre pas lit moins que l'autre. Ni une aggravation ni un progrès.
    /// </summary>
    NotComparable,
}

/// <summary>Un constat dont l'état a changé entre deux audits.</summary>
/// <param name="MausVersionChanged">
/// Verdict changé (<see cref="AuditChangeKind.Worse"/> ou <see cref="AuditChangeKind.Better"/>) entre deux audits faits par des versions
/// différentes de MAUS, ou dont l'une n'est pas connue : la règle a pu changer avec MAUS, sans que le PC bouge (0.8.7.1).
/// </param>
/// <param name="OtherDevice">
/// <see cref="AuditChangeKind.NotComparable"/> parce qu'un autre appareil occupe la même place d'un audit à l'autre (écran débranché, disques
/// renumérotés) : le verdict d'un appareil ne se compare pas à celui d'un autre (0.8.7.1).
/// </param>
/// <param name="Acknowledged">Marqué « voulu » dans l'audit le plus récent : le changement est montré, sans être compté comme une aggravation.</param>
public sealed record AuditChange(AuditChangeKind Kind, string Title, string ModuleId, FindingStatus? Before, FindingStatus? After, string? CurrentBefore = null, string? CurrentAfter = null, string? FindingId = null, bool MausVersionChanged = false, bool OtherDevice = false, bool Acknowledged = false);

/// <summary>Ce que la comparaison de deux audits laisse de côté, en une phrase.</summary>
/// <param name="OneVerdictDid">Un verdict du PC a bien changé : le reste n'a « pas d'autre changement ». Sinon, seul un choix ou une règle de MAUS a changé.</param>
public sealed record ComparisonAside(string Text, bool OneVerdictDid);

/// <summary>
/// Ce qui a changé entre deux audits : seulement les changements d'état, car une valeur lue (température, espace libre) bouge
/// tout le temps. Un module absent de l'un des deux audits (non choisi, en erreur) n'est pas comparé : rien n'y a été lu, ce
/// n'est ni une amélioration ni une aggravation. Un état indéterminé ne se compare pas non plus. Un constat présent d'un seul
/// côté n'est dit « nouveau » ou « disparu » que si la même version de MAUS a fait les deux audits, avec le même compte, et que
/// l'audit qui ne le montre pas lit au moins autant que l'autre : sinon, <see cref="AuditChangeKind.NotComparable"/>. Un verdict
/// changé entre deux versions de MAUS reste un changement, marqué <see cref="AuditChange.MausVersionChanged"/> : ceux qui l'affichent
/// ne le comptent ni comme une aggravation ni comme un progrès du PC. Un constat dont l'identifiant ne dit que la place d'un appareil
/// n'est comparé que si c'est le même appareil des deux côtés (<see cref="SnapshotFinding.Item"/>) ; sinon,
/// <see cref="AuditChangeKind.NotComparable"/> marqué <see cref="AuditChange.OtherDevice"/>.
/// </summary>
public static class AuditComparison
{
    /// <summary>Même version de MAUS, connue des deux côtés : un résumé écrit avant ce champ ne prouve rien.</summary>
    public static bool SameMausVersion(AuditSnapshot first, AuditSnapshot second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        return first.MausVersion is { } version && string.Equals(version, second.MausVersion, StringComparison.Ordinal);
    }

    public static IReadOnlyList<AuditChange> Compare(AuditSnapshot older, AuditSnapshot newer)
    {
        ArgumentNullException.ThrowIfNull(older);
        ArgumentNullException.ThrowIfNull(newer);

        var before = older.Findings.DistinctBy(f => f.Id, StringComparer.Ordinal).ToDictionary(f => f.Id, StringComparer.Ordinal);
        var after = newer.Findings.DistinctBy(f => f.Id, StringComparer.Ordinal).ToDictionary(f => f.Id, StringComparer.Ordinal);
        var modulesBefore = older.Findings.Select(f => f.ModuleId).ToHashSet(StringComparer.Ordinal);
        var modulesAfter = newer.Findings.Select(f => f.ModuleId).ToHashSet(StringComparer.Ordinal);
        var sameMaus = SameMausVersion(older, newer) && older.OtherAccount == newer.OtherAccount;
        var canSayNew = sameMaus && older.ReadingLevel >= newer.ReadingLevel;
        var canSayGone = sameMaus && newer.ReadingLevel >= older.ReadingLevel;
        var changes = new List<AuditChange>();
        foreach (var (id, now) in after)
        {
            if (before.TryGetValue(id, out var then))
            {
                // Même place, autre appareil (un écran branché ou débranché change l'ordre, Windows renumérote un disque) : ce n'est ni
                // une aggravation ni un progrès, seulement un appareil que l'audit d'avant ne montrait pas à cette place.
                if (then.Item is { } itemBefore && now.Item is { } itemAfter && !string.Equals(itemBefore, itemAfter, StringComparison.OrdinalIgnoreCase))
                {
                    if (NeedsAction(now.Status) || NeedsAction(then.Status))
                    {
                        changes.Add(new(AuditChangeKind.NotComparable, now.Title, now.ModuleId, then.Status, now.Status, then.Current, now.Current, id, OtherDevice: true));
                    }

                    continue;
                }

                if (ChangedInMaus(older, newer, then, now))
                {
                    continue;
                }

                // Un refus de pilote absent du journal n'est pas la preuve d'un pilote remplacé : ce journal est court, et tout pilote n'est
                // pas chargé à chaque démarrage. Rien n'est dit amélioré.
                if (id == DriverPolicyId && now.Status.Rank() < then.Status.Rank())
                {
                    continue;
                }

                // Conforme et Info ne demandent rien : passer de l'un à l'autre n'est ni une aggravation ni un progrès.
                if (now.Status != FindingStatus.Unknown && then.Status != FindingStatus.Unknown && now.Status.Rank() != then.Status.Rank()
                    && (NeedsAction(now.Status) || NeedsAction(then.Status)))
                {
                    changes.Add(new(now.Status.Rank() > then.Status.Rank() ? AuditChangeKind.Worse : AuditChangeKind.Better, now.Title, now.ModuleId, then.Status, now.Status, then.Current, now.Current, id,
                        !SameMausVersion(older, newer), Acknowledged: now.Acknowledged));
                }
            }
            else if (modulesBefore.Contains(now.ModuleId) && NeedsAction(now.Status))
            {
                changes.Add(new(canSayNew ? AuditChangeKind.New : AuditChangeKind.NotComparable, now.Title, now.ModuleId, null, now.Status, null, now.Current, id, Acknowledged: now.Acknowledged));
            }
        }

        foreach (var (id, then) in before)
        {
            if (!after.ContainsKey(id) && modulesAfter.Contains(then.ModuleId) && NeedsAction(then.Status))
            {
                changes.Add(new(canSayGone ? AuditChangeKind.Gone : AuditChangeKind.NotComparable, then.Title, then.ModuleId, then.Status, null, then.Current, null, id));
            }
        }

        return [.. changes.OrderBy(c => c.Kind is AuditChangeKind.Worse or AuditChangeKind.New ? 0 : 1)
            .ThenByDescending(c => (c.After ?? c.Before)!.Value.Rank())
            .ThenBy(c => c.Title, StringComparer.CurrentCulture)];
    }

    /// <summary>
    /// Un verdict au moins diffère entre ces deux audits parce qu'un choix ou une règle a changé dans MAUS : <see cref="Compare"/> n'en dit
    /// rien, mais les nombres de constats, eux, ne sont pas les mêmes.
    /// </summary>
    public static bool HasVerdictChangedInMaus(AuditSnapshot older, AuditSnapshot newer)
    {
        ArgumentNullException.ThrowIfNull(older);
        ArgumentNullException.ThrowIfNull(newer);
        var before = older.Findings.DistinctBy(f => f.Id, StringComparer.Ordinal).ToDictionary(f => f.Id, StringComparer.Ordinal);
        return newer.Findings.Any(now => before.TryGetValue(now.Id, out var then) && now.Status != then.Status
            && now.Status != FindingStatus.Unknown && then.Status != FindingStatus.Unknown
            && (NeedsAction(now.Status) || NeedsAction(then.Status)) && ChangedInMaus(older, newer, then, now));
    }

    /// <summary>
    /// Le refus de pilote que <see cref="Compare"/> laisse de côté : moins grave, ou plus signalé, sans que ce soit la preuve d'un pilote
    /// remplacé. <c>null</c> : rien de tel entre ces deux audits.
    /// </summary>
    public static SnapshotFinding? DriverRefusalLeftAside(AuditSnapshot older, AuditSnapshot newer)
    {
        ArgumentNullException.ThrowIfNull(older);
        ArgumentNullException.ThrowIfNull(newer);
        var now = newer.Findings.FirstOrDefault(f => f.Id == DriverPolicyId);
        return now is not null && now.Status != FindingStatus.Unknown
            && older.Findings.FirstOrDefault(f => f.Id == DriverPolicyId) is { } then && NeedsAction(then.Status) && now.Status.Rank() < then.Status.Rank()
            ? now
            : null;
    }

    /// <summary>
    /// Ce que <see cref="Compare"/> laisse de côté alors que les nombres de constats ne sont plus les mêmes, en une phrase ; <c>null</c> s'il n'y
    /// a rien à en dire. « Aucun changement » tout court ferait croire que le travail de la personne n'a servi à rien.
    /// </summary>
    public static ComparisonAside? LeftAside(AuditSnapshot older, AuditSnapshot newer)
    {
        var inMaus = HasVerdictChangedInMaus(older, newer) ? T("Les nombres peuvent différer : un choix ou une règle a changé dans MAUS.") : null;
        return DriverRefusalLeftAside(older, newer) is { } refusal
            ? new(T("« {0} » a changé d'état, mais MAUS ne peut pas dire que c'est réglé : Windows ne garde la trace de ces refus qu'un temps.", refusal.Title)
                + (inMaus is null ? string.Empty : " " + inMaus), OneVerdictDid: true)
            : inMaus is null ? null : new(inMaus, OneVerdictDid: false);
    }

    /// <summary>
    /// L'audit d'avant des corrections faites avant l'ouverture de MAUS : le dernier audit complet du même jour, plus ancien que la première.
    /// <c>null</c> si l'un des deux audits est partiel, fait avec un autre compte administrateur ou par une autre version de MAUS : un écart
    /// ne dirait alors rien de sûr du PC, et rien n'est comparé.
    /// </summary>
    /// <param name="kept">Audits gardés sur ce PC.</param>
    /// <param name="firstFix">Date de la première correction.</param>
    /// <param name="after">L'audit fait depuis, avec les droits administrateur.</param>
    public static AuditSnapshot? BeforeFixes(IEnumerable<AuditSnapshot> kept, DateTimeOffset firstFix, AuditSnapshot after)
    {
        ArgumentNullException.ThrowIfNull(kept);
        ArgumentNullException.ThrowIfNull(after);
        return after is { IsPartial: false, OtherAccount: false } && after.At > firstFix
            ? kept.Where(s => s is { Weekly: false, HasScore: true, IsPartial: false, OtherAccount: false }
                    && s.At < firstFix && s.At.LocalDateTime.Date == firstFix.LocalDateTime.Date && SameMausVersion(s, after))
                .MaxBy(s => s.At)
            : null;
    }

    /// <summary>
    /// Le même écart, laissé au choix dans un seul des deux audits, ou jugé d'après un autre choix : c'est un choix fait dans MAUS, ou la
    /// règle de MAUS, qui a changé, pas le PC. Le mode de gestion de l'alimentation est à part : lui passe de l'un à l'autre quand sa valeur
    /// change.
    /// </summary>
    private static bool ChangedInMaus(AuditSnapshot older, AuditSnapshot newer, SnapshotFinding then, SnapshotFinding now) =>
        (now.IsChoice != then.IsChoice && NeedsAction(now.IsChoice ? then.Status : now.Status) && now.Id != PowerPlanId)
        || FollowsAnotherChoice(older, newer, then, now);

    /// <summary>
    /// Le verdict de ce constat suit un choix fait dans MAUS (portable, profil de jeu), et ce choix n'est pas le même dans les deux audits :
    /// le même réglage a pu changer de verdict sans que le PC bouge. Un résumé écrit avant ces champs ne le dit pas.
    /// </summary>
    private static bool FollowsAnotherChoice(AuditSnapshot older, AuditSnapshot newer, SnapshotFinding then, SnapshotFinding now)
    {
        switch (now.Id)
        {
            case "M05.power-mode-ac" or "M05.power-mode-dc":
                // Pas encore choisi, MAUS attend la même chose que « performance sur secteur », sauf là où il ne conseillait rien (une simple information).
                static bool Default(string choice) => choice is nameof(LaptopPowerChoice.NotChosen) or nameof(LaptopPowerChoice.Performance);
                return older.LaptopChoice is { } before && newer.LaptopChoice is { } after && !string.Equals(before, after, StringComparison.Ordinal)
                    && !(Default(before) && Default(after) && then.Status != FindingStatus.Info && now.Status != FindingStatus.Info);
            case "M07.captures" or "M07.controller-button" or "M07.gamedvr-policy":
                return older.GameProfile is { } earlier && newer.GameProfile is { } later && earlier != later;
            default:
                return false;
        }
    }

    /// <summary>Le seul constat laissé au choix pour une valeur (« Utilisation normale » sur un fixe) et compté pour une autre.</summary>
    private const string PowerPlanId = "M05.power-plan";

    /// <summary>Le seul constat dont une meilleure lecture ne se dit pas « améliorée » : il ne connaît que ce que le journal garde encore.</summary>
    private const string DriverPolicyId = Modules.M17Devices.DevicesModule.DriverPolicyId;

    private static bool NeedsAction(FindingStatus status) => status is FindingStatus.Problem or FindingStatus.Warning or FindingStatus.Improvable;
}

/// <summary>Les derniers audits, dans le profil de l'utilisateur : rien n'est envoyé, et rien n'y sert à écrire dans Windows.</summary>
public sealed class AuditSnapshotStore(string path, Action<TimeSpan>? wait = null)
{
    private const int Keep = 12;

    private const int LongestText = 500;

    /// <summary>Constats lus au plus dans un résumé : bien plus que ce qu'un audit produit, un fichier retouché ne fige pas la page.</summary>
    private const int MostFindings = 2000;

    /// <summary>Mois plus anciens dont le dernier audit est gardé, en plus : de quoi comparer avec « il y a un mois », même après plusieurs audits le même jour.</summary>
    private const int KeepMonths = 12;

    /// <summary>Audits de la semaine gardés, en plus : ils ne doivent pas pousser dehors les audits à comparer. Treize : un trimestre, pour dater ce qui est apparu pendant une longue absence.</summary>
    public const int KeepWeekly = 13;

    private static readonly JsonSerializerOptions Options = new() { Converters = { new JsonStringEnumConverter() } };

    private readonly JsonHistoryFile<AuditSnapshot> _file = new(
        path,
        Options,
        Keep,
        s => s.At,
        _ => T("Les audits gardés ({0}) sont momentanément illisibles : ils ne sont pas réécrits, pour ne rien perdre.", path),
        wait,

        // JSON valide mais vidé de son contenu : traité comme un fichier illisible.
        list => !list.Exists(s => s?.Findings is null || s.Findings.Any(f => f?.Id is null || f.ModuleId is null || !Enum.IsDefined(f.Status))),

        // Les audits de la semaine sont comptés à part : ils ne poussent pas dehors les audits à comparer. Un audit de la semaine partiel
        // ne sert qu'à montrer ce que le dernier a trouvé : un seul est gardé, en plus des complets.
        all => ToCompare([.. all.Where(s => !s.Weekly)])
            .Concat(all.Where(s => s is { Weekly: true, IsPartial: false }).TakeLast(KeepWeekly))
            .Concat(all.Where(s => s is { Weekly: true, IsPartial: true }).TakeLast(1))
            .OrderBy(s => s.At),
        Clean);

    public static AuditSnapshotStore CreateDefault() =>
        new(Path.Combine(UserData.Folder, "audit-snapshots.json"));

    /// <summary>Date de la dernière écriture du fichier, pour ne le relire que s'il a changé ; <c>null</c> si elle ne se lit pas.</summary>
    public DateTime? WrittenAt()
    {
        try
        {
            return File.GetLastWriteTimeUtc(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Audits gardés, du plus ancien au plus récent ; vide si le fichier est absent ou illisible.</summary>
    public IReadOnlyList<AuditSnapshot> Load() => _file.Load();

    /// <exception cref="IOException">Fichier momentanément illisible (laissé intact) ou écriture impossible.</exception>
    /// <exception cref="UnauthorizedAccessException">Écriture refusée.</exception>
    public IReadOnlyList<AuditSnapshot> Add(AuditSnapshot snapshot) => _file.Add(snapshot);

    /// <summary>
    /// Une marque « voulu » posée ou retirée après cet audit : son résumé la suit (<see cref="AuditSnapshot.WithMarksOf"/>), sous le même
    /// verrou qu'un ajout. Aucun autre audit ne change : MAUS ne sait pas si la valeur marquée y était la même.
    /// </summary>
    /// <exception cref="IOException">Fichier illisible ou abîmé (laissé intact) ou écriture impossible.</exception>
    /// <exception cref="UnauthorizedAccessException">Écriture refusée.</exception>
    public IReadOnlyList<AuditSnapshot> KeepMarks(AuditSnapshot audit, IReadOnlyCollection<ModuleResult> results, IReadOnlyCollection<Acknowledgement> marks)
    {
        ArgumentNullException.ThrowIfNull(audit);
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(marks);
        return _file.Edit(kept => kept.At == audit.At && kept.Weekly == audit.Weekly && kept.WithMarksOf(results, marks) is var marked
            && !marked.Findings.SequenceEqual(kept.Findings) ? marked : kept);
    }

    /// <summary>Les derniers audits, et avant eux le dernier de chaque mois qu'ils ne couvrent pas ; <paramref name="audits"/> est trié.</summary>
    private static IEnumerable<AuditSnapshot> ToCompare(IReadOnlyList<AuditSnapshot> audits)
    {
        static (int Year, int Month) MonthOf(AuditSnapshot audit) => (audit.At.LocalDateTime.Year, audit.At.LocalDateTime.Month);
        var recent = audits.TakeLast(Keep).ToList();
        var covered = recent.Select(MonthOf).ToHashSet();
        return audits.SkipLast(Keep).Where(s => !covered.Contains(MonthOf(s))).GroupBy(MonthOf).Select(month => month.Last()).TakeLast(KeepMonths).Concat(recent);
    }

    /// <summary>
    /// Fichier modifiable par un programme du même compte. Un audit à une date impossible n'est pas montré : daté de 2090, il resterait
    /// « le dernier audit » pour toujours. Un score impossible n'est pas un score, et seul un audit de la semaine peut ne pas en avoir ;
    /// un titre vidé reprend l'identifiant du constat.
    /// </summary>
    private static AuditSnapshot? Clean(AuditSnapshot snapshot) => !StoredValues.IsPastDate(snapshot.At) || (!snapshot.Weekly && snapshot.Score is < 0 or > 100) ? null : InTodaysLanguage(snapshot with
    {
        Build = StoredValues.Text(snapshot.Build, LongestText),
        Score = snapshot.Score is >= 0 and <= 100 ? snapshot.Score : AuditSnapshot.NoScore,
        Findings = [.. snapshot.Findings.Take(MostFindings).Select(f => f with { Title = StoredValues.Text(f.Title ?? f.Id, LongestText), Item = f.Item is null ? null : StoredValues.Text(f.Item, LongestText), French = f.French is null ? null : StoredValues.Text(f.French, LongestText), WantedAt = f.WantedAt is { } wanted && StoredValues.IsPastDate(wanted) ? wanted : null })],
        MausVersion = snapshot.MausVersion is null ? null : StoredValues.Text(snapshot.MausVersion, LongestText),
        Tasks = CleanItems(snapshot.Tasks),
        Drivers = CleanItems(snapshot.Drivers),
        LaptopChoice = snapshot.LaptopChoice is null ? null : StoredValues.Text(snapshot.LaptopChoice, LongestText),
    });

    /// <summary>
    /// Titres d'un audit fait dans une autre langue, montrés dans celle d'aujourd'hui ; le fichier n'est pas récrit pour autant. Un titre
    /// que MAUS ne retrouve pas reste tel qu'il a été écrit.
    /// </summary>
    private static AuditSnapshot InTodaysLanguage(AuditSnapshot snapshot)
    {
        var written = snapshot.Language is { } code && Languages.Any(l => l.Code == code)
            ? code
            : KeptTitles.LanguageOf([.. snapshot.Findings.Where(f => !Follow.WhatChanged.IsStartupEntry(f.Id)).Select(f => f.Title)]);
        return written is null || written == Language ? snapshot : snapshot with
        {
            Language = Language,
            Findings =
            [
                .. snapshot.Findings.Select(f => !Follow.WhatChanged.IsStartupEntry(f.Id) && (f.French ?? KeptTitles.FrenchOf(f.Title, written)) is { } french
                    ? f with { Title = KeptTitles.Translate(french) }
                    : f),
            ],
        };
    }

    /// <summary>Une liste plus longue que ce que MAUS garde vaut « non lue », comme à l'écriture : tronquée, elle ferait croire à des disparitions.</summary>
    private static List<FollowedItem>? CleanItems(IReadOnlyList<FollowedItem>? items) =>
        items is { Count: > Follow.WhatChanged.MaxKept } ? null : items?.Where(i => !string.IsNullOrWhiteSpace(i?.Name))
            .Select(i => new FollowedItem(StoredValues.Text(i.Name, LongestText), i.Version is null ? null : StoredValues.Text(i.Version, LongestText)))
            .ToList();
}

/// <summary>Carte « Avant une mise à jour » : due quand Windows Update propose quelque chose en attente.</summary>
public static class UpdateReadiness
{
    public const string PendingId = "M03.pending-updates";
    public const string OptionalId = "M03.optional-updates";
    public const string CountMeasure = "count";

    public static bool IsDue(IEnumerable<Finding> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);
        return findings.Any(f =>
            (f.Id == PendingId && f.Status is FindingStatus.Improvable or FindingStatus.Warning or FindingStatus.Problem)
            || (f.Id == OptionalId && f.Measures?.GetValueOrDefault(CountMeasure) > 0));
    }
}

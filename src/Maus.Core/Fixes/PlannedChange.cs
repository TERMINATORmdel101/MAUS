namespace Maus.Core.Fixes;

/// <summary>Ce qu'il faut faire après la correction pour qu'elle prenne effet.</summary>
public enum ChangeEffect
{
    /// <summary>Effet immédiat.</summary>
    Immediate,

    /// <summary>Effet complet après redémarrage de l'Explorateur (ou fermeture de session).</summary>
    ExplorerRestart,

    /// <summary>Effet à la prochaine ouverture de session.</summary>
    SignOut,

    /// <summary>Effet au prochain redémarrage du PC.</summary>
    Restart,
}

/// <summary>Une écriture élémentaire : la valeur visée, ou <c>null</c> pour supprimer la valeur.</summary>
public sealed record SettingWrite(SettingKey Key, SettingValue? Value);

/// <summary>
/// Correction proposée par un module (étape Plan) : rien n'est écrit tant que l'utilisateur ne l'a pas cochée.
/// Toutes ses écritures réussissent ensemble, ou sont annulées ensemble.
/// </summary>
public sealed record PlannedChange
{
    /// <summary>Identifiant stable, en général celui du constat corrigé (par exemple « M06.taskview »).</summary>
    public required string Id { get; init; }

    public required string ModuleId { get; init; }

    /// <summary>Constat corrigé, s'il diffère de <see cref="Id"/> (un constat peut donner plusieurs corrections, par exemple une par service).</summary>
    public string? FindingId { get; init; }

    /// <summary>
    /// Corrections que celle-ci accompagne (leurs <see cref="Id"/>) : sans aucune d'elles, elle ne sert à rien et n'est pas appliquée
    /// (<see cref="FollowingChanges"/>). Vide pour une correction ordinaire.
    /// </summary>
    public IReadOnlyList<string> Follows { get; init; } = [];

    /// <summary>Libellé court de l'action (« Masquer le bouton Vue des tâches »).</summary>
    public required string Title { get; init; }

    /// <summary>Ce que fait la correction, en français clair.</summary>
    public required string Description { get; init; }

    /// <summary>Ce que l'utilisateur y gagne.</summary>
    public string? Gain { get; init; }

    /// <summary>Ce qu'il peut perdre ; <c>null</c> si aucun risque connu.</summary>
    public string? Risk { get; init; }

    /// <summary>Avertissement renforcé affiché avant de cocher la case (anti-triche, instantanés supprimés…).</summary>
    public string? Warning { get; init; }

    public ChangeEffect Effect { get; init; } = ChangeEffect.Immediate;

    /// <summary>
    /// Phrase à montrer après la correction quand aucune lecture ne peut dire si elle a eu l'effet voulu : relire la valeur écrite n'est
    /// alors pas une confirmation (<see cref="FixVerification"/>). <c>null</c> pour une correction ordinaire.
    /// </summary>
    public string? UnreadableEffect { get; init; }

    /// <summary>Case pré-cochée dans l'interface (valeur recommandée). L'utilisateur garde toujours le dernier mot.</summary>
    public bool Recommended { get; init; } = true;

    /// <summary>
    /// Répond à un réglage laissé au choix (<see cref="Finding.IsChoice"/>) : proposée, jamais cochée d'avance. Se pose par
    /// <see cref="AsChoice"/>.
    /// </summary>
    public bool IsChoice { get; init; }

    /// <summary>Réglage « Avancé » : jamais inclus dans un profil standard, demande une case dédiée.</summary>
    public bool Advanced { get; init; }

    public string? Category { get; init; }

    public required IReadOnlyList<SettingWrite> Writes { get; init; }

    /// <summary>
    /// Question à poser dans la fenêtre du moteur avant d'écrire, pour ce qu'une correction ordinaire ne touche pas (logiciel de
    /// sécurité lancé au démarrage) ; <c>null</c> pour une correction ordinaire.
    /// </summary>
    public string? EngineQuestion { get; init; }

    /// <summary>Cette correction, décochée, avec une phrase qui dit pourquoi elle est laissée au choix.</summary>
    /// <param name="note">Phrase à ajouter à la description ; <c>null</c> : celle des affaires de goût.</param>
    public PlannedChange AsChoice(string? note = null) => this with
    {
        Recommended = false,
        IsChoice = true,
        Description = Description + (note ?? Localization.Texts.T(" C'est une affaire de goût : à choisir seulement si vous le préférez.")),
    };

    /// <summary>Au moins une écriture vise le profil de l'utilisateur de la session.</summary>
    public bool IsUserScoped => Writes.Any(w => w.Key.IsUserScoped);

    /// <summary>
    /// La correction pose une stratégie de Windows (valeur écrite sous <c>…\Policies\…</c> ; retirer une stratégie ne compte pas) :
    /// Paramètres peut alors dire que le réglage est géré par une organisation et ne plus laisser changer l'interrupteur.
    /// Les réglages de l'UAC, rangés sous <c>CurrentVersion\Policies\System</c>, sont ceux de son curseur : les remettre par défaut ne
    /// pose pas une stratégie.
    /// </summary>
    public bool SetsPolicy => Writes.Any(w => w.Value is not null && w.Key.Kind == SettingKind.Registry
        && (w.Key.Path ?? string.Empty) is var path
        && path.Contains(@"\Policies\", StringComparison.OrdinalIgnoreCase)
        && !path.EndsWith(@"\CurrentVersion\Policies\System", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Ce qu'une stratégie posée change dans Paramètres. Windows affiche « Certains de ces paramètres sont gérés par votre
    /// organisation » dès qu'une stratégie est posée, PC personnel compris (Microsoft Q&amp;A, « Windows 11 says "Some of these
    /// settings are managed by your organization" even though my PC isn't connected to an organization », questions 6004558 et
    /// 4288372) ; une stratégie fixe le réglage, que l'interrupteur ne change plus (exemple documenté : Policy CSP
    /// System/AllowTelemetry, Microsoft Learn).
    /// </summary>
    public static string PolicyRisk => Localization.Texts.T("Cette correction impose le réglage par une « stratégie » de Windows. L'application Paramètres peut alors afficher « Certains de ces paramètres sont gérés par votre organisation », même sur un PC personnel, et ne plus laisser changer ce réglage. C'est normal ; pour revenir en arrière, utilisez « Annuler cette correction » dans l'Historique de MAUS.");

    /// <summary>Windows protège ce réglage : l'écriture peut échouer, et le moteur défait alors la correction entière.</summary>
    public static string ProtectedSettingRisk => Localization.Texts.T("Windows protège ce réglage et peut refuser le changement, même avec les droits administrateur. Dans ce cas, MAUS vous le dit et ce réglage reste comme il était.");

    /// <summary>Rappel de <see cref="PolicyRisk"/> dans la question posée avant d'appliquer, si une correction cochée pose une stratégie.</summary>
    public static string PolicyNotice => Localization.Texts.T("Certaines de ces corrections posent une stratégie de Windows : Paramètres peut ensuite afficher « Certains de ces paramètres sont gérés par votre organisation », même sur un PC personnel, et ne plus laisser changer ces réglages. Pour revenir en arrière, utilisez « Annuler cette correction » dans l'Historique de MAUS.");

    /// <summary>Le rappel à donner avant d'appliquer ces corrections : rien si aucune ne pose de stratégie, au singulier s'il n'y en a qu'une.</summary>
    public static string? PolicyNoticeFor(IReadOnlyCollection<PlannedChange> changes) =>
        !changes.Any(c => c.SetsPolicy) ? null : changes.Count == 1 ? PolicyRisk : PolicyNotice;

    /// <summary>Le risque d'une correction, complété par <see cref="PolicyRisk"/> si elle pose une stratégie.</summary>
    public static string? WithPolicyRisk(string? risk, bool setsPolicy) =>
        !setsPolicy ? risk : risk is null ? PolicyRisk : risk + " " + PolicyRisk;

    /// <summary>
    /// Le risque propre à cette correction, sans <see cref="PolicyRisk"/> : une liste qui donne déjà <see cref="PolicyNotice"/> ne le
    /// répète pas à chaque ligne. Rappel non reconnu (langue changée depuis le plan) : le risque reste entier, rien n'est perdu.
    /// </summary>
    public string? RiskWithoutPolicy() =>
        Risk is null || !Risk.EndsWith(PolicyRisk, StringComparison.Ordinal) ? Risk
            : Risk[..^PolicyRisk.Length].TrimEnd() is { Length: > 0 } own ? own : null;
}

using static Maus.Core.Localization.Texts;

namespace Maus.Core;

/// <summary>
/// Morceau d'identifiant de constat (Modules 11, 17 et 18). Les identifiants sont enregistrés par les constats « voulus » : ce calcul
/// ne doit pas changer. Le Module 12 garde le sien, qui réunit les tirets et donne donc d'autres identifiants.
/// </summary>
internal static class FindingSlug
{
    public static string Of(string value, int maxLength = int.MaxValue)
    {
        var chars = value.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray();
        var slug = new string(chars).Trim('-');
        return slug.Length > maxLength ? slug[..maxLength] : slug.Length == 0 ? "x" : slug;
    }
}

/// <summary>Un objet suivi d'un audit à l'autre : un nom et une version, jamais un chemin ni une commande.</summary>
public sealed record FollowedItem(string Name, string? Version = null);

/// <summary>Écart à partir duquel une valeur qui bouge toute seule n'est plus celle que l'utilisateur a marquée « voulu ».</summary>
public enum WantedGap
{
    /// <summary>Aucun écart admis : dès que la valeur monte.</summary>
    AnyIncrease,

    /// <summary>La valeur est tombée à la moitié ou moins (place libre, signal Wi-Fi).</summary>
    Halved,

    /// <summary>La valeur a au moins doublé (nombre d'alertes).</summary>
    Doubled,

    /// <summary>La valeur a perdu un point ou plus (note sur 10).</summary>
    OnePointLess,

    /// <summary>La valeur a pris dix points ou plus (pourcentage d'usure).</summary>
    TenPointsMore,
}

/// <summary>
/// Situation d'un constat dont le texte « Constaté » contient un chiffre qui bouge tout seul (espace libre, âge, heures d'un disque) :
/// une marque « voulu » la garde et la compare à la place du texte. Ne dépend jamais de la langue. Comme le texte « Constaté », elle est
/// enregistrée chez les utilisateurs : la calculer autrement fait sauter leurs marques.
/// </summary>
/// <param name="Key">Ce qui doit rester identique (alertes d'un disque, version du BIOS…), nombres qui ne font que s'aggraver compris.</param>
/// <param name="Value">Valeur mesurée. La marque garde celle du jour où elle est posée : l'écart se compte depuis elle, jamais par tranches fixes.</param>
/// <param name="Gap">Écart qui fait tomber la marque : décidé par le constat à chaque audit, jamais enregistré avec la marque.</param>
public sealed record WantedState(
    string Key,
    double Value = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] WantedGap Gap = WantedGap.AnyIncrease)
{
    /// <summary>La valeur de ce constat n'est pas nettement pire que <paramref name="marked"/>, celle du jour de la marque.</summary>
    public bool HoldsSince(double marked) => Gap switch
    {
        WantedGap.Halved => Value >= marked || Value > marked / 2,
        WantedGap.Doubled => Value <= marked || Value < marked * 2,
        WantedGap.OnePointLess => Value > marked - 1,
        WantedGap.TenPointsMore => Value < marked + 10,
        _ => Value <= marked,
    };
}

/// <summary>Un constat produit par un module : ce qui a été vu, ce qui est attendu, et pourquoi cela compte.</summary>
public sealed record Finding
{
    /// <summary>Identifiant stable, préfixé par le module (par exemple « M05.fast-startup »).</summary>
    public required string Id { get; init; }

    /// <summary>Libellé court affiché à l'utilisateur.</summary>
    public required string Title { get; init; }

    public required FindingStatus Status { get; init; }

    public Severity Severity { get; init; } = Severity.Info;

    /// <summary>Valeur constatée, en clair (par exemple « 60 Hz » ou « absente »).</summary>
    public string? Current { get; init; }

    /// <summary>
    /// Ce que les versions précédentes de MAUS écrivaient dans <see cref="Current"/> pour cette même situation, quand le texte a changé :
    /// une marque « voulu » posée alors vaut toujours. Jamais affiché ni exporté.
    /// </summary>
    public string? FormerCurrent { get; init; }

    /// <summary>
    /// Situation à garder avec une marque « voulu », quand <see cref="Current"/> contient un chiffre qui bouge tout seul, ou dit en clair une
    /// valeur lue. Jamais affichée ni exportée.
    /// </summary>
    public WantedState? State { get; init; }

    /// <summary>
    /// <see cref="Current"/> sans la marque ni le modèle du matériel (« SSD NVMe »), pour la configuration du résumé « Demander de l'aide » ;
    /// <c>null</c> : <see cref="Current"/> convient. Jamais exporté.
    /// </summary>
    public string? ShortCurrent { get; init; }

    /// <summary>Valeur attendue ou recommandée.</summary>
    public string? Expected { get; init; }

    /// <summary>Explication en langage simple : ce que fait ce réglage et pourquoi il compte.</summary>
    public required string Explanation
    {
        get;
        init
        {
            field = value;
            AsksForRights = false;
        }
    }

    /// <summary>
    /// <see cref="Explanation"/> est la phrase commune de <see cref="AdminRequired"/>, qui demande les droits administrateur : une autre
    /// explication retire cette marque. Sert à <see cref="ReadWithRights"/> seulement.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool AsksForRights { get; private init; }

    /// <summary>
    /// La raison en une phrase, pour l'accueil simple, quand l'explication commence par des faits techniques (commande d'un programme) ;
    /// <c>null</c> : la première phrase de l'explication suffit.
    /// </summary>
    public string? Reason { get; init; }

    /// <summary>
    /// Ce contrôle a vu une cause qu'aucun autre contrôle du même sujet ne signale (<see cref="Reporting.HealthScore.PerSubject{T}"/>) :
    /// il garde sa ligne partout, même quand une autre ligne du sujet se corrige.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool HasOwnCause { get; init; }

    /// <summary>
    /// L'explication cite un texte lu sur le PC (commande d'un programme, nom d'un appareil) : elle s'affiche à l'identique.
    /// </summary>
    public bool ExplanationHasPcData { get; init; }

    /// <summary>Conseil ou prochaine étape, y compris un renvoi vers un autre module.</summary>
    public string? Advice { get; init; }

    /// <summary>Encadré d'avertissement à lire avant d'agir, indépendant de l'état du constat : il ne change ni le score ni le verdict.</summary>
    public string? Callout { get; init; }

    /// <summary>Note factuelle sur un choix laissé à l'utilisateur : une information, jamais une correction ni un conseil de MAUS.</summary>
    public string? SideNote { get; init; }

    /// <summary>
    /// Valeur affichée à l'écran seulement (par exemple l'identifiant d'une clé) : elle voyage du moteur à l'interface, mais aucun
    /// rapport, export ni copie ne la reprend (<see cref="Reporting.AuditReport.ToJson"/> la retire).
    /// </summary>
    public string? ScreenOnlyNote { get; init; }

    /// <summary>Regroupement facultatif dans l'interface (par exemple « Defender » ou « Windows Update »).</summary>
    public string? Category { get; init; }

    /// <summary>
    /// Page des Paramètres de Windows où l'utilisateur agit lui-même (adresse « ms-settings: » documentée par Microsoft,
    /// « Launch Windows Settings ») : l'interface propose un bouton qui l'ouvre, sans rien modifier.
    /// </summary>
    public string? SettingsPage { get; init; }

    /// <summary>Vrai si une correction réversible est proposée.</summary>
    public bool Fixable { get; init; }

    /// <summary>
    /// Réglage laissé au choix (affaire de goût ou d'usage) qui diffère de ce que MAUS sait faire : une simple information, jamais comptée
    /// ni dans le score ni sur l'accueil. Sa correction reste proposée, jamais cochée d'avance (<see cref="Fixes.PlannedChange.IsChoice"/>).
    /// Reste vrai sous une marque « voulu ». Se pose par <see cref="AsChoice"/>.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsChoice { get; init; }

    /// <summary>
    /// La valeur n'est pas celle que MAUS sait poser, et la personne ne l'a pas marquée « voulu » : l'étape Plan propose sa correction, que
    /// le constat soit un défaut ou un choix. Un constat gris n'a rien lu : jamais.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsDeviation => AcknowledgedFrom is null
        && ((IsChoice && Status == FindingStatus.Info) || Status is FindingStatus.Improvable or FindingStatus.Warning or FindingStatus.Problem);

    /// <summary>
    /// Ce contrôle lit le profil de l'utilisateur : quand le moteur tourne sous un autre compte, il a lu le profil de ce compte-là, et le
    /// constat est mis à part (<see cref="Fixes.FixEngine.SetAsideProfileOfAnotherAccount"/>), même sans correction. Sert dans le moteur seulement.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ReadInProfile { get; init; }

    /// <summary>
    /// Avec <see cref="ReadInProfile"/> : le même constat, limité à ce qui vaut pour tout le PC, à montrer à la place ; <c>null</c> s'il ne
    /// reste rien à dire sans le profil. Sert dans le moteur seulement.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Finding? WithoutProfile { get; init; }

    /// <summary>Ce constat ne porte que sur ce qui vaut pour tout le PC : ce qu'il lit dans un profil a été mis à part.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ProfileSetAside { get; init; }

    /// <summary>Verdict d'origine d'un constat marqué « voulu » par l'utilisateur (affiché alors comme une information).</summary>
    public FindingStatus? AcknowledgedFrom { get; init; }

    /// <summary>Valeurs chiffrées gardées pour les courbes et les comparaisons (usure, température, nombre…), indépendantes de la langue.</summary>
    public IReadOnlyDictionary<string, double>? Measures { get; init; }

    /// <summary>Entrée de démarrage : activée ou désactivée, gardée dans le résumé de l'audit ; <c>null</c> pour tout autre constat.</summary>
    public bool? Enabled { get; init; }

    /// <summary>
    /// Tâches ou pilotes relevés par ce contrôle, gardés dans le résumé de l'audit pour les comparer au suivant ; <c>null</c> si la liste
    /// n'a pas pu être lue. Jamais exportés (<see cref="Reporting.AuditReport.ToJson"/> les retire).
    /// </summary>
    public IReadOnlyList<FollowedItem>? Followed { get; init; }

    /// <summary>
    /// Ce qui a été mesuré ou contrôlé, tel que le matériel se nomme (modèle du disque, nom de l'écran ou de la carte graphique) : deux
    /// disques ne se mélangent pas dans une même courbe, et quand l'identifiant ne dit que la place d'un appareil, deux audits ne
    /// comparent pas deux appareils différents (<see cref="Reporting.AuditComparison"/>).
    /// </summary>
    public string? MeasuredItem { get; init; }

    /// <summary>
    /// Nom à écrire quand <see cref="MeasuredItem"/> ne suffit pas à dire de quel appareil on parle (deux disques du même modèle, disque
    /// sans nom) ; <c>null</c> : il suffit. Déjà dans le titre du constat : jamais exporté à part.
    /// </summary>
    public string? MeasuredLabel { get; init; }

    /// <summary>
    /// Cet écart, laissé au choix de la personne (<see cref="IsChoice"/>). Ce qui a été constaté ne change pas : une marque « voulu » posée
    /// quand MAUS le comptait comme une optimisation vaut toujours.
    /// </summary>
    /// <param name="advice">Conseil propre à ce choix ; <c>null</c> : la phrase commune aux affaires de goût.</param>
    public Finding AsChoice(string? advice = null) => this with
    {
        Status = FindingStatus.Info,
        Severity = Severity.Info,
        IsChoice = true,
        Expected = T("au choix de l'utilisateur"),
        Advice = advice ?? TasteAdvice,
    };

    /// <summary>Conseil d'un réglage de goût : rien n'est à corriger.</summary>
    public static string TasteAdvice => T("C'est une affaire de goût, pas un défaut : rien à faire si cela vous convient.");

    public static Finding Unknown(string id, string title, string reason, string? category = null) => new()
    {
        Id = id,
        Title = title,
        Status = FindingStatus.Unknown,
        Explanation = reason,
        Category = category,
    };

    /// <summary>
    /// Un contrôle qui échoue ne fait jamais échouer son module : droits manquants, source absente ou lecture impossible donnent
    /// un constat « indéterminé », jamais un faux problème.
    /// </summary>
    public static Finding Guard(string id, string title, string? category, Func<Finding> check)
    {
        ArgumentNullException.ThrowIfNull(check);
        try
        {
            return check();
        }
        catch (Exception ex) when (ex is Platform.MausAccessDeniedException or UnauthorizedAccessException)
        {
            return AdminRequired(id, title, category);
        }
        catch (Exception ex) when (ex is Platform.DataSourceUnavailableException or System.Management.ManagementException or System.Runtime.InteropServices.COMException)
        {
            return Unknown(id, title, Localization.Texts.T("Information indisponible sur ce PC."), category);
        }
        catch (IOException ex)
        {
            return Unknown(id, title, Localization.Texts.T("Lecture impossible : {0}", ex.Message), category);
        }
    }

    public static Finding AdminRequired(string id, string title, string? category = null) =>
        Unknown(id, title, T("Lecture impossible sans droits administrateur. Relancez MAUS en tant qu'administrateur."), category) with { AsksForRights = true };

    /// <summary>Ce constat, lu avec les droits administrateur : un refus de Windows est dit tel quel, sans demander des droits déjà donnés.</summary>
    internal Finding ReadWithRights() =>
        AsksForRights ? this with { Explanation = T("Windows a refusé cette lecture, même avec les droits administrateur.") } : this;
}

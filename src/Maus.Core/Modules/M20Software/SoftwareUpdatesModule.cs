using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M20Software;

/// <summary>
/// Module 20 — Mises à jour des logiciels : la liste de <c>winget upgrade</c> (catalogue communautaire de Microsoft),
/// en lecture seule et toujours sans droits administrateur. La mise à jour se fait à la demande, logiciel par logiciel,
/// dans une fenêtre visible.
/// </summary>
public sealed class SoftwareUpdatesModule : IAuditModule
{
    internal static readonly TimeSpan ListTimeout = TimeSpan.FromSeconds(90);

    /// <summary>
    /// Logiciels qui ouvrent des pages ou des fichiers venus d'Internet : navigateurs, lecteurs PDF, compression, lecteurs
    /// multimédia, messageries, Java. Leurs failles sont les plus exploitées : leurs mises à jour passent en orange.
    /// Débuts d'identifiants winget, chacun relu le 22/12/2026 dans https://github.com/microsoft/winget-pkgs/tree/master/manifests
    /// (dossier de l'éditeur, puis du logiciel).
    /// </summary>
    internal static readonly string[] ExposedPrefixes =
    [
        "Mozilla.Firefox", "Google.Chrome", "Microsoft.Edge", "Brave.Brave", "Opera.", "Vivaldi.Vivaldi", "TorProject.",
        "Adobe.Acrobat", "Foxit.", "SumatraPDF.",
        "7zip.", "RARLab.WinRAR", "M2Team.NanaZip", "Giorgiotani.Peazip",
        "VideoLAN.VLC", "Daum.PotPlayer", "Mozilla.Thunderbird", "Microsoft.Teams", "Zoom.Zoom", "Discord.Discord", "Telegram.", "OpenWhisperSystems.Signal",
        "Oracle.JavaRuntimeEnvironment", "Oracle.JDK", "EclipseAdoptium.", "Notepad++.Notepad++", "Microsoft.Office", "TheDocumentFoundation.LibreOffice",
    ];

    /// <summary>Débuts d'identifiants que la 0.8.8.1 ne mettait pas en tête de liste : ils ne servent qu'à redonner son texte (<see cref="Finding.FormerCurrent"/>).</summary>
    private static readonly string[] ExposedSince089 = ["M2Team.NanaZip", "Giorgiotani.Peazip", "Daum.PotPlayer", "Mozilla.Thunderbird"];

    private readonly string _programFiles;

    public SoftwareUpdatesModule()
        : this(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles))
    {
    }

    /// <summary>Dossier Program Files injecté pour les tests (emplacement protégé de winget).</summary>
    internal SoftwareUpdatesModule(string programFiles)
    {
        _programFiles = programFiles;
    }

    private static string Category => T("Logiciels");

    public string Id => "M20";

    public string Title => T("Mises à jour des logiciels");

    public int Order => 200;

    /// <summary>winget met d'abord à jour son catalogue : compter une minute sur une connexion lente.</summary>
    public TimeSpan Timeout => TimeSpan.FromSeconds(120);

    public async Task<IReadOnlyList<Finding>> DetectAsync(AuditContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        const string id = "M20.software-updates";
        var title = T("Logiciels à mettre à jour");

        // winget interroge ses sources sur Internet : jamais sans un clic de l'utilisateur.
        if (context.Offline)
        {
            return [Finding.Unknown(id, title, T("Pas de réseau pendant l'audit de la semaine : la liste des logiciels à mettre à jour se lit quand vous lancez l'audit vous-même."), Category)];
        }

        // winget est un outil propre au compte de l'utilisateur : jamais lancé avec les droits administrateur (0.8.6). Quand
        // c'est le moteur qui fait l'audit, la fenêtre lit elle-même la liste, sans droits, et remplace ce constat
        // (OnDemandMausEngine) ; une fenêtre lancée en administrateur n'a pas d'autre processus pour le faire.
        if (context.IsElevated)
        {
            return [Finding.Unknown(id, title, T("Cet audit a les droits administrateur, et winget, outil propre à votre compte, n'est jamais lancé avec ces droits. "
                + "Pour voir les logiciels à mettre à jour, ouvrez MAUS normalement (sans « Exécuter en tant qu'administrateur »), puis lancez l'audit."), Category)];
        }

        string? winget;
        try
        {
            winget = Winget.Locate(context.Packages, context.Files, _programFiles);
        }
        catch (MausAccessDeniedException)
        {
            return [Finding.AdminRequired(id, title, Category)];
        }
        catch (DataSourceUnavailableException ex)
        {
            return [Finding.Unknown(id, title, T("Liste des mises à jour illisible : {0}", ex.Message), Category)];
        }

        if (winget is null)
        {
            return [Finding.Unknown(id, title, T("winget (Programme d'installation d'application de Microsoft) est absent : "
                + "réinstallez-le depuis le Microsoft Store pour que MAUS puisse lister les mises à jour des logiciels (voir aussi le Module 1)."), Category)];
        }

        IReadOnlyList<SoftwareUpdate> updates;
        try
        {
            updates = await Winget.ListUpgradesAsync(context.Commands, winget, ListTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is DataSourceUnavailableException or InvalidOperationException)
        {
            return [Finding.Unknown(id, title, T("Liste des mises à jour illisible : {0}", ex.Message), Category)];
        }

        return [Describe(id, title, updates)];
    }

    public static bool IsExposed(SoftwareUpdate update) =>
        ExposedPrefixes.Any(prefix => update.Id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    private static Finding Describe(string id, string title, IReadOnlyList<SoftwareUpdate> updates)
    {
        var exposed = updates.Where(IsExposed).ToList();
        var severity = exposed.Count > 0 ? Severity.Medium : Severity.Low;
        string Listed(IReadOnlyList<SoftwareUpdate> first) => string.Join(", ", first.Concat(updates.Except(first)).Take(10)
            .Select(u => T("{0} ({1} → {2})", u.Name, u.Version, u.Available))) + (updates.Count > 10 ? "…" : string.Empty);
        var formerlyExposed = exposed.Where(u => !ExposedSince089.Any(prefix => u.Id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))).ToList();

        // winget garde à part les logiciels qu'il ne met à jour que s'ils sont nommés (Winget.Parse ne les lit pas) : la phrase ne
        // parle donc que de sa liste normale.
        var current = updates.Count == 0
            ? T("winget ne propose aucune mise à jour dans sa liste normale")
            : T("{0} : {1}", Plural(updates.Count, T("{0} logiciel"), T("{0} logiciels")), Listed(exposed));
        return new Finding
        {
            Id = id,
            Title = title,
            Category = Category,
            Status = updates.Count == 0 ? FindingStatus.Ok : FindingStatusExtensions.ForDeviation(severity),
            Severity = severity,
            Current = current,

            // Le compte s'écrivait « logiciel(s) », et quatre logiciels n'étaient pas encore mis en tête : une marque « voulu » posée sur ce texte tient toujours.
            FormerCurrent = updates.Count == 0 ? null : T("{0} logiciel(s) : {1}", updates.Count, Listed(formerlyExposed)),
            Expected = T("à jour"),
            Explanation = T("Les mises à jour des logiciels corrigent surtout des failles de sécurité et des bugs ; elles ne rendent pas le PC "
                + "plus rapide. Les plus importantes concernent ce qui ouvre des pages ou des fichiers venus d'Internet : navigateurs, "
                + "lecteurs PDF, logiciels de compression, lecteurs vidéo, messageries. Liste fournie par winget, l'outil de Microsoft : "
                + "les applications du Microsoft Store se mettent à jour par le Store."),
            Advice = updates.Count == 0
                ? null
                : (exposed.Count > 0
                    ? T("À faire en priorité : {0}. ", string.Join(", ", exposed.Select(u => u.Name)))
                    : string.Empty)
                  + T("Page Corrections de MAUS, dans « Autres outils et réglages », « Mettre à jour les logiciels » : vous choisissez lesquels, et winget, l'outil d'installation de Microsoft, les met à jour dans une "
                    + "fenêtre visible. Fermez d'abord les logiciels concernés. Certains (navigateurs, Steam, Discord) se mettent aussi à jour tout seuls.")
                  + Fixes.AdviceTexts.FromSimpleHome,
        };
    }
}

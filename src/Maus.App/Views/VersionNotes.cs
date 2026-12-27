using static Maus.Core.Localization.Texts;

namespace Maus.App.Views;

/// <summary>Les nouveautés d'une version, en quelques lignes.</summary>
/// <param name="ShowVersion">La carte parle de plusieurs versions : chacune sous son numéro.</param>
public sealed record VersionNews(string Version, IReadOnlyList<string> Lines, bool ShowVersion = false)
{
    public override string ToString() => Version;
}

/// <summary>« Quoi de neuf » (demande du porteur, 27/10/2026) : les nouveautés d'une version, pour la carte de l'accueil.</summary>
public static class VersionNotes
{
    /// <summary>Versions montrées ensemble, et lignes de chacune : la carte ne doit pas repousser « Tester mon PC » hors de l'écran.</summary>
    private const int MaximumVersions = 3;

    private const int MaximumLines = 3;

    /// <summary>
    /// Phrase prête, déjà traduite, pour une version qui ne met à jour que les listes livrées avec MAUS et .NET : il suffit d'écrire
    /// <c>new("X.Y.Z", [Upkeep]),</c> en tête de <see cref="All"/>, sans aucune traduction à faire.
    /// </summary>
    public static string Upkeep => T("Petite version d'entretien : la liste des pilotes graphiques et les composants de .NET sont à jour. Rien d'autre ne change.");

    /// <summary>Nouveautés de cette version ; vide si rien n'est prévu pour elle.</summary>
    public static IReadOnlyList<string> For(string version) => All.FirstOrDefault(v => v.Version == version)?.Lines ?? [];

    /// <summary>
    /// Les nouveautés à montrer après une mise à jour : celles des versions plus récentes que <paramref name="lastSeen"/>, la plus récente
    /// d'abord. Dernière version vue inconnue, ou retour à une version plus ancienne : celles de <paramref name="current"/> seulement.
    /// </summary>
    public static IReadOnlyList<VersionNews> Since(string? lastSeen, string current)
    {
        if (!Version.TryParse(current, out var now) || !Version.TryParse(lastSeen, out var seen) || seen >= now)
        {
            seen = null;
        }

        var news = All
            .Where(v => v.Version == current || (seen is not null && Version.Parse(v.Version) is var version && version > seen && version < now))
            .Take(MaximumVersions)
            .ToList();
        return [.. news.Select(v => v with { Lines = [.. v.Lines.Take(MaximumLines)], ShowVersion = news.Count > 1 })];
    }

    /// <summary>De la version la plus récente à la plus ancienne ; dans chacune, le plus important d'abord : la carte n'en montre que le début.</summary>
    public static IReadOnlyList<VersionNews> All =>
    [
        new("1.0.2",
        [
            T("La fiche de la carte graphique a un guide pour la régler avec MSI Afterburner, pas à pas : Atelier, « Mon PC », « Fiche du PC ». Une partie sur le BIOS de la carte reste cachée derrière un avertissement. MAUS explique, il ne règle rien lui-même."),
        ]),
        new("1.0.1",
        [
            T("La fiche Mémoire est de nouveau visible par tous : Atelier, « Mon PC », « Mémoire ». Un seul tableau montre les horloges, les tensions et tous les timings réels, avec le détail de chaque barrette en dessous. Pour tout lire, il faut les droits administrateur et le pilote libre PawnIO, que MAUS propose d'installer."),
        ]),
        new("1.0.0",
        [
            T("La première version bêta de MAUS : le programme est écrit et relu, mais il a été essayé en vrai sur très peu de PC. Sauvegardez vos données avant de corriger quoi que ce soit."),
            T("L'accueil dit combien de points sont à voir, combien MAUS peut en réparer et ce que chaque réparation apporte. Les affaires de goût, comme les animations, ne comptent plus comme des défauts : votre score peut monter sans que votre PC ait changé."),
            T("Un PC lent, un plantage, un disque plein ? Le nouveau bouton « Un souci précis ? » part de ce que vous constatez et ouvre le bon outil. Après un écran bleu ou un arrêt brutal, MAUS vous le dit quand vous le rouvrez, avec la première chose à faire."),
        ]),
        new("0.9.1",
        [
            T("Petite version de correction. Sur certains PC, MAUS faisait son test mais n'appliquait aucune correction : à cause d'un droit sans danger sur le disque C:, il refusait d'y garder ses fichiers. Réparer, optimiser et annuler marchent de nouveau sur ces PC."),
            T("Quand MAUS doit vraiment refuser, parce qu'un autre compte peut déplacer un dossier de Windows ou en changer les droits, le message nomme maintenant ce compte."),
        ]),
        new("0.9.0",
        [
            T("Trois nouvelles scènes à regarder en plein écran dans le benchmark : la Terre vue de l'orbite, une aube en montagne et une ville sous la pluie. Page Benchmark, bouton « Voir les nouvelles scènes » : environ cinq minutes, sans score. Les tests notés et leurs scores ne changent pas."),
            T("Disque dur ou SSD SATA : avec les droits administrateur, MAUS lit maintenant ses erreurs, sa température et ses heures d'utilisation. Une seule erreur de lecture que le disque n'a pas pu corriger suffit pour vous conseiller de sauvegarder vos données (pas encore essayé sur un vrai disque de ce type)."),
            T("Le benchmark démarre plus vite et dit pourquoi il s'est arrêté : PC mis en veille, mémoire pleine, pilote graphique manquant ou images abîmées. Les tests déjà finis sont gardés."),
        ]),
        new("0.8.9",
        [
            T("La version corrigée : plusieurs centaines de corrections. Après une réparation, l'accueil nomme ce qui n'a pas marché, avec la raison, et dit s'il faut redémarrer le PC. « Voir ce qu'il reste » montre la suite sans refaire le test."),
            T("« Votre PC va bien » ne s'affiche plus que si tout a été vérifié. Un disque qui annonce sa panne est montré en rouge, avec le conseil de sauvegarder d'abord vos données importantes."),
            T("Annuler est plus simple : dans la page Historique, « Voir mes corrections » ouvre la liste. Si vous fermez MAUS pendant des corrections, celle qui est commencée est finie et les suivantes ne sont pas faites."),
            T("« C'est voulu » : vos marques posées avant la 0.8.8.1 sont de nouveau reconnues, et une marque tient quand un chiffre bouge un peu. Quelques-unes peuvent être à poser une dernière fois."),
            T("Le score compte autrement : un disque défaillant pèse plus lourd et le manque de place n'est compté qu'une fois. Les scores d'avant ne se comparent pas aux nouveaux."),
            T("Des conseils plus simples : ils disent où aller dans Windows, avec moins de noms techniques. Avant un changement de Secure Boot ou de Resizable BAR dans le BIOS, MAUS rappelle de noter votre clé de récupération BitLocker."),
            T("Tests de l'Atelier plus honnêtes : pas de coche verte quand un test n'a pas pu tout vérifier, et les erreurs matérielles que Windows note pendant un test sont signalées."),
        ]),
        new("0.8.8.1",
        [
            T("Petite version de correction : les constats portent maintenant un nom neutre (« Identifiant de publicité » au lieu de « Identifiant de publicité désactivé », qui pouvait se lire à l'envers), et sur l'accueil chaque ligne de « À réparer » et « À optimiser » dit ce que MAUS va faire, ou l'état constaté et l'état attendu. MAUS propose bien de couper la publicité personnalisée, pas de l'activer."),
        ]),
        new("0.8.8",
        [
            T("Nouvel accueil simple : un grand bouton « Tester mon PC », qui ne change aucun réglage, puis « À réparer » et « À optimiser » avec un bouton chacun. Rien n'est modifié sans votre accord, et « Plus d'outils » rouvre tout le reste."),
            T("Mon PC en dit plus : type de barrette, rangs et vitesses de la mémoire, version du BIOS et limite de puissance de la carte graphique, avec d'où vient chaque valeur."),
            T("En mode technicien : les puces des barrettes, les profils XMP / EXPO, et les limites de puissance d'une carte NVIDIA comparées à la référence publiée par NVIDIA, avec un guide prudent."),
            T("Les outils de passionnés (fiche Mémoire, test cœur par cœur, Curve Optimizer, charge combinée, tous les capteurs) sont rangés dans le mode technicien, à cocher dans les Paramètres."),
            T("MAUS a 3 mois le 24 décembre : jusqu'au 31 janvier, une carte de l'accueil dit merci et fait le bilan de ce PC, calculé sur place, sans rien envoyer."),
            T("Nouveau bouton « Créer une image à partager » (Mon PC et Benchmark) : votre PC et votre dernier score en une image, sans rien de privé, à enregistrer ou à copier ; MAUS n'envoie rien."),
            T("MAUS parle aussi allemand et portugais du Brésil : des traductions nouvelles, faites avec Claude. Une erreur ? Signalez-la sur la page GitHub du projet."),
            T("Petites retouches : une note du carnet peut être datée d'un jour passé, le bilan après montage dit pourquoi une ligne n'a pas été lue, et une trentaine de constats disent plus exactement ce que MAUS a lu."),
        ]),
        new("0.8.7.3",
        [
            T("Petite version d'entretien : le rapport texte de la ligne de commande masque maintenant le compte et le nom du PC, comme les autres rapports."),
        ]),
        new("0.8.7.2",
        [
            T("« La barre des tâches ne répond plus » dans « Que se passe-t-il ? » : MAUS redémarre l'Explorateur après confirmation, sans demander les droits administrateur."),
            T("Carnet de santé (page Suivi) : vos propres notes datées, comme « dépoussiéré » ou « pâte thermique changée », marquées « noté par vous » et gardées sur ce PC."),
            T("Nouvelle carte « Bilan après montage » (page Suivi) : écran resté à 60 Hz, mémoire sans profil XMP ou EXPO et autres réglages déjà relevés par l'audit, réunis en un seul endroit."),
        ]),
        new("0.8.7.1",
        [
            T("Test de la clé USB plus honnête : une clé contrefaite peut écrire par-dessus les fichiers déjà présents, MAUS le dit et demande une clé vide ou sauvegardée."),
            T("Le numéro de série d'un appareil USB et l'adresse d'un appareil Bluetooth ne sortent plus dans les rapports ni dans « Demander de l'aide »."),
            T("MAUS n'affirme plus ce qu'il n'a pas pu lire : Secure Boot, pilote graphique, réveils du PC, Windows Famille, PC géré, disques."),
            T("Corrections plus justes : compte d'un autre administrateur, tâche planifiée d'un programme ouvert, stratégies de Windows, et changement de langue sûr pendant une opération."),
        ]),
        new("0.8.7",
        [
            T("Accueil plus simple : une seule façon d'entrer dans les outils, la liste « Que se passe-t-il ? », et moins de boutons en double."),
            T("« Internet rame » et « Le son craque » ouvrent maintenant la bonne tuile de la page Tests."),
            T("Catalogues revérifiés le 24/11/2026 : derniers pilotes NVIDIA, AMD et Intel, et Windows 11 version 26H2 avec ses dates de fin de maintenance."),
        ]),
        new("0.8.6",
        [
            T("Nouvelle page Suivi (Ctrl+7) : ce que Windows a défait, ce qui a changé entre deux audits, carnet de santé, plantages des 30 derniers jours, avant et après une séance, dossier du PC à imprimer."),
            T("L'audit marche aussi sans autorisation administrateur, et le dernier audit est retrouvé à l'ouverture."),
            T("Sur l'accueil simple, « Que se passe-t-il ? » part de ce que vous constatez et ouvre le bon outil."),
            T("Un seul écran au premier lancement, et des Paramètres en trois onglets où chaque option dit à quoi elle sert."),
            T("Constats plus clairs : « Pourquoi ça compte » d'abord, des filtres, et des messages d'erreur qui disent quoi faire."),
            T("BitLocker : le constat dit si le disque est chiffré, en entier ou en partie, et un encadré dit quoi faire avant une mise à jour du BIOS. MAUS ne lit jamais la clé et ne suspend rien lui-même."),
            T("Mises à jour : laquelle échoue, combien de fois et avec quel code, si Microsoft retient une nouvelle version de Windows, et ce que Microsoft dit des mises à jour et pilotes facultatifs."),
            T("« Mon PC a planté » distingue écran bleu, bouton, arrêt non expliqué, mise à jour et arrêt demandé ; « Pourquoi mon PC est lent ? » donne le dernier vrai redémarrage."),
            T("Batterie : sur un clic, la capacité passée, depuis le début réel des données de Windows (pas encore essayé sur un vrai portable)."),
            T("Des phrases qui affirmaient plus que ce que Windows permet de savoir sont corrigées, et davantage d'erreurs matérielles sont comptées."),
            T("Sécurité renforcée : MAUS refuse de modifier tout réglage de Windows qui n'est pas dans sa liste, et l'audit de la semaine tourne sans droits administrateur ni réseau."),
        ]),
        new("0.8.5",
        [
            T("Le code de MAUS a été relu en entier, et le moteur administrateur est plus strict (actions sur le pilote graphique confirmées par lui, annulation forcée refusée)."),
            T("La fenêtre ne se fige plus pendant l'installation de PawnIO, et un audit ne peut plus en doubler un autre."),
            T("Profils de corrections et mode d'alimentation traduits dans les trois langues ; les erreurs imprévues sont journalisées dans le dossier des journaux de MAUS."),
        ]),
        // 0.8.3 n'a pas été publiée : ses nouveautés sont annoncées avec la 0.8.4.
        new("0.8.4",
        [
            T("Accueil plus simple : le score, la prochaine étape et trois outils ; le reste est dans « Plus d'outils » (l'accueil complet reste au choix dans les Paramètres)."),
            T("Plus joli : score qui se remplit, « Votre PC en un coup d'œil », fond Mica de Windows 11 au choix, raccourcis Ctrl+1 à Ctrl+6."),
            T("Nouvelle fenêtre d'ouverture « Comment utiliser MAUS ? » : le mode limité, sans droits administrateur, ou toutes les fonctionnalités."),
            T("Mode limité plus clair : les options qui demandent les droits administrateur sont grisées, et le bandeau « Toutes les fonctionnalités » les active."),
            T("Sécurité renforcée : messages signés entre la fenêtre et le moteur administrateur, protections de Windows sur MAUS, avertissement si MAUS n'est pas installé dans un dossier protégé."),
            T("Pour les actions sensibles (fermer un programme, pilote graphique, PawnIO, constat « voulu »), le moteur administrateur demande lui-même confirmation dans sa propre fenêtre."),
        ]),
        new("0.8.2",
        [
            T("Bouton « ? » en bas à gauche : le site d'aide de MAUS."),
            T("Pourquoi mon PC démarre lentement ? Pourquoi se réveille-t-il la nuit ? Les réponses de Windows dans l'audit (démarrage, alimentation)."),
            T("Écrans bleus : les 5 derniers, avec leur code et le lien vers l'explication de Microsoft."),
            T("Historique : vos points de restauration de Windows, et un bouton pour en créer un."),
            T("Corrections : désactiver une tâche planifiée lancée à l'ouverture de session, bloquer les instantanés de Recall, remettre les effets visuels aux valeurs de Windows."),
            T("Écran sous sa fréquence maximale : bouton « Essayer la fréquence maximale », l'ancien réglage revient seul après 15 secondes."),
            T("Batterie : cycles de charge et rapport de batterie de Windows ; Wi-Fi : réseaux voisins par canal."),
        ]),
    ];
}

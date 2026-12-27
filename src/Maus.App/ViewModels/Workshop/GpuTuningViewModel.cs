using System.Windows.Input;
using Maus.Core.Hardware;
using Maus.Core.Modules.M15Overclocking;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels.Workshop;

/// <summary>
/// Guide de réglage de la carte graphique (demande du porteur, 27/12/2026) : MSI Afterburner pour tous, puis une partie cachée sur le
/// BIOS de la carte et MorePowerTool. Du texte seulement : MAUS ne règle rien, ne télécharge rien, et ne donne pour la partie cachée
/// ni lien, ni fichier, ni mode d'emploi. Rien ne se lit sans accord (demande du porteur, 27/12/2026) : une case avant le guide, une autre, après un
/// avertissement plus fort, avant la partie cachée. Rien n'est retenu : l'accord est redemandé à chaque fois.
/// Relevé le 27/12/2026 : TechPowerUp (Afterburner 4.6.6), igor'sLAB, OSnews et Jon Peddie Research (BIOS NVIDIA, août 2023),
/// igor'sLAB et Tom's Hardware (MorePowerTool).
/// </summary>
public sealed class GpuTuningViewModel : ObservableObject
{
    private readonly IReadOnlyList<string> _steps;
    private bool _guideAccepted;
    private bool _showsAdvanced;
    private bool _accepted;

    public GpuTuningViewModel(HardwareVendor vendor)
    {
        _steps =
        [
            vendor == HardwareVendor.Amd
                ? T("Une Radeon se règle déjà dans AMD Software, installé avec le pilote. MSI Afterburner, gratuit, la règle aussi, même si elle n'est pas de marque MSI (RX 9000 : prise en charge non officielle). N'utilisez qu'un seul des deux. MAUS n'a aucun lien avec MSI et ne règle rien lui-même.")
                : T("MSI Afterburner est gratuit et règle les cartes GeForce, de la GTX 900 à la RTX 5000, même si elles ne sont pas de marque MSI. MAUS n'a aucun lien avec MSI et ne règle rien lui-même."),
            T("1. Prenez-le seulement sur la page officielle de MSI (bouton ci-dessous) : de faux sites ont diffusé des programmes malveillants sous son nom."),
            T("2. Avant de toucher à quoi que ce soit, notez votre score au benchmark de MAUS et la température en pleine charge. Sans ce point de départ, impossible de savoir si un réglage aide."),
            T("3. Commencez par baisser un peu la tension (undervolt) : moins de chaleur et de bruit, souvent sans perte de performance. Sur une GeForce, cela se fait sur la courbe tension-fréquence (Ctrl + F dans Afterburner)."),
            T("4. Un seul réglage à la fois, d'un petit pas, puis un test : Atelier > Tests, puis vos jeux habituels. Image abîmée, plantage ou écran noir : revenez au réglage précédent."),
            T("5. N'appliquez pas le réglage au démarrage de Windows avant plusieurs jours sans problème : un mauvais réglage reviendrait à chaque démarrage."),
            T("6. Pour revenir en arrière, le bouton « Reset » d'Afterburner remet les valeurs d'origine."),
            T("Le gain est de quelques pour cent, très variable d'une carte à l'autre. Sur un portable, la marge est faible : soyez encore plus prudent."),
        ];
        OpenPageCommand = new AsyncCommand(() =>
        {
            ShellLauncher.OpenUrl(new Uri(OverclockingModule.AfterburnerUrl));
            return Task.CompletedTask;
        });
        ToggleAdvancedCommand = new AsyncCommand(() =>
        {
            ShowsAdvanced = GuideAccepted && !ShowsAdvanced;
            return Task.CompletedTask;
        });
    }

    public string Title { get; } = T("Régler cette carte avec MSI Afterburner");

    public string GuideWarning { get; } = T("À lire avant : régler une carte graphique se fait à vos risques. Un mauvais réglage peut faire planter le PC, faire perdre un travail non enregistré ou abîmer la carte. MAUS explique et ne règle rien lui-même. Dans les limites permises par la loi, MAUS et son auteur ne répondent d'aucun dégât.");

    public string GuideAcceptLabel { get; } = T("J'ai lu et j'accepte : j'agis à mes risques");

    /// <summary>La case avant le guide : sans elle, ni étapes ni boutons. La décocher referme aussi la partie cachée.</summary>
    public bool GuideAccepted
    {
        get => _guideAccepted;
        set
        {
            _guideAccepted = value;
            OnPropertyChanged(nameof(GuideAccepted));
            OnPropertyChanged(nameof(Steps));
            ShowsAdvanced = false;
        }
    }

    /// <summary>Vide tant que l'accord n'est pas donné.</summary>
    public IReadOnlyList<string> Steps => GuideAccepted ? _steps : [];

    public string OpenPageLabel { get; } = T("Ouvrir la page officielle de MSI Afterburner");

    public ICommand OpenPageCommand { get; }

    public string AdvancedLabel => ShowsAdvanced ? T("Refermer cette partie") : T("Aller plus loin, à vos risques");

    public ICommand ToggleAdvancedCommand { get; }

    /// <summary>L'avertissement est montré. Le refermer décoche la case : il faudra l'accepter de nouveau.</summary>
    public bool ShowsAdvanced
    {
        get => _showsAdvanced;
        private set
        {
            _showsAdvanced = value;
            OnPropertyChanged(nameof(ShowsAdvanced));
            OnPropertyChanged(nameof(AdvancedLabel));
            Accepted = false;
        }
    }

    public string WarningTitle { get; } = T("Danger : à faire avec une extrême prudence");

    public string Warning { get; } = T("Ce qui suit peut détruire votre carte graphique : surchauffe, connecteur fondu, incendie, écran noir définitif. La garantie est en général perdue. MAUS l'explique pour que vous connaissiez les dangers : il ne le conseille pas et ne le fait jamais à votre place. Vous agissez seul, à vos risques. Dans les limites permises par la loi, MAUS et son auteur ne répondent d'aucun dégât, matériel ou autre.");

    public string AcceptLabel { get; } = T("J'ai lu, je comprends les dangers et j'agis à mes risques");

    /// <summary>La case de l'avertissement : sans elle, la partie avancée reste cachée.</summary>
    public bool Accepted
    {
        get => _accepted;
        set
        {
            _accepted = value && ShowsAdvanced;
            OnPropertyChanged(nameof(Accepted));
            OnPropertyChanged(nameof(Advanced));
        }
    }

    /// <summary>Vide tant que la case n'est pas cochée : un lecteur d'écran ne peut pas la lire avant l'avertissement.</summary>
    public IReadOnlyList<string> Advanced => !Accepted ? [] :
    [
        T("Le BIOS de la carte (VBIOS) est le petit programme gravé dans la carte. Il fixe ses fréquences, ses tensions et sa limite de puissance. Le remplacer s'appelle « flasher » ; pour NVIDIA, l'outil connu est NVFlash."),
        T("Les dangers : une coupure de courant, un mauvais fichier ou le BIOS d'un autre modèle peuvent laisser la carte sans image. Un BIOS qui autorise plus de puissance que n'en supportent le refroidissement, l'alimentation ou le connecteur peut les faire surchauffer."),
        T("GTX 900 à RTX 2000 : la carte refuse un BIOS que NVIDIA n'a pas signé. Des outils non officiels contournent ce contrôle (presse spécialisée, août 2023). RTX 3000 et 4000 : d'après les mêmes articles, seul passe le BIOS signé d'une autre carte. RTX 5000 : MAUS n'a trouvé aucune information sûre."),
        T("Cartes AMD et MPT : MorePowerTool (igor'sLAB) change les limites de puissance et de tension par le registre de Windows, sans réécrire le BIOS. Il concerne les RX 5000 et RX 6000. AMD l'a bloqué sur les RX 7000 ; pour les RX 9000, rien ne confirme qu'il marche. Son propre site prévient : dégâts irréparables possibles."),
        T("Avant même d'y penser : une copie du BIOS d'origine, une carte à deux BIOS (un petit interrupteur, sur certains modèles) et un autre moyen d'avoir l'image, comme la puce graphique du processeur. Si ces mots ne vous parlent pas, n'allez pas plus loin."),
        T("L'avis de MAUS : baisser la tension avec Afterburner suffit à presque tout le monde, et le risque d'un BIOS modifié ou de MPT n'en vaut pas la peine. MAUS ne donne pour cela ni fichier, ni lien, ni mode d'emploi."),
    ];

    /// <summary>Lu tel quel par le Narrateur.</summary>
    public override string ToString() => Title;
}

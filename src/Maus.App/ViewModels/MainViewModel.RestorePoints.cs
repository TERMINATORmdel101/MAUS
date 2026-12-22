using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Input;
using Maus.Core.Fixes;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels;

/// <summary>
/// Onglet Historique : les points de restauration de Windows (demande du porteur, 27/10/2026). La liste et la création
/// demandent les droits administrateur (moteur) ; revenir à un point se fait avec l'outil de Windows (rstrui), qui demande
/// lui-même l'autorisation.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Liste ou compte rendu ; <c>null</c> tant que rien n'a été demandé.</summary>
    private string? _restorePoints;
    private ICommand? _showRestorePoints;
    private ICommand? _createManualRestorePoint;
    private ICommand? _openSystemRestore;

    public string RestorePointsText
    {
        get => Maus.Core.Reporting.ShownText.WithSignsKept(_restorePoints ?? RestorePointsIntro(ElevationState.Current.IsFull))!;
        private set => SetProperty(ref _restorePoints, value);
    }

    /// <summary>Texte de la carte avant toute demande. Droits ouverts, « Toutes les fonctionnalités » n'est plus à l'écran : il n'en est pas question.</summary>
    internal static string RestorePointsIntro(bool full) => (full
        ? T("Les points de restauration de Windows permettent de remettre les réglages et les programmes du système comme à une date passée, sans toucher à vos documents. « Afficher les points » les liste.")
        : T("Les points de restauration de Windows permettent de remettre les réglages et les programmes du système comme à une date passée, sans toucher à vos documents. « Afficher les points » les liste : ce bouton demande d'abord « Toutes les fonctionnalités », en haut de la fenêtre."))
        + " " + (full
            ? T("Pour défaire une correction de MAUS, utilisez plutôt la liste des corrections, sur cette même page.")
            : T("Pour défaire une correction de MAUS, utilisez plutôt « Voir mes corrections »."));

    public ICommand ShowRestorePointsCommand => _showRestorePoints ??= new AsyncCommand(ShowRestorePointsAsync);

    public ICommand CreateManualRestorePointCommand => _createManualRestorePoint ??= new AsyncCommand(CreateManualRestorePointAsync);

    /// <summary>Outil de Windows pour revenir à un point (Restauration du système), qui demande lui-même l'autorisation.</summary>
    public ICommand OpenSystemRestoreCommand => _openSystemRestore ??= new AsyncCommand(() =>
    {
        ShellLauncher.OpenFile(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "rstrui.exe"));
    });

    private async Task ShowRestorePointsAsync()
    {
        RestorePointsText = T("Lecture des points de restauration…");
        try
        {
            RestorePointsText = Describe(await Engine.ReadRestorePointsAsync(CancellationToken.None));
        }
        catch (Exception ex) when (IsRestorePointFailure(ex))
        {
            RestorePointsText = Maus.Core.Diagnostics.ErrorText.For(ex);
        }
    }

    /// <summary>Moteur ou Restauration du système en échec : l'écran dit pourquoi, au lieu d'une erreur imprévue.</summary>
    private static bool IsRestorePointFailure(Exception ex) =>
        ex is Maus.Core.Engine.Broker.EngineException or System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException;

    private async Task CreateManualRestorePointAsync()
    {
        if (!Confirm(T("Créer un point de restauration ?"), Maus.Core.Reporting.ConfirmationText.Build(
                T("Windows va enregistrer l'état actuel du système (réglages, pilotes, programmes), sans vos documents. Cela prend en général moins d'une minute et utilise un peu d'espace disque."),
                undo: T("un point de restauration se supprime dans Windows (Protection du système > Configurer > Supprimer) ; Windows efface aussi les plus anciens de lui-même."))))
        {
            return;
        }

        RestorePointsText = T("Création du point de restauration…");
        IsCreatingRestorePoint = true;
        try
        {
            var outcome = await Engine.CreateRestorePointAsync(CancellationToken.None);
            IsCreatingRestorePoint = false;
            RestorePointsText = outcome.Message;
            string list;
            try
            {
                list = Describe(await Engine.ReadRestorePointsAsync(CancellationToken.None));
            }
            catch (Exception ex) when (IsRestorePointFailure(ex))
            {
                // La création a déjà répondu : une liste qui ne se relit pas n'y change rien.
                list = T("La liste des points de restauration n'a pas pu être relue : {0}", Maus.Core.Diagnostics.ErrorText.For(ex));
            }

            RestorePointsText = outcome.Message + Environment.NewLine + Environment.NewLine + list;
        }
        catch (Exception ex) when (IsRestorePointFailure(ex))
        {
            RestorePointsText = Maus.Core.Diagnostics.ErrorText.For(ex);
        }
        finally
        {
            IsCreatingRestorePoint = false;
        }
    }

    /// <summary>Un point de restauration est en cours de création : fermer MAUS à ce moment-là pose la question.</summary>
    public bool IsCreatingRestorePoint { get; private set; }

    private static string Describe(Maus.Core.Engine.Broker.RestorePointsReading reading)
    {
        var text = new StringBuilder();
        text.AppendLine(reading.Protection switch
        {
            ProtectionState.Enabled => T("Protection du système : activée sur le lecteur de Windows."),
            ProtectionState.Disabled => T("Protection du système : désactivée sur le lecteur de Windows. Aucun point ne peut être créé tant qu'elle reste coupée (Paramètres système avancés > Protection du système)."),
            ProtectionState.DisabledByPolicy => T("Protection du système : coupée par une stratégie de l'organisation."),
            _ => T("Protection du système : état inconnu."),
        });

        if (reading.UsedBytes is { } used)
        {
            text.AppendLine(reading.MaxBytes is > 0 and var max
                ? T("Espace utilisé par les copies de Windows (points de restauration et restauration de tout le PC), tous disques : {0:0.0} Go, {1:0.0} Go au plus.", used / 1073741824.0, max / 1073741824.0)
                    + " " + T("Quand la limite est atteinte, Windows efface les copies les plus anciennes.")
                : T("Espace utilisé par les copies de Windows (points de restauration et restauration de tout le PC), tous disques : {0:0.0} Go.", used / 1073741824.0));
        }

        if (reading.Points.Count == 0)
        {
            text.Append(T("Aucun point de restauration."));
            return text.ToString();
        }

        text.AppendLine(Plural(reading.Points.Count, T("{0} point :"), T("{0} points, du plus récent au plus ancien :")));
        foreach (var point in reading.Points.Reverse())
        {
            var when = point.CreatedAt?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) ?? T("date inconnue");
            text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"• {when} — {point.Description}"));
        }

        return text.ToString().TrimEnd();
    }
}

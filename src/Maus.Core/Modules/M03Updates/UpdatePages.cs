using System.Globalization;
using System.Text.RegularExpressions;
using Maus.Core.Modules.M02Repair;

namespace Maus.Core.Modules.M03Updates;

/// <summary>La page de Microsoft sur une mise à jour de Windows.</summary>
/// <param name="Number">Son numéro, tel que Microsoft l'écrit : « KB5127648 ».</param>
public sealed record UpdatePage(string Number, Uri Address);

/// <summary>
/// Pages de Microsoft sur les mises à jour, à ouvrir dans le navigateur. MAUS ne les lit jamais : il ne sait pas ce qu'elles disent.
/// L'adresse est construite avec les seuls chiffres du numéro KB ; aucun autre morceau du texte n'y entre. Forme de l'adresse vérifiée
/// le 22/12/2026 sur KB5121794, KB5124008, KB5127648 et KB5135566 : support.microsoft.com renvoie vers la page de la mise à jour.
/// </summary>
public static partial class UpdatePages
{
    /// <summary>
    /// Numéros repris à chaque livraison (définitions de Microsoft Defender, outil de suppression de logiciels malveillants, plateforme
    /// de Defender) : le 22/12/2026, support.microsoft.com répond « page introuvable » pour ces trois-là. Pas de bouton vers une erreur.
    /// </summary>
    private static readonly string[] WithoutPage = ["2267602", "890831", "4052623"];

    private static readonly Lazy<WindowsLifecycleCatalog> Catalog = new(WindowsLifecycleCatalog.LoadEmbedded);

    /// <summary>Les mises à jour nommées dans un texte par « KB » suivi de chiffres, chacune une fois, dans l'ordre du texte.</summary>
    public static IReadOnlyList<UpdatePage> In(string? text) => text is null
        ? []
        : [.. KbNumber().Matches(text)
            .Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .Where(digits => !WithoutPage.Contains(digits, StringComparer.Ordinal))
            .Select(digits => new UpdatePage("KB" + digits, new Uri("https://support.microsoft.com/help/" + digits)))];

    /// <summary>Les mises à jour nommées par un constat sur les mises à jour (Module 3, et la liste des derniers correctifs du Module 2).</summary>
    public static IReadOnlyList<UpdatePage> For(Finding? finding) =>
        finding is not null && (finding.Id.StartsWith("M03", StringComparison.Ordinal) || finding.Id == RecentEvents.Id)
            ? In(string.Join('\n', finding.Current, finding.Explanation, finding.Advice))
            : [];

    /// <summary>
    /// Problèmes connus publiés par Microsoft pour cette version de Windows (« 26200.10248 ») ; version illisible ou absente de la
    /// liste : la page d'où partent toutes les versions.
    /// </summary>
    public static Uri? KnownIssues(string? fullBuild)
    {
        var release = int.TryParse(fullBuild?.Split('.')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var build) ? Catalog.Value.Find(build) : null;
        return release?.KnownIssues ?? Catalog.Value.KnownIssues;
    }

    /// <summary>[0-9] et non \d, qui accepte aussi les chiffres d'autres écritures.</summary>
    [GeneratedRegex(@"\b[Kk][Bb]([0-9]{5,8})\b", RegexOptions.CultureInvariant)]
    private static partial Regex KbNumber();
}

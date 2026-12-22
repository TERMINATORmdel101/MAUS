using System.Globalization;
using System.Text;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Reporting;

/// <summary>Constats d'un audit en tableau CSV (séparateur du format régional de Windows, celui qu'Excel attend) : une ligne par constat, après l'avis du rapport s'il y en a un.</summary>
public static class FindingsCsv
{
    /// <param name="culture">Format régional de Windows (<see cref="Localization.Texts.RegionalCulture"/>), jamais la culture de la langue de MAUS.</param>
    public static string Build(AuditReport report, PrivacyFilter privacy, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(privacy);

        var separator = CsvText.Separator(culture);
        var text = new StringBuilder();
        void Row(params string?[] cells) => text.Append(string.Join(separator, cells.Select(c => CsvText.Cell(privacy.Mask(c ?? string.Empty))))).Append("\r\n");

        Row(T("Module"), T("Identifiant"), T("État"), T("Gravité"), T("Constat"), T("Constaté"), T("Attendu"), T("Conseil"));
        if (report.Notice is { } notice)
        {
            Row(null, null, Labels.Of(FindingStatus.Unknown), null, notice, null, null, null);
        }

        foreach (var module in report.Modules)
        {
            if (module.Error is { Length: > 0 })
            {
                Row(module.ModuleId, "", Labels.Of(FindingStatus.Unknown), "", module.Title, module.Error, null, null);
            }

            foreach (var finding in module.Findings)
            {
                Row(module.ModuleId, finding.Id, Labels.Of(finding), HealthScore.GravityName(HealthScore.GravityOf(finding)), finding.Title, finding.Current, finding.Expected, AdviceWithNotes(finding));
            }
        }

        return text.ToString();
    }

    /// <summary>Le conseil, puis l'encadré et la note, dans la même cellule. ScreenOnlyNote n'est jamais écrite ici.</summary>
    private static string? AdviceWithNotes(Finding finding)
    {
        var parts = new[] { finding.Advice, finding.Callout, finding.SideNote }.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        return parts.Count == 0 ? null : string.Join(" ", parts);
    }
}

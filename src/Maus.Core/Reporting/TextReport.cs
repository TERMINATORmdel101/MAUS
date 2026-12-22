using static Maus.Core.Localization.Texts;

namespace Maus.Core.Reporting;

/// <summary>Rapport lisible en console, avec voyants colorés.</summary>
public static class TextReport
{
    /// <param name="privacy">
    /// Masque les textes lus sur le PC (chemins du profil, nom du compte, nom du PC…), comme le HTML et le résumé : « maus > rapport.txt »
    /// donne un fichier qu'on envoie volontiers.
    /// </param>
    public static void Write(AuditReport report, TextWriter writer, bool useColor, PrivacyFilter privacy)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(privacy);
        string Shown(string text) => privacy.Mask(text);

        writer.WriteLine(T("MAUS {0} — audit en lecture seule, aucune modification", report.MausVersion));
        writer.WriteLine(T("{0} {1} (build {2})", report.Windows.ProductName, report.Windows.DisplayVersion, report.Windows.FullBuild));
        writer.WriteLine(Shown($"{Labels.Of(report.Hardware.FormFactor)} · {report.Hardware.Cpu.DisplayName} · {string.Join(", ", report.Hardware.Gpus.Select(g => g.Name))}"));
        if (!report.IsElevated)
        {
            writer.WriteLine(T("Sans droits administrateur : certains contrôles restent indéterminés."));
        }

        // Le score d'abord : les deux phrases qui suivent parlent de lui.
        var breakdown = HealthScore.Explain(report.Modules);
        writer.WriteLine(T("- Score de santé MAUS : {0}/100 ({1})", breakdown.Score, HealthScore.Describe(breakdown.Score)));
        if (HealthScore.PartialNote(breakdown) is { } partial)
        {
            writer.WriteLine(Shown(partial));
        }

        if (report.IsElevated && HealthScore.UnknownNote(report.Modules) is { } unknown)
        {
            writer.WriteLine(unknown);
        }

        // Les modules non choisis sont déjà nommés sous le score.
        foreach (var module in report.Modules.Where(m => !m.NotChosen))
        {
            writer.WriteLine();
            WriteColored(writer, useColor, module.WorstStatus, Shown($"[{Symbol(module.WorstStatus)}] {module.ModuleId} — {module.Title}"));
            writer.WriteLine($"  ({module.Duration.TotalSeconds:0.0} s)");
            if (module.Error is not null)
            {
                writer.WriteLine($"    ! {Shown(module.Error)}");
            }

            foreach (var finding in module.Findings)
            {
                WriteColored(writer, useColor, finding.Status, $"    {Symbol(finding.Status)} {Shown(finding.Title)}");
                // Chaque valeur est masquée à part : un nom de dossier retiré n'emporte pas la suite de la phrase.
                var values = finding switch
                {
                    { Current: not null, Expected: not null } => T(" : {0} (attendu : {1})", Shown(finding.Current), Shown(finding.Expected)),
                    { Current: not null } => T(" : {0}", Shown(finding.Current)),
                    _ => string.Empty,
                };
                writer.WriteLine(values);
                if (finding.AcknowledgedFrom is not null)
                {
                    writer.WriteLine($"        {Labels.Of(finding)}");
                }

                if (finding.Status is FindingStatus.Improvable or FindingStatus.Warning or FindingStatus.Problem or FindingStatus.Unknown)
                {
                    writer.WriteLine($"        {Shown(finding.Explanation)}");
                    if (finding.Advice is not null)
                    {
                        writer.WriteLine($"        → {Shown(finding.Advice)}");
                    }
                }

                // Encadré (à faire avant le BIOS) et note, quel que soit l'état : comme à l'écran. ScreenOnlyNote n'est jamais écrite ici.
                if (finding.Callout is { Length: > 0 } callout)
                {
                    foreach (var line in callout.Split('\n'))
                    {
                        writer.WriteLine($"        {Shown(line)}");
                    }
                }

                if (finding.SideNote is { Length: > 0 } sideNote)
                {
                    writer.WriteLine($"        {Shown(sideNote)}");
                }
            }
        }

        var all = report.Modules.SelectMany(m => m.Findings).ToList();
        writer.WriteLine();
        writer.WriteLine(T("Bilan : {0} problème(s), " +
                         "{1} point(s) à surveiller, " +
                         "{2} optimisation(s) possible(s), " +
                         "{3} conforme(s), " +
                         "{4} indéterminé(s).", all.Count(f => f.Status == FindingStatus.Problem), all.Count(f => f.Status == FindingStatus.Warning), all.Count(f => f.Status == FindingStatus.Improvable), all.Count(f => f.Status == FindingStatus.Ok), all.Count(f => f.Status == FindingStatus.Unknown)));
    }

    private static string Symbol(FindingStatus status) => status switch
    {
        FindingStatus.Ok => "OK",
        FindingStatus.Info => "i ",
        FindingStatus.Improvable => "->",
        FindingStatus.Warning => "!!",
        FindingStatus.Problem => "XX",
        _ => "??",
    };

    private static void WriteColored(TextWriter writer, bool useColor, FindingStatus status, string text)
    {
        if (!useColor)
        {
            writer.Write(text);
            return;
        }

        var previous = Console.ForegroundColor;
        Console.ForegroundColor = status switch
        {
            FindingStatus.Ok => ConsoleColor.Green,
            FindingStatus.Improvable => ConsoleColor.Blue,
            FindingStatus.Warning => ConsoleColor.Yellow,
            FindingStatus.Problem => ConsoleColor.Red,
            FindingStatus.Unknown => ConsoleColor.DarkGray,
            _ => ConsoleColor.Cyan,
        };
        writer.Write(text);
        Console.ForegroundColor = previous;
    }
}

using System.Globalization;
using System.Text;
using Maus.Core.Workshop.Memory.PawnIo;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop.Memory;

/// <summary>Lecture des puces SPD de toutes les barrettes.</summary>
public interface ISpdSource
{
    IReadOnlyList<SpdImage> ReadAll();

    /// <summary>Température et tensions actuelles de ces barrettes, par numéro d'emplacement. Vide quand la source ne les lit pas.</summary>
    IReadOnlyDictionary<int, ModuleState> ReadStates(IReadOnlyList<SpdModule> modules) => new Dictionary<int, ModuleState>();
}

/// <summary>Fiche mémoire complète : barrettes (SPD), contrôleur (timings réels) et horloges.</summary>
public sealed record MemoryDetailReport(
    IReadOnlyList<SpdModule> Modules,
    LiveMemoryTimings? Live,
    MemoryClocks? Clocks,
    IReadOnlyList<string> Notes,
    IntelMemoryReport? Intel = null);

/// <summary>
/// Accès au contrôleur mémoire d'un processeur Intel : identité CPUID, ouverture des modules PawnIO de lecture, et vitesse
/// appliquée que le BIOS déclare à Windows (contrôle de l'horloge lue).
/// </summary>
public sealed record IntelControllerAccess(int CpuFamily, int CpuModel, Func<IMchbarReader> OpenMchbar, Func<IMsrReader?> OpenMsr, int? WindowsSpeedMts = null);

public static class MemoryDetails
{
    /// <summary>
    /// Lit tout ce qui est lisible ; chaque partie qui échoue devient une note, jamais une erreur bloquante.
    /// <paramref name="smn"/> et <paramref name="pm"/> sont <c>null</c> hors processeur AMD Ryzen,
    /// <paramref name="intel"/> est <c>null</c> hors processeur Intel. <paramref name="windowsMemoryType"/> : type déclaré par
    /// le BIOS à Windows (« DDR5 »…), qui sert quand aucune puce SPD n'est lue. <paramref name="windowsSpeedMts"/> : vitesse appliquée
    /// déclarée à Windows, pour contrôler celle lue sur un Ryzen (pour Intel, elle est dans <paramref name="intel"/>).
    /// </summary>
    public static MemoryDetailReport Read(ISpdSource spd, ISmnReader? smn, IPmTableReader? pm, string? windowsMemoryType, IntelControllerAccess? intel = null, int? windowsSpeedMts = null)
    {
        ArgumentNullException.ThrowIfNull(spd);

        var notes = new List<string>();
        var modules = new List<SpdModule>();
        var spdFailed = false;
        try
        {
            foreach (var image in spd.ReadAll())
            {
                if (SpdDecoder.Decode(image) is { } module)
                {
                    modules.Add(module);
                    if (module.FirstPageOnly)
                    {
                        notes.Add(T("Barrette {0} : le BIOS protège le bus des barrettes contre l'écriture (« SPD Write Disable ») : MAUS ne lit que le début de la puce SPD. Le profil standard (JEDEC) est affiché ; la capacité, la référence et les profils XMP ou EXPO restent inconnus.", module.Slot + 1));
                    }

                    if (!module.ChecksumOk)
                    {
                        notes.Add(T("Barrette {0} : somme de contrôle SPD incorrecte, valeurs à prendre avec prudence (lecture perturbée ou SPD modifiée).", module.Slot + 1));
                    }

                    foreach (var profile in module.Profiles.Where(p => p.ChecksumOk == false))
                    {
                        notes.Add(T("Barrette {0}, {1} : somme de contrôle du profil incorrecte, valeurs à prendre avec prudence.", module.Slot + 1, ProfileName(profile)));
                    }

                    // Vu sur deux barrettes Patriot : la durée écrite et le profil EXPO disent CL 30, la liste du profil XMP seulement CL 36.
                    // MAUS garde la durée écrite ; CPU-Z et ZenTimings suivent la liste (relevé le 23/12/2026).
                    foreach (var profile in module.Profiles.Where(p => p is { ChecksumOk: not false, AllowedCas.Count: > 0 }))
                    {
                        if (profile.Timings.FirstOrDefault(t => t.Key == "tCL")?.Clocks is { } cl && !profile.AllowedCas.Contains(cl))
                        {
                            notes.Add(T("Barrette {0}, {1} : prévu pour CL {2}, mais ce profil n'autorise que CL {3}. CPU-Z et ZenTimings peuvent donc afficher une autre valeur.",
                                module.Slot + 1, ProfileName(profile), cl, string.Join(", ", profile.AllowedCas)));
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            spdFailed = true;
            notes.Add(T("Puces SPD illisibles : {0}", ex.Message));
        }

        if (modules.Any(m => m.MemoryType == "DDR5"))
        {
            AddStates(spd, modules);
        }

        if (modules.Count == 0 && !spdFailed)
        {
            notes.Add(T("Aucune puce SPD lue : la carte mère bloque peut-être l'accès aux puces des barrettes."));
        }

        var memoryType = modules.Count > 0 ? modules[0].MemoryType : windowsMemoryType;
        LiveMemoryTimings? live = null;
        MemoryClocks? clocks = null;
        IntelMemoryReport? intelReport = null;
        if (intel is not null)
        {
            intelReport = ReadIntel(intel, memoryType, notes);
        }
        else if (smn is null)
        {
            notes.Add(T("Timings réellement appliqués : lisibles seulement sur processeur AMD Ryzen ou Intel Core. Pour ce processeur, MAUS affiche la vitesse et la tension réelles données par Windows, et les timings des profils SPD."));
        }
        else if (memoryType == "LPDDR5")
        {
            notes.Add(T("Timings réels non affichés : la disposition des registres n'est pas établie pour la mémoire LPDDR5, et MAUS ne la devine pas."));
        }
        else if (memoryType is null)
        {
            notes.Add(T("Timings réels non affichés : ni les barrettes ni Windows ne donnent le type de mémoire, et MAUS ne le devine pas."));
        }
        else if (memoryType is not ("DDR4" or "LPDDR4" or "DDR5"))
        {
            notes.Add(T("Timings réels non affichés : Windows annonce de la mémoire {0}, que MAUS ne sait pas lire sur ce processeur.", memoryType));
        }
        else
        {
            try
            {
                // La LPDDR4 se lit comme la DDR4 (ZenStates-Core, Hardware/DRAM/MemoryConfig.cs) ; seul son nom change.
                var reading = ZenMemoryController.ReadTimings(smn, memoryType == "DDR5");
                live = reading.Live is { } read ? read with { MemoryType = memoryType } : null;
                if (reading.Outcome == LiveTimingsOutcome.ImpossibleValue)
                {
                    notes.Add(T("Timings réels non affichés : le contrôleur mémoire a rendu une valeur impossible (vitesse ou tCL). Relancez la lecture."));
                }
                else if (live is null)
                {
                    notes.Add(T("Timings réels illisibles : MAUS ne reconnaît pas le contrôleur mémoire de ce processeur."));
                }
                else
                {
                    notes.Add(T("Timings réels AMD : mêmes valeurs que ZenTimings sur un PC d'essai (Ryzen 9 9900X3D, DDR5). Sur un autre Ryzen, comparez avec ZenTimings et signalez le résultat, même sans écart : « Copier et signaler »."));
                    if (live.SpeedLevelMixed)
                    {
                        notes.Add(T("La mémoire a changé de palier de vitesse pendant la lecture, ou n'a pas le même sur tous ses canaux : cette fiche montre un seul palier (n° {0}). Deux fiches peuvent donc différer sans aucun réglage modifié.", live.SpeedLevel));
                    }
                    else if (live.SpeedLevel != 0)
                    {
                        notes.Add(T("La mémoire de ce processeur change de vitesse selon la charge : cette fiche montre le palier en cours (n° {0}). Deux fiches peuvent donc différer sans aucun réglage modifié.", live.SpeedLevel));
                    }
                    else if (windowsSpeedMts is { } windows and > 0 && !SpeedMatches(live, windows, windowsMemoryType))
                    {
                        notes.Add(T("Vitesse lue dans le contrôleur ({0} MT/s) différente de celle déclarée par Windows ({1} MT/s) : comparez avec ZenTimings.", live.SpeedMts, windows));
                    }
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                notes.Add(T("Timings réels illisibles : {0}", ex.Message));
            }
        }

        if (pm is not null)
        {
            try
            {
                var table = ZenMemoryController.ReadClocks(pm);
                clocks = table.Clocks;
                if (table.Outcome == PmTableOutcome.NoVersion)
                {
                    notes.Add(T("FCLK et UCLK non lus : le processeur n'a pas donné la version de sa table d'énergie."));
                }
                else if (table.Outcome == PmTableOutcome.UnknownVersion)
                {
                    notes.Add(T("FCLK et UCLK : version 0x{0:X6} de la table d'énergie inconnue de MAUS. Signalez-la avec la fiche copiée.", table.Version));
                }
                else if (clocks is null)
                {
                    notes.Add(T("FCLK et UCLK non lus : la table d'énergie (version 0x{0:X6}) n'a rendu aucune horloge valable. Relancez la lecture.", table.Version));
                }
                else if (clocks.GenericLayout)
                {
                    notes.Add(T("FCLK et UCLK : table d'énergie lue avec la disposition générique de sa famille (version 0x{0:X6}), valeurs à vérifier.", clocks.TableVersion));
                }
                else if (clocks.ToCheck)
                {
                    // Certaines tables ne donnent que les horloges : aucune tension affichée, donc aucune à vérifier.
                    notes.Add(clocks is { SocVolts: null, VddpVolts: null, VddgIodVolts: null, VddgCcdVolts: null }
                        ? T("FCLK et UCLK : les outils publiés ne sont pas sûrs de la table d'énergie de ce processeur (version 0x{0:X6}), valeurs à vérifier.", clocks.TableVersion)
                        : T("FCLK, UCLK et tensions : les outils publiés ne sont pas sûrs de la table d'énergie de ce processeur (version 0x{0:X6}), valeurs à vérifier.", clocks.TableVersion));
                }

                if (clocks?.UclkAboveMclk == true)
                {
                    notes.Add(T("UCLK plus haute que MCLK : impossible en fonctionnement normal, la table d'énergie (version 0x{0:X6}) est peut-être mal interprétée par MAUS. Fiez-vous plutôt aux timings et à la vitesse appliquée.", clocks.TableVersion));
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                notes.Add(T("FCLK et UCLK illisibles : {0}", ex.Message));
            }
        }

        SettleSupplies(modules, live?.SpeedMts ?? (intelReport?.DclkMhz is { } dclk ? (int)Math.Round(dclk * 2) : intel?.WindowsSpeedMts ?? windowsSpeedMts));
        return new MemoryDetailReport(modules, live, clocks, notes, intelReport);
    }

    /// <summary>Température et tensions des barrettes. Un bus occupé ou une puce muette ne coûte que ces valeurs : la fiche s'affiche sans elles.</summary>
    private static void AddStates(ISpdSource spd, List<SpdModule> modules)
    {
        try
        {
            var states = spd.ReadStates(modules);
            for (var i = 0; i < modules.Count; i++)
            {
                if (states.TryGetValue(modules[i].Slot, out var state))
                {
                    modules[i] = modules[i] with { TemperatureC = state.TemperatureC, Supply = state.Supply };
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Diagnostics.Breadcrumbs.Add("mémoire : température et tensions des barrettes non lues, " + ex.Message);
        }
    }

    /// <summary>
    /// Un code de tension à deux sens est tranché quand la mémoire ne dépasse pas la vitesse d'un profil JEDEC de la barrette : elle tourne
    /// alors à la tension standard, et le sens JEDEC du code est le bon.
    /// </summary>
    private static void SettleSupplies(List<SpdModule> modules, int? speedMts)
    {
        for (var i = 0; speedMts is { } speed && i < modules.Count; i++)
        {
            var standard = modules[i].Profiles.Where(p => p.Kind == ProfileKind.Jedec).Select(p => p.SpeedMts).DefaultIfEmpty().Max();
            if (modules[i].Supply is { } supply && speed <= standard * 1.01)
            {
                modules[i] = modules[i] with { Supply = supply with { Vdd = supply.Vdd with { OrVolts = null }, Vddq = supply.Vddq with { OrVolts = null } } };
            }
        }
    }

    /// <summary>
    /// Vitesse lue sur un Ryzen à 2 % près de celle de Windows (tolérance choisie par MAUS : l'horloge de base varie un peu). MAUS a déjà
    /// converti celle de Windows en MT/s, sauf en LPDDR4 ou si le BIOS ne donne pas le type de mémoire (<paramref name="windowsType"/>
    /// inconnu) : un vieux BIOS y déclare la moitié, qui est alors acceptée aussi.
    /// </summary>
    private static bool SpeedMatches(LiveMemoryTimings live, int windows, string? windowsType)
    {
        bool Near(int speed) => Math.Abs(live.SpeedMts - speed) <= speed * 0.02;
        return Near(windows) || ((live.MemoryType == "LPDDR4" || windowsType is null) && Near(windows * 2));
    }

    /// <summary>
    /// Contrôleur mémoire Intel : carte des registres de la génération, puis lecture seule par PawnIO. <paramref name="memoryType"/> :
    /// type donné par les barrettes ou par Windows, pour les contrôleurs qui ne le disent pas.
    /// </summary>
    private static IntelMemoryReport? ReadIntel(IntelControllerAccess intel, string? memoryType, List<string> notes)
    {
        var family = IntelMemoryController.FamilyFor(intel.CpuFamily, intel.CpuModel);
        if (family is null)
        {
            notes.Add(T("Timings réels : ce processeur Intel (famille {0:X}h, modèle {1:X2}h) n'est pas encore dans la carte des registres de MAUS. CPU-Z (gratuit, cpuid.com, onglet Memory) les affiche.", intel.CpuFamily, intel.CpuModel));
            return null;
        }

        IMchbarReader? mchbar = null;
        IMsrReader? msr = null;
        try
        {
            mchbar = intel.OpenMchbar();
            try
            {
                msr = intel.OpenMsr();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                notes.Add(T("Plage de fréquence du ring illisible : {0}", ex.Message));
            }

            var report = IntelMemoryController.Read(family, intel.CpuFamily, intel.CpuModel, mchbar, msr, intel.WindowsSpeedMts, memoryType);
            if (report is null)
            {
                notes.Add(T("Timings réels illisibles : le contrôleur mémoire ne signale aucun canal garni."));
                return null;
            }

            if (!report.VerifiedOnHardware)
            {
                notes.Add(T("Timings réels Intel ({0}) : carte des registres tirée des documents publiés, pas encore comparée à CPU-Z sur un processeur de cette génération. Comparez avec CPU-Z (onglet Memory) et signalez tout écart.", T(family.DisplayName)));
            }

            if (report.DclkMhz is null)
            {
                notes.Add(T("Horloge mémoire réelle non affichée : son codage n'est pas établi de façon sûre pour ce processeur ou ce mode, et MAUS ne la devine pas."));
            }
            else if (report.ClockCheck == ImcClockCheck.Halved)
            {
                notes.Add(T("Horloge mémoire : le calcul habituel du registre du contrôleur donnait le double de la vitesse déclarée par Windows ({0} MT/s). MAUS retient {1:0} MT/s (horloge {2:0} MHz), et les durées en nanosecondes en tiennent compte. Pour confirmer : CPU-Z, onglet Memory, « DRAM Frequency » doit indiquer {2:0} MHz.", report.WindowsSpeedMts, report.DclkMhz * 2, report.DclkMhz));
            }
            else if (report.ClockCheck == ImcClockCheck.Unconfirmed)
            {
                notes.Add(T("Horloge mémoire lue dans le contrôleur ({0:0} MT/s) différente de la vitesse déclarée par Windows ({1} MT/s) : comparez avec CPU-Z (onglet Memory) et signalez l'écart sur GitHub.", report.DclkMhz * 2, report.WindowsSpeedMts));
            }

            if (report.RcdRpShared)
            {
                notes.Add(T("tRCD et tRP : une seule valeur dans le contrôleur de ce processeur (fiche Intel, registre TC_PRE : « tRP (and tRCD) »). Un tRP réglé plus bas que tRCD dans le BIOS n'est pas appliqué : le contrôleur utilise la même valeur pour les deux."));
            }

            if (report.Timings.Any(t => t.Derived))
            {
                notes.Add(T("tWR et tRTP n'ont pas de registre sur ce processeur : MAUS les déduit de tWRPRE et tRDPRE (tWR = tWRPRE − tCWL − 4, tRTP = tRDPRE), la relation utilisée par coreboot pour les contrôleurs Intel et la norme JEDEC (rafales de 8)."));
            }

            if (report.ChannelsDiffer)
            {
                notes.Add(T("Les canaux n'ont pas tous les mêmes timings : ceux du premier canal sont affichés, tous les canaux figurent dans la fiche copiée."));
            }

            if (report.Unavailable.Count > 0)
            {
                notes.Add(T("Non publiés par Intel pour cette génération, donc non affichés : {0}.", string.Join(", ", report.Unavailable)));
            }

            return report;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            notes.Add(T("Timings réels illisibles : {0}", ex.Message));
            return null;
        }
        finally
        {
            (msr as IDisposable)?.Dispose();
            (mchbar as IDisposable)?.Dispose();
        }
    }

    /// <summary>Ce que mesure un timing, en une phrase ; <c>null</c> pour les réglages très techniques.</summary>
    public static string? Describe(string key) => key switch
    {
        "tCL" => T("Latence CAS : cycles entre la demande de lecture et l'arrivée des données. Le plus connu des timings."),
        "tRCD / tRP" => T("Délai entre l'ouverture d'une ligne et la première lecture (tRCD), et temps pour refermer une ligne (tRP) : une seule valeur dans ce contrôleur."),
        "tRCD" or "tRCDRD" => T("Délai entre l'ouverture d'une ligne et la première lecture dans cette ligne."),
        "tRCDWR" => T("Délai entre l'ouverture d'une ligne et la première écriture dans cette ligne."),
        "tRP" => T("Temps pour refermer une ligne avant d'en ouvrir une autre dans la même banque."),
        "tRAS" => T("Durée minimale pendant laquelle une ligne reste ouverte."),
        "tRC" => T("Cycle complet d'une banque : ouverture, accès et fermeture (environ tRAS + tRP)."),
        "tRRDS" => T("Délai entre deux ouvertures de lignes dans des groupes de banques différents."),
        "tRRDL" => T("Délai entre deux ouvertures de lignes dans le même groupe de banques."),
        "tFAW" => T("Fenêtre dans laquelle quatre ouvertures de lignes au plus sont permises."),
        "tRRD" => T("Délai entre deux ouvertures de lignes dans des banques différentes."),
        "tWTR" => T("Délai entre une écriture et une lecture."),
        "tMOD" => T("Délai après une commande de réglage de la mémoire (MRS) avant la commande suivante."),
        "tXSDLL" => T("Délai de sortie de l'autorafraîchissement avant une commande qui a besoin du DLL de la mémoire."),
        "tZQOPER" => T("Durée d'un calibrage complet des résistances de sortie de la mémoire (ZQ)."),
        "tCCDL" => T("Délai entre deux lectures ou écritures dans le même groupe de banques."),
        "tCCDL_WR" or "tCCDL_WR2" => T("Délai entre deux écritures dans le même groupe de banques."),
        "tWTRS" => T("Délai entre une écriture et une lecture dans des groupes de banques différents."),
        "tWTRL" => T("Délai entre une écriture et une lecture dans le même groupe de banques."),
        "tWR" => T("Temps de récupération après une écriture, avant de refermer la ligne."),
        "tRTP" or "tRDPRE" => T("Délai entre une lecture et la fermeture de la ligne."),
        "tWRPRE" => T("Délai minimal entre une écriture et la fermeture de la ligne dans la même banque."),
        "tCWL" => T("Latence d'écriture : l'équivalent de la latence CAS pour les écritures."),
        "tRFC" or "tRFC2" or "tRFC4" or "tRFCsb" => T("Durée d'un rafraîchissement : la mémoire est indisponible pendant ce temps. Dépend de la densité des puces."),
        "tREFI" => T("Intervalle entre deux rafraîchissements : plus il est long, moins la mémoire est interrompue (mais plus elle chauffe)."),
        "tRDRDSCL" or "tWRWRSCL" => T("Délai entre deux lectures (ou deux écritures) successives dans le même groupe de banques."),
        "tRDRDSC" or "tRDRDSD" or "tRDRDDD" or "tWRWRSC" or "tWRWRSD" or "tWRWRDD" => T("Délais entre lectures (ou écritures) successives : même rang, rang différent ou barrette différente."),
        "tRDWR" => T("Délai pour passer d'une lecture à une écriture."),
        "tWRRD" => T("Délai pour passer d'une écriture à une lecture sur un autre rang ou une autre barrette."),
        "tCKE" or "tXP" => T("Délais de mise en veille et de réveil de la mémoire."),
        "tRRD_S" => T("Délai entre deux ouvertures de lignes dans des groupes de banques différents."),
        "tRRD_L" => T("Délai entre deux ouvertures de lignes dans le même groupe de banques."),
        "tXPDLL" => T("Délai de réveil de la mémoire quand son DLL était arrêté pendant la veille."),
        "tSTAG" => T("Délai entre les rafraîchissements de deux rangs, pour qu'ils ne tombent pas en même temps."),
        "tMRD" => T("Délai entre deux commandes de réglage de la mémoire (MRS)."),
        "tMODPDA" or "tMRDPDA" => T("Délais des commandes de réglage envoyées à une seule puce de la barrette (PDA)."),
        "tPHYWRD" or "tPHYWRL" or "tPHYRDL" => T("Délais entre le contrôleur et ses circuits d'entrée et de sortie (PHY), pour les écritures (WR) et les lectures (RD)."),
        "tRPpb" => T("Temps pour refermer une ligne quand une seule banque est concernée. 0 : non utilisé."),
        "tRCpb" => T("Cycle complet quand une seule banque est concernée. 0 : non utilisé."),
        "tPPD" => T("Délai entre deux fermetures de lignes."),
        "tXSR" => T("Délai de sortie de l'autorafraîchissement avant la première commande."),
        _ => Turnaround(key),
    };

    /// <summary>Délais de retournement Intel (tRDRD_sg, tWRRD_dr…) : le sens des deux accès, puis où a lieu le second.</summary>
    private static string? Turnaround(string key)
    {
        var parts = key.Split('_');
        if (parts.Length != 2)
        {
            return null;
        }

        var what = parts[0] switch
        {
            "tRDRD" => T("Délai entre deux lectures successives"),
            "tWRWR" => T("Délai entre deux écritures successives"),
            "tRDWR" => T("Délai pour passer d'une lecture à une écriture"),
            "tWRRD" => T("Délai pour passer d'une écriture à une lecture"),
            _ => null,
        };
        var where = parts[1] switch
        {
            "sg" => T("dans le même groupe de banques"),
            "dg" => T("dans des groupes de banques différents"),
            "sr" => T("sur le même rang"),
            "dr" => T("sur un autre rang de la même barrette"),
            "dd" => T("sur une autre barrette"),
            _ => null,
        };
        return what is null || where is null ? null : T("{0}, {1}.", what, where);
    }

    /// <summary>
    /// Les timings que les canaux n'ont pas tous pareil, avec la valeur de chaque canal et ce qu'il faut en penser ; <c>null</c> s'il n'y en
    /// a pas. Ceux que la carte mère trouve seule sont à part, sans « Attention ».
    /// </summary>
    public static string? ChannelDifferences(LiveMemoryTimings live)
    {
        ArgumentNullException.ThrowIfNull(live);
        string Values(IEnumerable<ChannelDifference> some) => T("Différences entre les canaux ({0}) : {1}", string.Join(" / ", live.Channels.Select(c => (char)('A' + c))),
            string.Join(", ", some.Select(d => d.Key + " " + string.Join(" / ", d.Clocks.Select(c => c?.ToString(CultureInfo.InvariantCulture) ?? "?")))));

        var lines = new List<string>();
        if (live.ChannelsDiffer)
        {
            lines.Add(T("Attention : les canaux n'ont pas tous les mêmes timings ; ceux du premier canal sont affichés."));
            lines.Add(Values(live.Differences.Where(d => !d.FoundAtStartup)));
            lines.Add(T("Des barrettes différentes, ou un délai laissé en automatique dans le BIOS, peuvent suffire à l'expliquer."));
        }

        if (live.Differences.Any(d => d.FoundAtStartup))
        {
            lines.Add(Values(live.Differences.Where(d => d.FoundAtStartup)));
            lines.Add(T("Ces valeurs ne sont pas des réglages : la carte mère les trouve elle-même au démarrage, et elles peuvent différer d'un canal à l'autre."));
        }

        return lines.Count == 0 ? null : string.Join(Environment.NewLine, lines);
    }

    /// <summary>Rapport texte complet, à copier dans un forum ou à comparer avant/après un réglage.</summary>
    public static string ToText(MemoryDetailReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var text = new StringBuilder();
        void Line(string value = "") => text.AppendLine(value);
        string Timings(IEnumerable<MemoryTiming> timings) => string.Join("  ", timings.Select(t =>
            (t.Nanoseconds is { } ns
                ? string.Create(CultureInfo.InvariantCulture, $"{t.Key} {t.Clocks} ({ns:0.#} ns)")
                : string.Create(CultureInfo.InvariantCulture, $"{t.Key} {t.Clocks}"))
            + (t.Derived ? T(" (déduit)") : string.Empty)));

        Line(T("Fiche mémoire (MAUS)"));
        if (report.Clocks is { } clocks)
        {
            Line(T("Horloges : FCLK {0} · UCLK {1} · MCLK {2} ({3})", Mhz(clocks.FclkMhz), Mhz(clocks.UclkMhz), Mhz(clocks.MclkMhz), clocks.UclkMode ?? "?"));
            Line(T("Tensions : SoC {0} · VDDP {1} · VDDG IOD {2} · VDDG CCD {3}", Volts(clocks.SocVolts), Volts(clocks.VddpVolts), Volts(clocks.VddgIodVolts), Volts(clocks.VddgCcdVolts))
                + (clocks.VddMiscVolts is { } misc ? " · VDD MISC " + Volts(misc) : string.Empty));
        }

        if (report.Live is { } live)
        {
            Line();
            Line(T("Timings réels ({0}, {1} MT/s, canaux {2}) :", live.TypeName, live.SpeedMts, string.Join(", ", live.Channels.Select(c => (char)('A' + c)))));
            Line((live.Settings is { BankGroupSwap: { } bgs, BankGroupSwapAlt: { } bgsAlt }
                ? T("Réglages : GDM {0} · commande {1} · Power Down {2} · BGS {3} · BGS Alt {4} · rafraîchissement {5}",
                    OnOff(live.Settings.GearDownMode), live.Settings.Command2T ? "2T" : "1T", OnOff(live.Settings.PowerDown),
                    OnOff(bgs), OnOff(bgsAlt), live.Settings.RefreshMode)
                : T("Réglages : GDM {0} · commande {1} · Power Down {2} · rafraîchissement {3}",
                    OnOff(live.Settings.GearDownMode), live.Settings.Command2T ? "2T" : "1T", OnOff(live.Settings.PowerDown), live.Settings.RefreshMode))
                + (live.BankHashing is { } hashing ? " · Bank hashing " + OnOff(hashing) : string.Empty)
                + (live.Nitro is { } nitro ? " · Nitro " + nitro : string.Empty));
            foreach (var group in Enum.GetValues<TimingGroup>())
            {
                Line(T("{0} : {1}", GroupName(group), Timings(live.Timings.Where(t => t.Group == group))));
            }

            if (ChannelDifferences(live) is { } differences)
            {
                Line(differences);
            }
        }

        if (report.Intel is { } intel)
        {
            Line();
            Line(T("Contrôleur Intel : {0}", T(intel.Family)));
            Line(IntelClocks(intel));
            if (intel.Clocks.FirstOrDefault(c => c.Key == "DCLK") is { ReferenceMhz: { } reference } dclk)
            {
                // Valeurs brutes, pour qu'un écart signalé puisse être compris (voir IntelMemoryController.CheckClock).
                Line(T("Registre de l'horloge mémoire : rapport {0} × {1} MHz · vitesse déclarée par Windows : {2}", dclk.Ratio,
                    reference.ToString("0.##", CultureInfo.InvariantCulture),
                    intel.WindowsSpeedMts is { } windows ? T("{0} MT/s", windows) : T("inconnue")));
            }

            Line(IntelSettings(intel));
            foreach (var channel in intel.ChannelsDiffer ? intel.PerChannel : intel.PerChannel.Take(1))
            {
                if (intel.ChannelsDiffer)
                {
                    Line(T("Canal {0} :", channel.Channel));
                }

                foreach (var group in Enum.GetValues<TimingGroup>())
                {
                    var timings = channel.Timings.Where(t => t.Group == group).ToList();
                    if (timings.Count > 0)
                    {
                        Line(T("{0} : {1}", GroupName(group), Timings(timings)));
                    }
                }
            }
        }

        foreach (var module in report.Modules)
        {
            Line();
            Line(T("Barrette {0} : {1} {2}, {3} {4}, {5}", module.Slot + 1, module.ModuleManufacturer ?? "?", module.PartNumber,
                module.CapacityText, module.MemoryType, module.ModuleType));
            if (module.TemperatureC is { } celsius)
            {
                Line(T("Température : {0} °C", celsius.ToString("0.##", CultureInfo.InvariantCulture)));
            }

            if (module.Supply is { } supply)
            {
                Line(T("Tensions réglées dans la barrette : VDD {0} · VDDQ {1} · VPP {2}",
                    RailText(supply.Vdd, CultureInfo.InvariantCulture), RailText(supply.Vddq, CultureInfo.InvariantCulture), RailText(supply.Vpp, CultureInfo.InvariantCulture)));
            }

            Line(T("Puces : {0} ({1}), {2}, {3} groupes de {4} banques", DramChip.MakerAndDie(module) ?? "?", module.Organization, module.FirstPageOnly ? "?" : module.Ecc ? "ECC" : T("sans ECC"), module.BankGroups, module.BanksPerGroup));
            foreach (var profile in module.Profiles)
            {
                Line(T("  {0} : {1} MT/s, {2}{3}", ProfileName(profile), profile.SpeedMts, profile.Summary, profile.Vdd is { } v ? string.Create(CultureInfo.InvariantCulture, $", {v:0.00} V") : string.Empty));
                Line("    " + Timings(profile.Timings));
            }
        }

        foreach (var note in report.Notes)
        {
            Line();
            Line("• " + note);
        }

        return text.ToString();
    }

    /// <summary>Horloges du contrôleur Intel sur une ligne : « Horloge mémoire 1733 MHz (3467 MT/s) · ring 4300 MHz (800 à 4300) ».</summary>
    public static string IntelClocks(IntelMemoryReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var parts = new List<string>();
        foreach (var clock in report.Clocks)
        {
            parts.Add(clock.Key switch
            {
                "DCLK" => T("Horloge mémoire {0} ({1} MT/s)", Mhz(clock.Mhz), (clock.Mhz * 2).ToString("0", CultureInfo.InvariantCulture)),
                "RING" => T("Ring {0}", Mhz(clock.Mhz)) + (report.RingMinMhz is { } min && report.RingMaxMhz is { } max ? T(" (plage {0} à {1})", Mhz(min), Mhz(max)) : string.Empty),
                "SA" => T("Agent système {0}", Mhz(clock.Mhz)),
                _ => $"{clock.Key} {Mhz(clock.Mhz)}",
            });
        }

        if (!report.Clocks.Any(c => c.Key == "RING") && report.RingMaxMhz is { } ringMax)
        {
            parts.Add(T("Ring : plage {0} à {1}", Mhz(report.RingMinMhz), Mhz(ringMax)));
        }

        return parts.Count > 0 ? string.Join(" · ", parts) : T("Horloges du contrôleur illisibles");
    }

    /// <summary>Réglages du contrôleur Intel sur une ligne : « DDR4 · canaux A, B · commande 2N ».</summary>
    public static string IntelSettings(IntelMemoryReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var parts = new List<string>();
        if (report.MemoryType is { } type)
        {
            parts.Add(report.DclkMhz is { } dclk ? string.Create(CultureInfo.InvariantCulture, $"{type}-{dclk * 2:0}") : type);
        }

        parts.Add(T("canaux {0}", string.Join(", ", report.Channels)));
        foreach (var setting in report.Settings)
        {
            parts.Add(setting.Key switch
            {
                "CommandRate" => T("commande {0}", setting.Value),
                "Gear" => T("mode {0}", setting.Value),
                _ => $"{setting.Key} {setting.Value}",
            });
        }

        return string.Join(" · ", parts);
    }

    /// <summary>Résumé d'un profil sur une ligne : « 3200 MT/s · 16-18-18-36 · 1.35 V ».</summary>
    public static string ProfileSummary(SpdProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return string.Create(CultureInfo.InvariantCulture, $"{profile.SpeedMts} MT/s · {profile.Summary}")
        + (profile.Vdd is { } vdd ? string.Create(CultureInfo.InvariantCulture, $" · {vdd:0.00} V") : string.Empty);
    }

    /// <summary>
    /// Puce SPD de la barrette de rang <paramref name="index"/> parmi celles que Windows décrit, dans leur ordre
    /// (<paramref name="partNumbers"/> : leurs références). Même référence d'abord (le BIOS recopie celle de la puce), au même rang
    /// parmi les barrettes de cette référence ; sinon, pour une référence absente ou écrite autrement, même rang dans la liste.
    /// <c>null</c> dès qu'il manque une puce qui fausserait ce rang, ou si la puce trouvée porte la référence d'une autre barrette :
    /// mieux vaut « non lu » que la puce d'une autre.
    /// </summary>
    public static SpdModule? MatchModule(IReadOnlyList<SpdModule> modules, IReadOnlyList<string?> partNumbers, int index)
    {
        ArgumentNullException.ThrowIfNull(modules);
        ArgumentNullException.ThrowIfNull(partNumbers);

        static bool Same(string? one, string? other) => string.Equals(one?.Trim(), other?.Trim(), StringComparison.OrdinalIgnoreCase);

        var part = index < partNumbers.Count ? partNumbers[index] : null;
        if (!string.IsNullOrWhiteSpace(part))
        {
            var byPart = modules.Where(m => Same(m.PartNumber, part)).OrderBy(m => m.Slot).ToList();
            if (byPart.Count > 0)
            {
                return byPart.Count < partNumbers.Count(p => Same(p, part)) ? null : byPart[partNumbers.Take(index).Count(p => Same(p, part))];
            }
        }

        if (index >= modules.Count || modules.Count < partNumbers.Count)
        {
            return null;
        }

        var byRank = modules.OrderBy(m => m.Slot).ElementAt(index);
        return !string.IsNullOrWhiteSpace(byRank.PartNumber) && partNumbers.Any(p => Same(p, byRank.PartNumber)) ? null : byRank;
    }

    public static string GroupName(TimingGroup group) => group switch
    {
        TimingGroup.Primary => T("Primaires"),
        TimingGroup.Secondary => T("Secondaires"),
        _ => T("Tertiaires"),
    };

    public static string ProfileName(SpdProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.Kind switch
    {
        ProfileKind.Jedec => T("JEDEC (standard)"),
        ProfileKind.Xmp => T("XMP {0} n° {1}", profile.Version ?? string.Empty, profile.Number) + (profile.Name is { } name ? $" « {name} »" : string.Empty),
        _ => T("EXPO n° {0}", profile.Number),
    };
    }

    public static string OnOff(bool value) => value ? T("activé") : T("désactivé");

    public static string Mhz(double? value) => value is { } v ? v.ToString("0", CultureInfo.InvariantCulture) + " MHz" : "?";

    /// <summary>« 1.430 V », ou « 1.100 V ou 1.400 V » quand le code lu a deux sens.</summary>
    public static string RailText(SupplyRail rail, IFormatProvider culture)
    {
        ArgumentNullException.ThrowIfNull(rail);
        return rail.OrVolts is { } other ? T("{0} ou {1}", VoltsIn(rail.Volts, culture), VoltsIn(other, culture)) : VoltsIn(rail.Volts, culture);
    }

    public static string Volts(double? value) => VoltsIn(value, CultureInfo.InvariantCulture);

    /// <summary>Tension à trois décimales : point dans la fiche à copier, séparateur de l'utilisateur à l'écran.</summary>
    public static string VoltsIn(double? value, IFormatProvider culture) => value is { } v ? v.ToString("0.000", culture) + " V" : "?";

}

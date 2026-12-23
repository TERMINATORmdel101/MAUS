using System.Globalization;
using Maus.Core.Hardware;
using Maus.Core.Platform;
using Maus.Core.Workshop;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Modules.M16Workshop;

/// <summary>
/// Module 16 — Atelier matériel : identité du processeur, tensions de la RAM, seuils de la carte graphique,
/// usure de la batterie et virtualisation, comparés aux seuils de sécurité. Lecture seule, sans pilote.
/// </summary>
public sealed class WorkshopModule : IAuditModule
{
    internal const string VirtualizationQuery = "SELECT VirtualizationFirmwareEnabled FROM Win32_Processor";
    internal const string HypervisorQuery = "SELECT HypervisorPresent FROM Win32_ComputerSystem";

    private static readonly Lazy<SafetyLimits> Limits = new(SafetyLimits.Load);

    private readonly ICpuIdSource _cpuId;
    private readonly INvmlSource _nvml;

    public WorkshopModule()
        : this(new X86CpuIdSource(), new WindowsNvmlSource())
    {
    }

    internal WorkshopModule(ICpuIdSource cpuId, INvmlSource nvml)
    {
        _cpuId = cpuId;
        _nvml = nvml;
    }

    public string Id => "M16";

    public string Title => T("Atelier matériel");

    public int Order => 160;

    public Task<IReadOnlyList<Finding>> DetectAsync(AuditContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        // Seulement ce que ce module montre : carte mère et disques restent à l'inventaire complet de l'Atelier et au Module 11.
        var cpu = HardwareInventoryReader.ReadCpu(context.Cim, _cpuId);
        var limits = Limits.Value;
        var findings = new List<Finding> { DescribeCpu(cpu, limits) };
        findings.Add(DetectVirtualization(context.Cim, cpu));
        findings.AddRange(DetectMemoryVoltage(HardwareInventoryReader.ReadMemory(context.Cim), limits));
        cancellationToken.ThrowIfCancellationRequested();

        var index = 0;
        foreach (var gpu in HardwareInventoryReader.ReadGpus(context, _nvml).Where(g => g.Nvidia is not null))
        {
            findings.Add(DetectGpuTemperature(gpu, index, limits));
            findings.Add(DetectGpuPowerLimit(gpu, index));
            index++;
        }

        findings.AddRange(DetectBatteries(context));
        return Task.FromResult<IReadOnlyList<Finding>>(findings);
    }

    private static Finding DescribeCpu(CpuIdentity cpu, SafetyLimits limits)
    {
        var limit = limits.ForCpu(cpu.Name);
        var details = new List<string>();
        if (cpu.Cores > 0)
        {
            details.Add(T("{0} cœurs, {1} threads", cpu.Cores, cpu.Threads));
        }

        if (cpu.BaseClockMhz > 0)
        {
            details.Add(T("{0} MHz de base", cpu.BaseClockMhz));
        }

        if (cpu.Hybrid)
        {
            details.Add(T("architecture hybride (cœurs performance et efficacité)"));
        }

        if (cpu.InstructionSets.Count > 0)
        {
            details.Add(string.Join(", ", cpu.InstructionSets.Where(s => s is "AVX2" or "AVX-512" or "SHA" or "AES")));
        }

        return new Finding
        {
            Id = "M16.cpu",
            Title = cpu.Name,
            Category = T("Processeur"),
            Status = FindingStatus.Info,
            Current = string.Join(" · ", details.Where(d => d.Length > 0)),
            Expected = limit is null ? null : T("température maximale prévue par le fabricant : {0} °C", limit.MaxC),
            Explanation = T("Identité lue directement dans le processeur (instruction CPUID) : elle ne dépend ni de Windows ni du BIOS.") +
                          (limit is null ? string.Empty : " " + T("Source du seuil de température : {0}.", T(limit.Source))),
            Advice = T("La tension et la température réelles du processeur ne se lisent qu'avec un pilote : MAUS ne les invente pas."),
        };
    }

    private static Finding DetectVirtualization(ICimReader cim, CpuIdentity cpu)
    {
        const string id = "M16.virtualization";
        var title = T("Virtualisation du processeur (VT-x / AMD-V)");
        bool? enabled;
        try
        {
            var hypervisor = cim.Query(HypervisorQuery) is { Count: > 0 } system ? system[0].GetBool("HypervisorPresent") : null;
            var firmware = cim.Query(VirtualizationQuery) is { Count: > 0 } cpus ? cpus[0].GetBool("VirtualizationFirmwareEnabled") : null;
            enabled = hypervisor == true ? true : firmware;
        }
        catch (Exception ex) when (ex is MausAccessDeniedException or DataSourceUnavailableException)
        {
            enabled = null;
        }

        // Un hyperviseur en marche masque la virtualisation dans CPUID : ce silence ne prouve rien tant qu'il tourne.
        if (!cpu.VirtualizationCapable && enabled != true)
        {
            return Finding.Unknown(id, title, T("Le processeur n'annonce pas la virtualisation, ou elle n'a pas pu être lue."), T("Processeur"));
        }

        return enabled is null
            ? Finding.Unknown(id, title, T("État de la virtualisation illisible."), T("Processeur"))
            : new Finding
            {
                Id = id,
                Title = title,
                Category = T("Processeur"),
                Status = enabled.Value ? FindingStatus.Ok : FindingStatus.Info,
                Current = enabled.Value ? T("activée") : T("désactivée dans le BIOS"),
                Expected = T("au choix"),
                Explanation = T("La virtualisation sert au Bac à sable Windows, à WSL2, aux machines virtuelles et à certaines protections de Windows (intégrité de la mémoire, voir Module 13)."),
                Advice = enabled.Value ? null : T("Pour l'activer : BIOS, option « Intel Virtualization Technology » ou « SVM Mode » (jamais modifié par MAUS)."),
            };
    }

    private static IEnumerable<Finding> DetectMemoryVoltage(IReadOnlyList<MemoryModuleInfo> modules, SafetyLimits limits)
    {
        var measured = modules.Where(m => m.ConfiguredMillivolts is not null).ToList();
        if (modules.Count == 0)
        {
            yield break;
        }

        const string id = "M16.memory-voltage";
        var title = T("Tension de la mémoire vive");
        if (measured.Count == 0)
        {
            yield return Finding.Unknown(id, title, T("Le BIOS n'indique pas la tension des barrettes (SMBIOS)."), T("Mémoire vive"));
            yield break;
        }

        var worst = measured.MaxBy(m => m.ConfiguredMillivolts)!;
        var limit = limits.ForMemory(worst.Generation);
        var volts = Volts(worst.ConfiguredMillivolts!.Value);
        if (limit is null)
        {
            yield return new Finding
            {
                Id = id,
                Title = title,
                Category = T("Mémoire vive"),
                Status = FindingStatus.Info,
                Current = volts,
                Explanation = T("Type de mémoire sans seuil connu dans le catalogue de MAUS."),
            };
            yield break;
        }

        var level = SafetyRules.MemoryVoltage(worst.ConfiguredMillivolts.Value, limit);
        var severity = level switch
        {
            SafetyLevel.Dangerous => Severity.High,
            SafetyLevel.Elevated => Severity.Medium,
            _ => Severity.Info,
        };
        yield return new Finding
        {
            Id = id,
            Title = title,
            Category = T("Mémoire vive"),

            // Valeur déclarée par le BIOS, jamais mesurée : sous le repère, elle informe, sans rien déclarer conforme.
            Status = level == SafetyLevel.Normal ? FindingStatus.Info : FindingStatusExtensions.ForDeviation(severity),
            Severity = severity,
            Current = T("{0} (DDR{1}, {2})", volts, limit.Generation, worst.Slot),
            Expected = T("{0} nominal ; repère : {1} au plus", Volts(limit.NominalMv), Volts(limit.ElevatedAboveMv)),
            Explanation = level switch
            {
                SafetyLevel.Dangerous => T("Cette tension dépasse le maximum absolu de la norme : risque d'usure prématurée des barrettes et d'instabilité."),
                SafetyLevel.Elevated => T("Cette tension dépasse le repère publié ci-dessous : c'est souvent le signe d'un overclocking manuel, ou d'un kit très rapide. Surveillez la stabilité et la température."),
                _ => T("Tension déclarée par le BIOS : MAUS ne la mesure pas. Cette valeur ne dépasse pas le repère publié, mais elle ne prouve pas la tension réelle."),
            } + " " + T("Source : {0}", T(limit.Source)),
            Advice = level switch
            {
                SafetyLevel.Normal => null,

                // Certains kits sont vendus au-dessus du repère : le profil d'origine est alors peut-être déjà actif.
                SafetyLevel.Elevated => T("Comparez cette tension à celle inscrite sur la barrette ou sur la fiche du kit. Si elle correspond, c'est celle prévue par le fabricant. Si elle est plus haute, revenez au profil XMP/EXPO dans le BIOS (voir Module 10), puis lancez le test de la RAM de l'atelier pour vérifier la stabilité."),
                _ => T("Revenez au profil XMP/EXPO d'origine dans le BIOS (voir Module 10), puis lancez le test de la RAM de l'atelier pour vérifier la stabilité."),
            },
        };
    }

    /// <summary>En dessous, la carte est considérée au repos (choisi par MAUS, annoncé par ThresholdNotes).</summary>
    internal const int GpuIdlePercent = 20;

    private static Finding DetectGpuTemperature(GpuIdentity gpu, int index, SafetyLimits limits)
    {
        var state = gpu.Nvidia!;
        var id = string.Create(CultureInfo.InvariantCulture, $"M16.gpu-temperature.{index}");
        var title = T("Température de {0}", gpu.Info.Name);
        if (state.TemperatureC is not { } temperature)
        {
            return Finding.Unknown(id, title, T("Température non fournie par la carte."), T("Carte graphique"));
        }

        var thresholds = new List<string>();
        if (state.SlowdownTemperatureC is { } slowdown)
        {
            thresholds.Add(T("ralentit à {0} °C", slowdown));
        }

        if (state.ShutdownTemperatureC is { } shutdown)
        {
            thresholds.Add(T("s'éteint à {0} °C", shutdown));
        }

        var nearLimit = state.SlowdownTemperatureC is { } limit && temperature >= limit - limits.GpuIdleHotMarginC;
        var hot = nearLimit && state.UtilizationPercent < GpuIdlePercent;

        // Sans seuil, ou près du seuil sans savoir si la carte est au repos, rien n'est comparé : ni vert ni écart.
        var notJudged = state.SlowdownTemperatureC is null || (nearLimit && state.UtilizationPercent is null);
        return new Finding
        {
            Id = id,
            Title = title,
            Category = T("Carte graphique"),
            MeasuredItem = gpu.Info.Name,
            Status = hot ? FindingStatusExtensions.ForDeviation(Severity.Medium) : notJudged ? FindingStatus.Info : FindingStatus.Ok,
            Severity = hot ? Severity.Medium : Severity.Info,
            Current = state.UtilizationPercent is { } utilization ? T("{0} °C (utilisation {1} %)", temperature, utilization) : T("{0} °C", temperature),
            Expected = thresholds.Count == 0 ? null : T("seuils donnés par la carte : {0}", string.Join(", ", thresholds)),
            Explanation = state.SlowdownTemperatureC is null
                ? T("La carte ne donne pas son seuil de ralentissement : MAUS montre la température sans la juger.")
                : T("Les seuils viennent de la carte elle-même (NVML, pilote NVIDIA) : au-delà, elle baisse ses fréquences, puis s'éteint pour se protéger.")
                    + (notJudged ? " " + T("La carte ne donne pas son utilisation : MAUS ne sait pas si elle est au repos.") : string.Empty),
            Advice = hot
                ? T("Au repos, la carte est déjà proche de son seuil de ralentissement : dépoussiérez-la, vérifiez que ses ventilateurs tournent et que le boîtier est bien aéré.")
                : null,
        };
    }

    private static Finding DetectGpuPowerLimit(GpuIdentity gpu, int index)
    {
        var state = gpu.Nvidia!;
        var id = string.Create(CultureInfo.InvariantCulture, $"M16.gpu-power.{index}");
        var title = T("Limite de puissance de {0}", gpu.Info.Name);
        if (state.PowerLimitWatts is not { } applied || state.DefaultPowerLimitWatts is not { } standard || standard <= 0)
        {
            return Finding.Unknown(id, title, T("Limite de puissance non fournie par la carte."), T("Carte graphique"));
        }

        var ratio = applied / standard;
        var current = T("{0:0} W appliqués, {1:0} W par défaut", applied, standard);
        var (status, explanation) = ratio switch
        {
            > 1.02 => (FindingStatus.Info, T("La limite de puissance est au-dessus de la valeur d'origine ({0:0} % de plus) : cela peut venir d'un overclocking. La carte peut alors chauffer et consommer davantage.", (ratio - 1) * 100)),
            < 0.9 => (FindingStatus.Info, T("La carte est limitée à {0:0} % de sa puissance d'origine (réglage d'économie, portable, ou sous-cadençage volontaire).", ratio * 100)),
            _ => (FindingStatus.Ok, T("La carte utilise sa limite de puissance d'origine.")),
        };
        return new Finding
        {
            Id = id,
            Title = title,
            Category = T("Carte graphique"),
            MeasuredItem = gpu.Info.Name,
            Status = status,
            Current = current + (state.PowerWatts is { } now ? " · " + T("{0:0} W en ce moment", now) : string.Empty),
            Expected = state.MaxPowerLimitWatts is { } max ? T("maximum autorisé par la carte : {0:0} W", max) : null,
            Explanation = explanation,
        };
    }

    /// <summary>
    /// Un constat par batterie. Un portable dont Windows annonce la batterie sans décrire sa capacité, ou ne dit pas s'il en a une :
    /// « indéterminé », pas de silence. Un portable sans batterie (Windows répond qu'il n'y en a pas) n'a rien à dire.
    /// Sur un PC fixe, la « batterie » annoncée est un onduleur (même lecture que le Module 5) : rien n'est attendu de lui ici.
    /// </summary>
    private static IEnumerable<Finding> DetectBatteries(AuditContext context)
    {
        var batteries = HardwareInventoryReader.ReadBatteries(context.Cim);
        if (batteries.Count > 0 || context.Hardware is not { IsLaptop: true })
        {
            return batteries.Select(DetectBattery);
        }

        var id = BatteryId(0);
        var title = T("Usure de la batterie");
        try
        {
            // Le profil du PC ne distingue pas « aucune batterie » de « pas de réponse » : la question est reposée ici.
            if (!context.Hardware.HasBattery && context.Cim.Query(HardwareProfileBuilder.BatteryQuery).Count == 0)
            {
                return [];
            }
        }
        catch (MausAccessDeniedException)
        {
            return [Finding.AdminRequired(id, title, T("Batterie"))];
        }
        catch (DataSourceUnavailableException)
        {
            return [Finding.Unknown(id, title, T("Windows n'a pas répondu : MAUS ne sait pas si ce PC a une batterie."), T("Batterie"))];
        }

        try
        {
            _ = context.Cim.QueryNeverEmpty(HardwareInventoryReader.BatteryStaticQuery, CimScopes.Wmi);
        }
        catch (MausAccessDeniedException)
        {
            return [Finding.AdminRequired(id, title, T("Batterie"))];
        }
        catch (DataSourceUnavailableException)
        {
            // Même réponse que ci-dessous : la capacité n'est pas lue.
        }

        return [Finding.Unknown(id, title, T("Windows annonce une batterie, mais sa capacité n'a pas pu être lue."), T("Batterie"))];
    }

    private static string BatteryId(int index) => string.Create(CultureInfo.InvariantCulture, $"M16.battery.{index}");

    /// <summary>
    /// Capacité restante de la batterie, sans jugement : aucun seuil d'usure général n'est publié pour les PC (les « 80 % »
    /// souvent cités sont une règle empirique ou une donnée propre à un fabricant ; recherche du 27/10/2026). Pas de source,
    /// pas d'alarme (principe 7).
    /// </summary>
    private static Finding DetectBattery(BatteryIdentity battery, int index)
    {
        var id = BatteryId(index);
        var title = T("Usure de la batterie");
        if (battery.HealthPercent is not { } health)
        {
            return Finding.Unknown(id, title, T("Capacités de la batterie illisibles."), T("Batterie"));
        }

        return new Finding
        {
            Id = id,
            Title = title,
            Category = T("Batterie"),
            Status = FindingStatus.Info,
            Severity = Severity.Info,
            Measures = new Dictionary<string, double> { [Maus.Core.Workshop.MeasureHistory.Health] = health },
            Current = T("{0} % de la capacité d'origine ({1} / {2} mWh)", health, battery.FullChargeCapacityMwh, battery.DesignCapacityMwh)
                + (battery.CycleCount is { } cycles ? T(", {0} cycles de charge", cycles) : string.Empty),
            Explanation = T("Une batterie perd de la capacité avec les cycles de charge et la chaleur : l'autonomie baisse d'autant. Aucun seuil d'usure n'est publié de façon générale pour les PC : MAUS donne la valeur sans la juger."),
            Advice = T("La carte « Batterie » (Atelier > Mon PC) montre la capacité passée, à partir de la date où commencent les données que Windows garde. Si le PC s'éteint sans prévenir ou que l'autonomie ne vous suffit plus, faites remplacer la batterie (pièce d'origine ou compatible de qualité)."),
            SettingsPage = "ms-settings:batterysaver",
        };
    }

    private static string Volts(int millivolts) => (millivolts / 1000.0).ToString("0.00 V", Culture);
}

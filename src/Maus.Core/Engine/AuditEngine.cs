using System.Diagnostics;
using System.Reflection;
using Maus.Core.Diagnostics;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Engine;

/// <summary>Exécute la détection de tous les modules, sans jamais écrire sur le système.</summary>
public sealed class AuditEngine
{
    public AuditEngine(IEnumerable<IAuditModule> modules)
    {
        Modules = modules.OrderBy(m => m.Order).ThenBy(m => m.Id, StringComparer.Ordinal).ToList();
    }

    public IReadOnlyList<IAuditModule> Modules { get; }

    /// <summary>Modules intégrés, trouvés par réflexion : ajouter un module ne demande aucune inscription manuelle.</summary>
    public static AuditEngine CreateWithBuiltInModules() => new(DiscoverModules(typeof(IAuditModule).Assembly));

    public static IEnumerable<IAuditModule> DiscoverModules(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IAuditModule).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null)
            .Select(t => (IAuditModule)Activator.CreateInstance(t)!);
    }

    public async Task<IReadOnlyList<ModuleResult>> RunAsync(
        AuditContext context,
        IProgress<ModuleResult>? progress = null,
        int maxParallelism = 4,
        IReadOnlyCollection<string>? skip = null,
        CancellationToken cancellationToken = default)
    {
        using var gate = new SemaphoreSlim(maxParallelism);
        var tasks = Modules.Select(async module =>
        {
            // Module que l'utilisateur a décoché : compté comme non vérifié (score partiel, famille grise), jamais comme conforme.
            if (skip?.Contains(module.Id, StringComparer.Ordinal) == true)
            {
                var skipped = new ModuleResult(module.Id, module.Title, [], TimeSpan.Zero, T("Module non choisi pour cet audit."), NotChosen: true);
                progress?.Report(skipped);
                return skipped;
            }

            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var result = await RunModuleAsync(module, context, cancellationToken).ConfigureAwait(false);
                progress?.Report(result);
                return result;
            }
            finally
            {
                gate.Release();
            }
        }).ToList();

        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        return results;
    }

    public static async Task<ModuleResult> RunModuleAsync(IAuditModule module, AuditContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(module);

        var stopwatch = Stopwatch.StartNew();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(module.Timeout);
        try
        {
            // Task.Run isole les modules qui bloquent (WMI, COM) du thread appelant.
            var findings = await Task.Run(() => module.DetectAsync(context, timeout.Token), timeout.Token)
                .WaitAsync(module.Timeout, cancellationToken)
                .ConfigureAwait(false);
            if (context.IsElevated)
            {
                findings = [.. findings.Select(f => f.ReadWithRights())];
            }

            return Preferences.Acknowledgements.Apply(new ModuleResult(module.Id, module.Title, findings, stopwatch.Elapsed), context.Preferences);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            Breadcrumbs.Add("audit : " + module.Id + ", délai dépassé");
            return new ModuleResult(module.Id, module.Title, [], stopwatch.Elapsed, T("Délai dépassé ({0:0} s).", module.Timeout.TotalSeconds));
        }
        catch (Exception ex)
        {
            // L'écran ne montre que le message : le type de l'erreur et l'endroit vont dans le journal de diagnostic.
            Breadcrumbs.Add("audit : " + module.Id + " a échoué (" + ex.GetType().Name + ")");
            CrashLog.Write(ex, "audit du module " + module.Id);
            return new ModuleResult(module.Id, module.Title, [], stopwatch.Elapsed, T("Erreur inattendue : {0}", ex.Message));
        }
    }
}

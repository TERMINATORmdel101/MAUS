using Maus.Core.Fixes;
using Maus.Core.Hardware;
using Maus.Core.Platform;
using Microsoft.Win32;

namespace Maus.Core.Tests;

/// <summary>Registre en mémoire : clé « HKLM\chemin » ou « HKCU\chemin », puis nom de valeur.</summary>
public sealed class FakeRegistry : IRegistryReader, IRegistryWriter
{
    private readonly Dictionary<string, Dictionary<string, object?>> _keys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, RegistryValueKind> _kinds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _denied = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _writeDenied = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _writeIgnored = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Exception> _writeFailures = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Écritures reçues, dans l'ordre (« set HKCU\chemin\nom=valeur », « delete … »).</summary>
    public List<string> Writes { get; } = [];

    /// <summary>Refuse l'écriture sous cette clé (droits insuffisants).</summary>
    public FakeRegistry DenyWrite(RegistryHive hive, string path)
    {
        _writeDenied.Add(KeyOf(hive, path));
        return this;
    }

    /// <summary>Fait échouer l'écriture sous cette clé avec une erreur Windows imprévue (clé en cours de suppression…).</summary>
    public FakeRegistry FailWrite(RegistryHive hive, string path, Exception exception)
    {
        _writeFailures[KeyOf(hive, path)] = exception;
        return this;
    }

    /// <summary>Lève un refus d'écriture posé par <see cref="DenyWrite"/>.</summary>
    public FakeRegistry AllowWrite(RegistryHive hive, string path)
    {
        _writeDenied.Remove(KeyOf(hive, path));
        return this;
    }

    /// <summary>Appelé après chaque écriture réussie (pour changer les refus en cours de route).</summary>
    public Action<RegistryHive, string>? AfterWrite { get; set; }

    /// <summary>Accepte l'écriture sans la garder, comme une valeur aussitôt réécrite par Windows.</summary>
    public FakeRegistry IgnoreWrites(RegistryHive hive, string path)
    {
        _writeIgnored.Add(KeyOf(hive, path));
        return this;
    }

    public FakeRegistry SetTyped(RegistryHive hive, string path, string name, object value, RegistryValueKind kind)
    {
        Set(hive, path, name, value);
        _kinds[KeyOf(hive, path) + "|" + name] = kind;
        return this;
    }

    /// <summary>Crée une clé vide (une clé qui existe déjà reste telle quelle).</summary>
    public FakeRegistry EnsureKey(RegistryHive hive, string path)
    {
        if (!_keys.ContainsKey(KeyOf(hive, path)))
        {
            _keys[KeyOf(hive, path)] = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        }

        return this;
    }

    /// <summary>État complet du registre (clés, valeurs et types), à comparer avant et après un aller-retour.</summary>
    public IReadOnlyList<string> Snapshot()
    {
        static string Text(object? value) => value switch
        {
            string[] list => string.Join('|', list),
            byte[] bytes => Convert.ToHexString(bytes),
            _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "(nul)",
        };

        var lines = new List<string>();
        foreach (var (key, values) in _keys)
        {
            lines.Add(key.ToUpperInvariant() + @"\");
            foreach (var (name, value) in values)
            {
                var kind = value is null ? "?" : KindOf(key, name, value).ToString();
                lines.Add($@"{key.ToUpperInvariant()}\{name.ToUpperInvariant()} [{kind}] = {Text(value)}");
            }
        }

        lines.Sort(StringComparer.Ordinal);
        return lines;
    }

    private RegistryValueKind KindOf(string key, string name, object value) =>
        _kinds.TryGetValue(key + "|" + name, out var kind) ? kind : value switch
        {
            int => RegistryValueKind.DWord,
            long => RegistryValueKind.QWord,
            string[] => RegistryValueKind.MultiString,
            byte[] => RegistryValueKind.Binary,
            _ => RegistryValueKind.String,
        };

    public RegistryValueKind? GetValueKind(RegistryHive hive, string path, string name, RegistryView view = RegistryView.Registry64)
    {
        var value = GetValue(hive, path, name, view);
        if (value is null)
        {
            return null;
        }

        return KindOf(KeyOf(hive, path), name, value);
    }

    public void SetValue(RegistryHive hive, string path, string name, object value, RegistryValueKind kind)
    {
        ThrowIfWriteDenied(hive, path);
        Writes.Add($"set {KeyOf(hive, path)}\\{name}={RegistryReaderExtensions.Normalize(value)}");
        if (!_writeIgnored.Contains(KeyOf(hive, path)))
        {
            SetTyped(hive, path, name, value, kind);
        }

        AfterWrite?.Invoke(hive, path);
    }

    public void DeleteValue(RegistryHive hive, string path, string name)
    {
        ThrowIfWriteDenied(hive, path);
        Writes.Add($"delete {KeyOf(hive, path)}\\{name}");
        if (_keys.TryGetValue(KeyOf(hive, path), out var values))
        {
            values.Remove(name);
            _kinds.Remove(KeyOf(hive, path) + "|" + name);
        }
    }

    /// <summary>Comme le vrai (<c>WindowsRegistryWriterTests</c>), sauf un point : une clé créée au passage, sans valeur à elle, disparaît ici avec sa dernière sous-clé.</summary>
    public void DeleteKeyIfEmpty(RegistryHive hive, string path)
    {
        var key = KeyOf(hive, path);
        if (_keys.TryGetValue(key, out var values) && values.Count == 0 && GetSubKeyNames(hive, path).Count == 0)
        {
            _keys.Remove(key);
            Writes.Add($"delete-key {key}");
        }
    }

    private void ThrowIfWriteDenied(RegistryHive hive, string path)
    {
        if (_writeFailures.TryGetValue(KeyOf(hive, path), out var failure))
        {
            throw failure;
        }

        if (_writeDenied.Contains(KeyOf(hive, path)))
        {
            throw new MausAccessDeniedException("écriture refusée");
        }
    }

    public FakeRegistry Set(RegistryHive hive, string path, string name, object? value)
    {
        var key = KeyOf(hive, path);
        if (!_keys.TryGetValue(key, out var values))
        {
            values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            _keys[key] = values;
        }

        values[name] = value;
        _kinds.Remove(key + "|" + name);
        return this;
    }

    public FakeRegistry Deny(RegistryHive hive, string path)
    {
        _denied.Add(KeyOf(hive, path));
        return this;
    }

    public object? GetValue(RegistryHive hive, string path, string name, RegistryView view = RegistryView.Registry64)
    {
        ThrowIfDenied(hive, path);
        return _keys.TryGetValue(KeyOf(hive, path), out var values) ? values.GetValueOrDefault(name) : null;
    }

    public bool KeyExists(RegistryHive hive, string path, RegistryView view = RegistryView.Registry64)
    {
        ThrowIfDenied(hive, path);
        var prefix = KeyOf(hive, path);
        return _keys.Keys.Any(k => k.Equals(prefix, StringComparison.OrdinalIgnoreCase) || k.StartsWith(prefix + "\\", StringComparison.OrdinalIgnoreCase));
    }

    public IReadOnlyList<string> GetValueNames(RegistryHive hive, string path, RegistryView view = RegistryView.Registry64)
    {
        ThrowIfDenied(hive, path);
        return _keys.TryGetValue(KeyOf(hive, path), out var values) ? values.Keys.ToList() : [];
    }

    public IReadOnlyList<string> GetSubKeyNames(RegistryHive hive, string path, RegistryView view = RegistryView.Registry64)
    {
        ThrowIfDenied(hive, path);
        var prefix = KeyOf(hive, path) + "\\";
        return _keys.Keys
            .Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(k => k[prefix.Length..].Split('\\')[0])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void ThrowIfDenied(RegistryHive hive, string path)
    {
        if (_denied.Contains(KeyOf(hive, path)))
        {
            throw new MausAccessDeniedException("refusé");
        }
    }

    private static string KeyOf(RegistryHive hive, string path) =>
        (hive == RegistryHive.LocalMachine ? "HKLM\\" : "HKCU\\") + path.Trim('\\');
}

/// <summary>CIM en mémoire : réponses indexées par requête WQL exacte (et portée).</summary>
public sealed class FakeCim : ICimReader
{
    private readonly Dictionary<string, Func<IReadOnlyList<CimRow>>> _answers = new(StringComparer.OrdinalIgnoreCase);

    public FakeCim Answer(string wql, params Dictionary<string, object?>[] rows) => Answer(wql, CimScopes.Default, rows);

    public FakeCim Answer(string wql, string scope, params Dictionary<string, object?>[] rows)
    {
        _answers[$"{scope}|{wql}"] = () => rows.Select(r => new CimRow(r)).ToList();
        return this;
    }

    public FakeCim Throw(string wql, Exception exception, string scope = CimScopes.Default)
    {
        _answers[$"{scope}|{wql}"] = () => throw exception;
        return this;
    }

    /// <summary>Requêtes reçues, pour vérifier qu'un module interroge ce qu'il faut.</summary>
    public List<string> Received { get; } = [];

    /// <summary>Questions et méthodes sans réponse prévue. Elles rendent une liste vide, sans erreur : seul un essai qui lit cette liste les refuse (<c>PcImaginaire</c>).</summary>
    public System.Collections.Concurrent.ConcurrentQueue<string> Unanswered { get; } = new();

    public IReadOnlyList<CimRow> Query(string wql, string scope = CimScopes.Default)
    {
        Received.Add(wql);
        if (_answers.TryGetValue($"{scope}|{wql}", out var answer))
        {
            return answer();
        }

        Unanswered.Enqueue($"{wql} ({scope})");
        return [];
    }

    /// <summary>Méthodes appelées, pour vérifier qu'un module n'appelle que ce qu'il doit.</summary>
    public List<string> InvokedMethods { get; } = [];

    private readonly Dictionary<string, Func<IReadOnlyDictionary<string, object?>?, Dictionary<string, object?>?>> _methodAnswers = new(StringComparer.OrdinalIgnoreCase);

    public CimRow? InvokeMethod(string wql, string method, IReadOnlyDictionary<string, object?>? parameters = null, string scope = CimScopes.Default)
    {
        InvokedMethods.Add(method);
        if (_methodAnswers.TryGetValue($"{scope}|{wql}|{method}", out var byParameters))
        {
            return byParameters(parameters) is { } output ? new CimRow(output) : null;
        }

        if (_answers.TryGetValue($"{scope}|{wql}|{method}", out var answer))
        {
            return answer() is { Count: > 0 } rows ? rows[0] : null;
        }

        Unanswered.Enqueue($"{method} sur {wql} ({scope})");
        return null;
    }

    /// <summary>Réponse qui dépend des paramètres d'entrée de la méthode.</summary>
    public FakeCim AnswerMethod(string wql, string method, Func<IReadOnlyDictionary<string, object?>?, Dictionary<string, object?>?> answer, string scope = CimScopes.Default)
    {
        _methodAnswers[$"{scope}|{wql}|{method}"] = answer;
        return this;
    }

    public FakeCim AnswerMethod(string wql, string method, Dictionary<string, object?> outParams, string scope = CimScopes.Default)
    {
        _answers[$"{scope}|{wql}|{method}"] = () => [new CimRow(outParams)];
        return this;
    }
}

public sealed class FakeSystemParameters : ISystemParametersReader, ISystemParametersWriter
{
    /// <summary>Code SPI_SET* vers le code SPI_GET* correspondant.</summary>
    private static readonly Dictionary<uint, uint> SetToGet = new()
    {
        [SpiSet.DragFullWindows] = SpiGet.DragFullWindows,
        [SpiSet.FontSmoothing] = SpiGet.FontSmoothing,
        [SpiSet.ComboBoxAnimation] = SpiGet.ComboBoxAnimation,
        [SpiSet.ListBoxSmoothScrolling] = SpiGet.ListBoxSmoothScrolling,
        [SpiSet.MenuAnimation] = SpiGet.MenuAnimation,
        [SpiSet.SelectionFade] = SpiGet.SelectionFade,
        [SpiSet.TooltipAnimation] = SpiGet.TooltipAnimation,
        [SpiSet.CursorShadow] = SpiGet.CursorShadow,
        [SpiSet.DropShadow] = SpiGet.DropShadow,
        [SpiSet.ClientAreaAnimation] = SpiGet.ClientAreaAnimation,
    };

    public Dictionary<uint, bool?> Values { get; } = [];

    public bool? MinimizeAnimation { get; set; } = false;

    /// <summary>Windows refuse tout SPI_SET*.</summary>
    public bool RejectWrites { get; set; }

    /// <summary>Appels reçus (code SET, valeur, passage par uiParam).</summary>
    public List<(uint Action, bool Value, bool UiParam)> Writes { get; } = [];

    /// <summary>Paramètres demandés sans valeur prévue : lus comme illisibles, sans erreur (voir <see cref="FakeCim.Unanswered"/>).</summary>
    public System.Collections.Concurrent.ConcurrentQueue<uint> Unanswered { get; } = new();

    public bool? GetBool(uint action)
    {
        if (Values.TryGetValue(action, out var value))
        {
            return value;
        }

        Unanswered.Enqueue(action);
        return null;
    }

    public bool? GetMinimizeAnimation() => MinimizeAnimation;

    public bool SetBool(uint setAction, bool value, bool useUiParam)
    {
        Writes.Add((setAction, value, useUiParam));
        if (RejectWrites)
        {
            return false;
        }

        Values[SetToGet[setAction]] = value;
        return true;
    }

    public bool SetMinimizeAnimation(bool value)
    {
        if (RejectWrites)
        {
            return false;
        }

        MinimizeAnimation = value;
        return true;
    }
}

/// <summary>Restauration du système simulée : liste de points, protection activable.</summary>
public sealed class FakeSystemRestore : ISystemRestore
{
    public ProtectionState Protection { get; set; } = ProtectionState.Enabled;

    public List<RestorePointInfo> Points { get; } = [new RestorePointInfo(41, "Windows Update", null)];

    /// <summary>Simule la limite de 24 heures : l'appel réussit sans rien créer.</summary>
    public bool SilentlySkip { get; set; }

    /// <summary>Fréquence lue au moment de l'appel, pour vérifier que MAUS l'a bien mise à 0.</summary>
    public Func<SettingValue?>? FrequencyProbe { get; set; }

    public SettingValue? FrequencyDuringCreate { get; private set; }

    public int EnableCalls { get; private set; }

    public int CreateCalls { get; private set; }

    /// <summary>Erreur levée par la création, l'activation ou la lecture de la liste.</summary>
    public Exception? CreateFailure { get; set; }

    public Exception? EnableFailure { get; set; }

    public Exception? ListFailure { get; set; }

    /// <summary>La création attend ce signal : WMI qui ne répond plus.</summary>
    public ManualResetEventSlim? CreateHang { get; set; }

    public ProtectionState GetProtectionState(string drive) => Protection;

    public void EnableProtection(string drive)
    {
        EnableCalls++;
        if (EnableFailure is not null)
        {
            throw EnableFailure;
        }

        Protection = ProtectionState.Enabled;
    }

    public IReadOnlyList<RestorePointInfo> ListRestorePoints() => ListFailure is null ? Points.ToList() : throw ListFailure;

    public void CreateRestorePoint(string description)
    {
        CreateCalls++;
        FrequencyDuringCreate = FrequencyProbe?.Invoke();
        CreateHang?.Wait();
        if (CreateFailure is not null)
        {
            throw CreateFailure;
        }

        if (!SilentlySkip && Protection == ProtectionState.Enabled)
        {
            Points.Add(new RestorePointInfo(Points.Max(p => p.SequenceNumber) + 1, description, null));
        }
    }
}

/// <summary>Journal en mémoire, avec copie à chaque enregistrement (comme un fichier).</summary>
public sealed class InMemoryJournalStore : IJournalStore
{
    private readonly Dictionary<string, string> _sessions = [];

    public int SaveCount { get; private set; }

    public bool Unsafe { get; set; }

    /// <summary>À partir de quel enregistrement (1 = le premier) le journal lâche, et avec quelle erreur.</summary>
    public (int FromSave, Exception Failure)? FailsFrom { get; set; }

    /// <summary>Le journal ne lâche qu'une fois : l'enregistrement suivant réussit.</summary>
    public bool FailsOnce { get; set; }

    public void Save(JournalSession session)
    {
        if (Unsafe)
        {
            throw new JournalUnsafeException("dossier non sûr");
        }

        if (FailsFrom is { } failure && SaveCount + 1 >= failure.FromSave)
        {
            FailsFrom = FailsOnce ? null : FailsFrom;
            throw failure.Failure;
        }

        SaveCount++;
        _sessions[session.Id] = System.Text.Json.JsonSerializer.Serialize(session, FileJournalStore.JsonOptions);
    }

    public JournalSession? Load(string id) =>
        _sessions.TryGetValue(id, out var json) ? System.Text.Json.JsonSerializer.Deserialize<JournalSession>(json, FileJournalStore.JsonOptions) : null;

    public IReadOnlyList<JournalSession> List() => _sessions.Keys.Select(Load).OfType<JournalSession>().OrderByDescending(s => s.CreatedAt).ToList();
}

public sealed class FakeNotifier : ISettingChangeNotifier
{
    public int Broadcasts { get; private set; }

    public void Broadcast() => Broadcasts++;
}

/// <summary>
/// Tâches planifiées en mémoire, partagées avec les lignes du faux CIM : désactiver une tâche change son interrupteur
/// (« Settings.Enabled ») et son « State » (1 = désactivée, 3 = prête), et le prochain audit le voit. Comme Windows, une tâche
/// dont le programme tourne encore garde « State » = 4 (en cours), même désactivée.
/// </summary>
public sealed class FakeScheduledTasks(params Dictionary<string, object?>[] rows) : IScheduledTaskAccessor
{
    private const long Running = 4;

    public List<(string Path, string Name, bool Enabled)> Calls { get; } = [];

    public bool? IsEnabled(string taskPath, string taskName) =>
        Find(taskPath, taskName) is { } row ? WindowsScheduledTaskAccessor.IsEnabled(new Maus.Core.Platform.CimRow(row)) : null;

    public void SetEnabled(string taskPath, string taskName, bool enabled)
    {
        var row = Find(taskPath, taskName) ?? throw new InvalidOperationException("tâche absente");
        row["Settings"] = new Maus.Core.Platform.CimRow(new Dictionary<string, object?> { ["Enabled"] = enabled });
        if (Convert.ToInt64(row["State"], System.Globalization.CultureInfo.InvariantCulture) != Running)
        {
            row["State"] = enabled ? 3L : 1L;
        }

        Calls.Add((taskPath, taskName, enabled));
    }

    private Dictionary<string, object?>? Find(string path, string name) =>
        rows.FirstOrDefault(r => Equals(r["TaskPath"], path) && Equals(r["TaskName"], name));
}

/// <summary>Alimentation d'un test qui ne l'a pas prévue : la vraie ne doit jamais être touchée.</summary>
public sealed class ThrowingPowerAccessor : IPowerSchemeAccessor
{
    public Guid? GetActiveScheme() => throw new InvalidOperationException("Ce test n'a pas prévu de faux mode d'alimentation.");

    public bool SetActiveScheme(Guid scheme) => throw new InvalidOperationException("Ce test n'a pas prévu de faux mode d'alimentation.");
}

public static class TestFixContext
{
    public static FixContext Create(
        AuditContext audit,
        FakeRegistry registry,
        FakeSystemParameters? parameters = null,
        IJournalStore? journal = null,
        FakeSystemRestore? restore = null,
        FakeNotifier? notifier = null,
        bool elevatedAsAnotherUser = false,
        IPowerSchemeAccessor? power = null,
        Func<DateTimeOffset>? clock = null,
        IScheduledTaskAccessor? tasks = null,
        string? userSid = null)
    {
        parameters ??= (FakeSystemParameters)audit.SystemParameters;
        return new FixContext
        {
            Audit = audit,
            Settings = new SettingsAccessor(registry, registry, parameters, parameters, power ?? new ThrowingPowerAccessor(), tasks),
            Journal = journal ?? new InMemoryJournalStore(),
            SystemRestore = restore ?? new FakeSystemRestore(),
            Notifier = notifier ?? new FakeNotifier(),
            ElevatedAsAnotherUser = elevatedAsAnotherUser,
            UserSid = userSid,
            Clock = clock,
        };
    }
}

public sealed class FakeCommands : ICommandRunner
{
    private readonly Dictionary<string, CommandResult> _results = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Commandes sans réponse prévue : un module peut avaler l'erreur levée (voir <see cref="FakeCim.Unanswered"/>).</summary>
    public System.Collections.Concurrent.ConcurrentQueue<string> Unanswered { get; } = new();

    public FakeCommands Answer(string commandLine, string stdout, int exitCode = 0)
    {
        _results[commandLine] = new CommandResult(exitCode, stdout, string.Empty, false);
        return this;
    }

    public Task<CommandResult> RunAsync(string executable, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var line = $"{executable} {string.Join(' ', arguments)}".Trim();
        if (_results.TryGetValue(line, out var result))
        {
            return Task.FromResult(result);
        }

        Unanswered.Enqueue(line);
        throw new DataSourceUnavailableException($"Pas de réponse simulée pour : {line}");
    }
}

/// <summary>
/// Windows refuse toutes les lectures. Le registre et les fichiers répondent comme les vrais lecteurs (accès refusé, présence inconnue) ;
/// WMI, les journaux et la liste des applications lèvent l'erreur donnée : accès refusé, ou source qui ne répond pas ; une commande est
/// introuvable, seule erreur de <see cref="ReadOnlyCommandRunner"/>.
/// </summary>
public sealed class RefusingWindows(Func<Exception> failure)
    : IRegistryReader, ICimReader, ICommandRunner, ISystemParametersReader, IEventLogReader, IPackageInventory, IFileSystemReader
{
    private static MausAccessDeniedException Denied() => new("refusé");

    public object? GetValue(RegistryHive hive, string path, string name, RegistryView view = RegistryView.Registry64) => throw Denied();

    public bool KeyExists(RegistryHive hive, string path, RegistryView view = RegistryView.Registry64) => throw Denied();

    public IReadOnlyList<string> GetValueNames(RegistryHive hive, string path, RegistryView view = RegistryView.Registry64) => throw Denied();

    public IReadOnlyList<string> GetSubKeyNames(RegistryHive hive, string path, RegistryView view = RegistryView.Registry64) => throw Denied();

    public IReadOnlyList<CimRow> Query(string wql, string scope = CimScopes.Default) => throw failure();

    public CimRow? InvokeMethod(string wql, string method, IReadOnlyDictionary<string, object?>? parameters = null, string scope = CimScopes.Default) => throw failure();

    public Task<CommandResult> RunAsync(string executable, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken) =>
        throw new DataSourceUnavailableException("commande introuvable");

    public bool? GetBool(uint action) => null;

    public bool? GetMinimizeAnimation() => null;

    public IReadOnlyList<EventRecordInfo> Query(string logName, string? provider, IReadOnlyCollection<int> eventIds, DateTime since, int maxEvents = 200, bool includeMessage = false) => throw failure();

    public IReadOnlyList<EventRecordInfo> QueryLevels(string logName, IReadOnlyCollection<int> levels, DateTime since, int maxEvents = 200, bool includeMessage = false) => throw failure();

    public IReadOnlyList<EventRecordInfo> ReadNew(EventLogCursor cursor, EventSelector selector) => throw failure();

    public DateTime? OldestEvent(string logName) => null;

    public IReadOnlyList<InstalledPackage> GetUserPackages() => throw failure();

    public bool FileExists(string path) => false;

    public bool? IsFilePresent(string path) => null;

    public bool CanReadContent(string path) => false;

    public bool DirectoryExists(string path) => false;

    public string ReadAllText(string path) => throw Denied();

    public IReadOnlyList<string> EnumerateFiles(string directory, string searchPattern = "*") => throw Denied();

    public (string? Company, string? Product, string? Version) GetVersionInfo(string path) => (null, null, null);

    public (long FreeBytes, long TotalBytes)? GetDriveSpace(string root) => null;
}

/// <summary>Journaux simulés : événements ajoutés par journal, filtrés comme le vrai lecteur.</summary>
public sealed class FakeEventLogs : IEventLogReader
{
    private readonly List<(string Log, EventRecordInfo Record, int Level)> _events = [];
    private readonly HashSet<string> _denied = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="level">Niveau de gravité : 1 critique, 2 erreur (par défaut), 3 avertissement, 4 information.</param>
    public FakeEventLogs Add(string logName, string provider, int id, DateTime timeCreated, Dictionary<string, string>? data = null, int level = 2, string? message = null)
    {
        _events.Add((logName, new EventRecordInfo(id, provider, timeCreated, data ?? [], message), level));
        return this;
    }

    public IReadOnlyList<EventRecordInfo> QueryLevels(string logName, IReadOnlyCollection<int> levels, DateTime since, int maxEvents = 200, bool includeMessage = false)
    {
        if (_denied.Contains(logName))
        {
            throw new MausAccessDeniedException("refusé");
        }

        return _events
            .Where(e => e.Log.Equals(logName, StringComparison.OrdinalIgnoreCase) && (levels.Count == 0 || levels.Contains(e.Level)))
            .Select(e => e.Record)
            .Where(r => r.TimeCreated >= since)
            .OrderByDescending(r => r.TimeCreated)
            .Take(maxEvents)
            .ToList();
    }

    private readonly Dictionary<string, int> _read = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Lecture à la suite : les événements ajoutés depuis la lecture précédente de ce journal, plus récents que le début.</summary>
    public IReadOnlyList<EventRecordInfo> ReadNew(EventLogCursor cursor, EventSelector selector)
    {
        if (_denied.Contains(cursor.LogName))
        {
            throw new MausAccessDeniedException("refusé");
        }

        var all = _events.Where(e => e.Log.Equals(cursor.LogName, StringComparison.OrdinalIgnoreCase)).ToList();
        var start = _read.GetValueOrDefault(cursor.LogName);
        _read[cursor.LogName] = all.Count;
        return all.Skip(start)
            .Where(e => e.Record.TimeCreated >= cursor.Since && selector(e.Level, e.Record.Provider, e.Record.Id) != EventDetail.Skip)
            .Select(e => e.Record)
            .ToList();
    }

    public FakeEventLogs Deny(string logName)
    {
        _denied.Add(logName);
        return this;
    }

    /// <summary>La date de début des journaux ; <c>null</c> si le test ne la donne pas.</summary>
    public DateTime? Oldest { get; set; }

    public DateTime? OldestEvent(string logName) => _denied.Contains(logName) ? throw new MausAccessDeniedException("refusé") : Oldest;

    public IReadOnlyList<EventRecordInfo> Query(string logName, string? provider, IReadOnlyCollection<int> eventIds, DateTime since, int maxEvents = 200, bool includeMessage = false)
    {
        if (_denied.Contains(logName))
        {
            throw new MausAccessDeniedException("refusé");
        }

        // Comme le vrai journal : une requête de plus de 21 identifiants est refusée.
        if (eventIds.Count > 21)
        {
            throw new DataSourceUnavailableException("requête invalide");
        }

        return _events
            .Where(e => e.Log.Equals(logName, StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Record)
            .Where(r => provider is null || r.Provider.Equals(provider, StringComparison.OrdinalIgnoreCase))
            .Where(r => eventIds.Count == 0 || eventIds.Contains(r.Id))
            .Where(r => r.TimeCreated >= since)
            .OrderByDescending(r => r.TimeCreated)
            .Take(maxEvents)
            .Select(r => includeMessage ? r : r with { Message = null }) // Comme le vrai journal : pas de message sans le demander.
            .ToList();
    }
}

public sealed class FakePackages : IPackageInventory
{
    public List<InstalledPackage> Packages { get; } = [];

    public FakePackages Add(string name, string version = "1.0.0.0")
    {
        Packages.Add(new InstalledPackage(name, $"{name}_8wekyb3d8bbwe", version, "CN=Microsoft Corporation"));
        return this;
    }

    public IReadOnlyList<InstalledPackage> GetUserPackages() => Packages;
}

/// <summary>Système de fichiers en mémoire (chemins insensibles à la casse).</summary>
public sealed class FakeFiles : IFileSystemReader
{
    private readonly Dictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string? Company, string? Product, string? Version)> _versions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (long, long)> _drives = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _refused = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _refusedContent = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Exception> _failingFolders = new(StringComparer.OrdinalIgnoreCase);

    public FakeFiles AddFile(string path, string content = "")
    {
        _files[path] = content;
        return this;
    }

    /// <summary>Windows refuse de dire si ce fichier existe (droits, lien non suivi).</summary>
    public FakeFiles Refuse(string path)
    {
        _refused.Add(path);
        return this;
    }

    /// <summary>La liste des fichiers de ce dossier échoue avec cette erreur.</summary>
    public FakeFiles FailFolder(string path, Exception error)
    {
        _failingFolders[path] = error;
        return this;
    }

    /// <summary>Chemins demandés à Windows, pour vérifier qu'aucun partage réseau n'est ouvert.</summary>
    public System.Collections.Concurrent.ConcurrentQueue<string> Asked { get; } = new();

    public bool? IsFilePresent(string path)
    {
        Asked.Enqueue(path);
        return _refused.Contains(path) ? null : FileExists(path);
    }

    /// <summary>Le fichier se voit, mais Windows refuse d'ouvrir son contenu.</summary>
    public FakeFiles RefuseContent(string path)
    {
        _refusedContent.Add(path);
        return this;
    }

    public bool CanReadContent(string path) => !_refusedContent.Contains(path);

    public FakeFiles SetVersionInfo(string path, string? company, string? product = null, string? version = null)
    {
        _versions[path] = (company, product, version);
        return this;
    }

    public FakeFiles SetDrive(string root, long freeBytes, long totalBytes)
    {
        _drives[root] = (freeBytes, totalBytes);
        return this;
    }

    public bool FileExists(string path)
    {
        Asked.Enqueue(path);
        return _files.ContainsKey(path);
    }

    public bool DirectoryExists(string path)
    {
        Asked.Enqueue(path);
        return _files.Keys.Any(f => f.StartsWith(path.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
    }

    public string ReadAllText(string path) => _files.TryGetValue(path, out var content) ? content : throw new FileNotFoundException(path);

    public IReadOnlyList<string> EnumerateFiles(string directory, string searchPattern = "*")
    {
        Asked.Enqueue(directory);
        if (_failingFolders.TryGetValue(directory, out var error))
        {
            throw error;
        }

        var prefix = directory.TrimEnd('\\') + "\\";
        var extension = searchPattern.StartsWith("*.", StringComparison.Ordinal) ? searchPattern[1..] : null;
        return _files.Keys
            .Where(f => f.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !f[prefix.Length..].Contains('\\'))
            .Where(f => extension is null || f.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    public (string? Company, string? Product, string? Version) GetVersionInfo(string path)
    {
        Asked.Enqueue(path);
        return _versions.TryGetValue(path, out var info) ? info : (null, null, null);
    }

    /// <summary>Lecteurs dont la place est demandée sans réponse prévue (voir <see cref="FakeCim.Unanswered"/>).</summary>
    public System.Collections.Concurrent.ConcurrentQueue<string> Unanswered { get; } = new();

    public (long FreeBytes, long TotalBytes)? GetDriveSpace(string root)
    {
        if (_drives.TryGetValue(root, out var space))
        {
            return space;
        }

        Unanswered.Enqueue(root);
        return null;
    }
}

public static class TestContext
{
    public static AuditContext Create(
        FakeRegistry? registry = null,
        FakeCim? cim = null,
        FakeCommands? commands = null,
        FakeSystemParameters? parameters = null,
        HardwareProfile? hardware = null,
        WindowsInfo? windows = null,
        bool elevated = true,
        DateTimeOffset? now = null,
        FakeEventLogs? eventLogs = null,
        FakePackages? packages = null,
        FakeFiles? files = null) => new()
    {
        Registry = registry ?? new FakeRegistry(),
        Cim = cim ?? new FakeCim(),
        Commands = commands ?? new FakeCommands(),
        SystemParameters = parameters ?? new FakeSystemParameters(),
        EventLogs = eventLogs ?? new FakeEventLogs(),
        Packages = packages ?? new FakePackages(),
        Files = files ?? new FakeFiles(),
        Hardware = hardware ?? new HardwareProfile { FormFactor = FormFactor.Desktop },
        Windows = windows ?? new WindowsInfo("Windows 11 Pro", "Professional", "25H2", 26200, 1000),
        IsElevated = elevated,
        Now = now ?? new DateTimeOffset(2026, 9, 24, 12, 0, 0, TimeSpan.FromHours(2)),
    };
}

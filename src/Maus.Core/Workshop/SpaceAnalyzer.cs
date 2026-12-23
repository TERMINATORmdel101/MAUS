using System.Diagnostics;
using System.Text.Json.Serialization;
using Maus.Core.Platform;
using static Maus.Core.Localization.Texts;

namespace Maus.Core.Workshop;

/// <summary>Fichier repéré par l'analyse de l'espace.</summary>
public sealed record SpaceFile(string Path, string Name, long Bytes);

/// <summary>Dossier analysé : taille totale, sous-dossiers, fichiers d'au moins 1 Mo, et le reste regroupé.</summary>
public sealed class SpaceNode
{
    public required string Path { get; init; }

    public required string Name { get; init; }

    /// <summary>Dossier parent (pas transmis par le canal du moteur : rétabli par <see cref="SpaceAnalyzer.RestoreParents"/>).</summary>
    [JsonIgnore]
    public SpaceNode? Parent { get; internal set; }

    [JsonInclude]
    public long Bytes { get; internal set; }

    /// <summary>Sert au regroupement dans le moteur ; aucun écran ne le lit, il ne passe pas par le canal.</summary>
    [JsonIgnore]
    public long Files { get; internal set; }

    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public List<SpaceNode> Folders { get; } = [];

    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public List<SpaceFile> BigFiles { get; } = [];

    /// <summary>Petits fichiers (moins de 1 Mo) placés directement dans ce dossier, regroupés.</summary>
    [JsonInclude]
    public long OtherBytes { get; internal set; }

    [JsonInclude]
    public long OtherFiles { get; internal set; }

    /// <summary>Dossier illisible (droits) : sa taille réelle est inconnue.</summary>
    [JsonInclude]
    public bool Inaccessible { get; internal set; }

    /// <summary>Dossier synchronisé que MAUS n'ouvre pas : le lister pourrait interroger un service en ligne.</summary>
    [JsonInclude]
    public bool Online { get; internal set; }

    /// <summary>Dossier non lu, quelle qu'en soit la raison : ses 0 octet ne sont pas une mesure.</summary>
    [JsonIgnore]
    public bool IsUnread => Inaccessible || Online;
}

/// <param name="Online">Dossiers synchronisés non lus (<see cref="SpaceNode.Online"/>).</param>
/// <param name="Used">Place occupée selon Windows, lue dans la même analyse ; <c>null</c> si elle porte sur un dossier, ou si Windows ne répond pas.</param>
/// <param name="UnreadStore">Dossier de la base des autorisations d'accès, quand il a refusé la lecture (<see cref="SpaceHints.GapNote"/>).</param>
public sealed record SpaceReport(SpaceNode Root, IReadOnlyList<SpaceFile> Largest, long Files, long Folders, int Inaccessible, TimeSpan Duration, int Online = 0, long? Used = null, string? UnreadStore = null);

/// <summary>
/// « Qu'est-ce qui prend de la place ? » : parcours en lecture seule d'un lecteur ou d'un dossier. Les liens (jonctions) ne sont
/// pas suivis, un fichier seulement en ligne (OneDrive) compte pour la place qu'il prend sur le disque, les dossiers non lus sont signalés.
/// </summary>
public static class SpaceAnalyzer
{
    /// <summary>
    /// Chemin complet d'un dossier local : une lettre de lecteur après normalisation, jamais un chemin réseau ni de
    /// périphérique, sous aucune écriture (Windows lit aussi « //serveur/partage », « //?/C:/ » et « \??\C:\ »).
    /// </summary>
    public static bool IsLocalRoot(string root)
    {
        if (!Path.IsPathFullyQualified(root))
        {
            return false;
        }

        var full = Path.GetFullPath(root);
        return full.Length >= 3 && char.IsAsciiLetter(full[0]) && full[1] == ':' && full[2] == Path.DirectorySeparatorChar;
    }

    public const long BigFileBytes = 1L << 20;
    private const int LargestCount = 30;

    /// <summary>Dossiers et gros fichiers transmis au plus par le canal du moteur (<see cref="Compact"/>).</summary>
    public const int MaxChannelEntries = 40_000;

    /// <summary>Niveaux de dossiers transmis au plus : le JSON du canal s'arrête à 64 niveaux, et un dossier en prend deux.</summary>
    internal const int MaxChannelDepth = 25;

    /// <summary>
    /// <c>FILE_ATTRIBUTE_RECALL_ON_OPEN</c> : l'élément n'existe pas sur le disque, l'ouvrir en ferait venir une partie. Cette valeur n'a ce
    /// sens que dans la liste d'un dossier (Microsoft Learn, « File Attribute Constants »).
    /// </summary>
    private const FileAttributes RecallOnOpen = (FileAttributes)0x40000;

    /// <summary><c>FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS</c> : lire ce fichier, ou lister ce dossier, en ferait venir une partie (même page).</summary>
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x400000;

    /// <summary>Attributs d'un fichier « à la demande » (OneDrive) : sa taille annoncée n'est pas celle qu'il prend sur le disque.</summary>
    private const FileAttributes CloudOnly = FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess;

    /// <summary>
    /// <c>IO_REPARSE_TAG_CLOUD</c> à <c>IO_REPARSE_TAG_CLOUD_F</c>, soit 0x9000001A à 0x9000F01A : « files managed by a sync engine such as
    /// OneDrive » (Microsoft Learn, [MS-FSCC] « Reparse Tags »). Seuls les bits 12 à 15 changent de l'une à l'autre.
    /// </summary>
    private const uint CloudTag = 0x9000001A;
    private const uint CloudTagMask = 0xFFFF0FFF;

    /// <summary>
    /// Bit « name surrogate » d'une étiquette : l'élément en désigne un autre (Microsoft Learn, « Reparse Point Tags »). C'est le cas du lien
    /// symbolique (0xA000000C) et de la jonction (0xA0000003).
    /// </summary>
    private const uint NameSurrogate = 0x20000000;

    /// <summary>Ce que l'analyse fait d'un dossier.</summary>
    internal enum FolderKind
    {
        /// <summary>Dossier présent sur le disque : lu.</summary>
        Local,

        /// <summary>Lien ou jonction : jamais suivi, et rien à signaler, car son contenu est ailleurs.</summary>
        Link,

        /// <summary>Dossier que MAUS n'ouvre pas et signale : le lister pourrait interroger un service en ligne.</summary>
        Online,
    }

    /// <param name="listed">Attributs donnés par la liste du dossier parent.</param>
    /// <param name="now">Attributs et étiquette relus juste avant d'entrer ; <c>null</c> si Windows ne les donne pas.</param>
    internal static FolderKind KindOf(FileAttributes listed, (FileAttributes Attributes, uint Tag)? now)
    {
        var current = now?.Attributes ?? listed;
        if ((listed & RecallOnOpen) != 0 || ((listed | current) & RecallOnDataAccess) != 0)
        {
            return FolderKind.Online;
        }

        if (!current.HasFlag(FileAttributes.ReparsePoint))
        {
            return FolderKind.Local;
        }

        return now is not { Tag: var tag } ? FolderKind.Online
            : (tag & NameSurrogate) != 0 ? FolderKind.Link
            : (tag & CloudTagMask) == CloudTag ? FolderKind.Local
            : FolderKind.Online;
    }

    public static Task<SpaceReport> ScanAsync(string root, IProgress<long>? filesScanned = null, IReadOnlyCollection<string>? skip = null, CancellationToken cancellationToken = default) =>
        Task.Factory.StartNew(() => Scan(root, filesScanned, skip, cancellationToken), cancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <summary>Dossiers d'autres comptes que la liste des profils ne cite pas : profils de Windows.old, corbeilles des autres comptes.</summary>
    public static IReadOnlyList<string> OtherAccountFolders(string drive, string? ownSid)
    {
        var found = new List<string> { Path.Combine(drive, "Windows.old", "Users") };
        try
        {
            found.AddRange(Directory.EnumerateDirectories(Path.Combine(drive, "$Recycle.Bin"), "S-*")
                .Where(folder => ownSid is null || !Path.GetFileName(folder).Equals(ownSid, StringComparison.OrdinalIgnoreCase)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Pas de corbeille lisible sur ce lecteur : rien à écarter.
        }

        return found;
    }

    /// <summary>Vrai si <paramref name="path"/> est l'un de ces dossiers, ou se trouve dedans.</summary>
    public static bool IsUnder(string path, IEnumerable<string> folders)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(folders);
        var full = Path.TrimEndingDirectorySeparator(path);
        return folders.Select(Path.TrimEndingDirectorySeparator).Any(folder =>
            full.Equals(folder, StringComparison.OrdinalIgnoreCase) || full.StartsWith(folder + @"\", StringComparison.OrdinalIgnoreCase));
    }

    /// <param name="skip">Dossiers à ne jamais lire (profils des autres comptes) : comptés comme illisibles.</param>
    public static SpaceReport Scan(string root, IProgress<long>? filesScanned = null, IReadOnlyCollection<string>? skip = null, CancellationToken cancellationToken = default) =>
        Scan(root, new FileProbe(), filesScanned, skip, cancellationToken);

    internal static SpaceReport Scan(string root, IFileProbe probe, IProgress<long>? filesScanned = null, IReadOnlyCollection<string>? skip = null, CancellationToken cancellationToken = default)
    {
        var clock = Stopwatch.StartNew();
        var largest = new PriorityQueue<SpaceFile, long>();
        var state = new ScanState(largest, filesScanned, cancellationToken) { Skip = skip ?? [], Probe = probe };
        var full = Path.GetFullPath(root);
        var node = new SpaceNode { Path = full, Name = NameOf(full) };
        FileProbe.WithVisiblePlaceholders(() => Walk(node, state));
        var top = new List<SpaceFile>();
        while (largest.TryDequeue(out var file, out _))
        {
            top.Add(file);
        }

        top.Reverse();
        return new SpaceReport(node, top, state.Files, state.Folders, state.Inaccessible, clock.Elapsed, state.Online, UsedOn(full), state.UnreadStore);
    }

    /// <summary>Place occupée selon Windows sur un lecteur entier ; <c>null</c> pour un dossier.</summary>
    internal static long? UsedOn(string root)
    {
        if (Path.GetPathRoot(root) != root)
        {
            return null;
        }

        try
        {
            // Quand les comptes ont un quota, DriveInfo donne la taille limitée au quota, mais la place libre de tout le disque : il ne sert
            // que pour un lecteur dont Windows ne donne pas la taille entière.
            var drive = new DriveInfo(root);
            return FileProbe.VolumeSpace(root) is var (total, free) ? UsedOf(total, free) : UsedOf(drive.TotalSize, drive.TotalFreeSpace);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Place occupée ; <c>null</c> si les deux mesures ne vont pas ensemble.</summary>
    internal static long? UsedOf(long total, long free) => free >= 0 && total > free ? total - free : null;

    /// <summary>
    /// Profondeur de dossiers au plus (règle 1 : récursion bornée). Au-delà, le dossier est compté comme inaccessible : un
    /// dossier imbriqué des milliers de fois (même créé exprès) épuiserait la pile et fermerait MAUS sans message.
    /// </summary>
    internal const int MaxDepth = 256;

    /// <summary>Rétablit les liens vers les dossiers parents (arbre reçu du moteur, où ils ne sont pas transmis).</summary>
    public static void RestoreParents(SpaceNode root)
    {
        ArgumentNullException.ThrowIfNull(root);
        var pending = new Stack<SpaceNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            foreach (var child in node.Folders)
            {
                child.Parent = node;
                pending.Push(child);
            }
        }
    }

    /// <summary>
    /// Allège l'arbre avant de le passer par le canal du moteur : un lecteur ordinaire compte des centaines de milliers de
    /// dossiers, trop pour un seul message. Seuls les plus gros dossiers et fichiers restent ; les autres rejoignent « le
    /// reste » de leur dossier parent, donc les tailles restent justes. Les dossiers non lus restent, avec ceux qui y mènent.
    /// </summary>
    public static void Compact(SpaceNode root, int maxEntries)
    {
        ArgumentNullException.ThrowIfNull(root);
        var threshold = BigFileBytes;
        var leading = LeadingToUnread(root, maxEntries / 2);
        while (Visit(root, threshold, leading, merge: false) > maxEntries && threshold < long.MaxValue / 2)
        {
            threshold *= 2;
        }

        Visit(root, threshold, leading, merge: true);
    }

    /// <summary>
    /// Dossiers qui en contiennent un non lu, à n'importe quel niveau. Aucun s'ils sont plus de <paramref name="max"/> : ils prendraient la
    /// place des plus gros.
    /// </summary>
    private static HashSet<SpaceNode> LeadingToUnread(SpaceNode root, int max)
    {
        // Un parent vient toujours avant ses sous-dossiers : lue à l'envers, la liste donne les sous-dossiers d'abord.
        var all = new List<SpaceNode> { root };
        for (var i = 0; i < all.Count; i++)
        {
            all.AddRange(all[i].Folders);
        }

        var leading = new HashSet<SpaceNode>();
        for (var i = all.Count - 1; i >= 0; i--)
        {
            if (all[i].Folders.Exists(f => f.IsUnread || leading.Contains(f)))
            {
                leading.Add(all[i]);
            }
        }

        return leading.Count > max ? [] : leading;
    }

    /// <summary>Compte ce qui reste au seuil donné ; avec <paramref name="merge"/>, regroupe le reste dans le dossier parent.</summary>
    private static long Visit(SpaceNode root, long threshold, HashSet<SpaceNode> leading, bool merge)
    {
        var kept = 0L;
        var pending = new Stack<(SpaceNode Node, int Depth)>();
        pending.Push((root, 1));
        while (pending.Count > 0)
        {
            var (node, depth) = pending.Pop();
            bool Keeps(SpaceNode folder) => depth < MaxChannelDepth && (folder.Bytes >= threshold || folder.IsUnread || leading.Contains(folder));
            foreach (var folder in node.Folders)
            {
                if (Keeps(folder))
                {
                    kept++;
                    pending.Push((folder, depth + 1));
                }
                else if (merge)
                {
                    node.OtherBytes += folder.Bytes;
                    node.OtherFiles += folder.Files;
                }
            }

            kept += node.BigFiles.Count(file => file.Bytes >= threshold);
            if (merge)
            {
                foreach (var file in node.BigFiles.Where(file => file.Bytes < threshold))
                {
                    node.OtherBytes += file.Bytes;
                    node.OtherFiles++;
                }

                node.Folders.RemoveAll(folder => !Keeps(folder));
                node.BigFiles.RemoveAll(file => file.Bytes < threshold);
            }
        }

        return kept;
    }

    private static void Walk(SpaceNode node, ScanState state, int depth = 0)
    {
        state.CancellationToken.ThrowIfCancellationRequested();
        if (depth >= MaxDepth || IsUnder(node.Path, state.Skip))
        {
            node.Inaccessible = true;
            state.Inaccessible++;
            return;
        }

        state.Folders++;
        var options = new EnumerationOptions
        {
            // Une liste vide passerait pour un dossier vide : le refus, qui ne concerne que ce dossier, est traité plus bas.
            IgnoreInaccessible = false,
            RecurseSubdirectories = false,
            ReturnSpecialDirectories = false,
            AttributesToSkip = 0,
        };
        IEnumerable<FileSystemInfo> entries;
        try
        {
            entries = new DirectoryInfo(node.Path).EnumerateFileSystemInfos("*", options).ToList();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            node.Inaccessible = true;
            state.Inaccessible++;
            state.UnreadStore ??= SpaceHints.IsAccessStore(node.Path) ? node.Path : null;
            return;
        }

        foreach (var entry in entries)
        {
            var listed = entry.Attributes;
            if (entry is DirectoryInfo directory)
            {
                // Relu juste avant d'entrer : sur un gros disque, la liste du parent peut dater de plusieurs minutes, et un dossier a pu
                // devenir un lien entre-temps. Un dossier dont l'ouverture interrogerait un service en ligne n'est même pas relu.
                var kind = KindOf(listed, listed.HasFlag(RecallOnOpen) ? null : state.Probe.Read(directory.FullName));
                if (kind == FolderKind.Link)
                {
                    continue;
                }

                var child = new SpaceNode { Path = directory.FullName, Name = directory.Name, Parent = node, Online = kind == FolderKind.Online };
                if (child.Online)
                {
                    state.Online++;
                }
                else
                {
                    Walk(child, state, depth + 1);
                }

                node.Folders.Add(child);
                node.Bytes += child.Bytes;
                node.Files += child.Files;
            }
            else if (entry is FileInfo file)
            {
                // Un lien n'est ni suivi ni compté. LinkTarget ouvre le fichier : il n'est demandé que si la liste annonce un point de
                // réanalyse, que tout lien porte.
                if ((listed & (FileAttributes.ReparsePoint | RecallOnOpen)) == FileAttributes.ReparsePoint && file.LinkTarget is not null)
                {
                    continue;
                }

                long bytes;
                try
                {
                    bytes = (listed & CloudOnly) == 0 ? file.Length
                        : listed.HasFlag(RecallOnOpen) ? 0
                        : state.Probe.BytesOnDisk(file.FullName) ?? 0;
                }
                catch (IOException)
                {
                    continue;
                }

                node.Bytes += bytes;
                node.Files++;
                state.Files++;
                if (state.Files % 2000 == 0)
                {
                    state.Progress?.Report(state.Files);
                }

                if (bytes >= BigFileBytes)
                {
                    var found = new SpaceFile(file.FullName, file.Name, bytes);
                    node.BigFiles.Add(found);
                    state.Largest.Enqueue(found, bytes);
                    if (state.Largest.Count > LargestCount)
                    {
                        state.Largest.Dequeue();
                    }
                }
                else
                {
                    node.OtherBytes += bytes;
                    node.OtherFiles++;
                }
            }
        }

        node.Folders.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
        node.BigFiles.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
    }

    private static string NameOf(string path) =>
        System.IO.Path.GetFileName(path.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar)) is { Length: > 0 } name ? name : path;

    private sealed class ScanState(PriorityQueue<SpaceFile, long> largest, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        public PriorityQueue<SpaceFile, long> Largest { get; } = largest;

        public IProgress<long>? Progress { get; } = progress;

        public CancellationToken CancellationToken { get; } = cancellationToken;

        public IReadOnlyCollection<string> Skip { get; init; } = [];

        public required IFileProbe Probe { get; init; }

        public long Files { get; set; }

        public long Folders { get; set; }

        public int Inaccessible { get; set; }

        public int Online { get; set; }

        public string? UnreadStore { get; set; }
    }
}

/// <summary>Qui s'occupe d'un dossier ou d'un fichier volumineux bien connu.</summary>
public enum SpaceCare
{
    LeaveAlone,
    ByWindows,
    YourChoice,
}

/// <summary>Ce que MAUS dit d'un dossier ou d'un fichier bien connu : la consigne, puis l'explication.</summary>
public sealed record SpaceHint(SpaceCare Care, string Text)
{
    /// <summary>Le texte affiché, lu d'une traite par un lecteur d'écran.</summary>
    public override string ToString() => Care switch
    {
        SpaceCare.LeaveAlone => T("Ne pas toucher."),
        SpaceCare.ByWindows => T("Windows s'en occupe."),
        _ => T("À vous de voir."),
    } + " " + Text;
}

/// <summary>Explications des dossiers et fichiers volumineux bien connus : ce que c'est, qui s'en occupe, et comment en libérer.</summary>
public static class SpaceHints
{
    /// <summary>
    /// Écart à partir duquel MAUS parle de la base des autorisations d'accès : 20 Go, valeur choisie par MAUS, sans source publiée. Un écart
    /// plus petit est ordinaire (points de restauration, fichiers partagés).
    /// </summary>
    internal const long LargeGapBytes = 20L << 30;

    /// <summary>
    /// Dossier de <c>CapabilityAccessManager.db-wal</c>, qui peut atteindre des centaines de Go (PCWorld, « A Windows 11 bug can eat 500GB of
    /// your storage », qui déconseille de supprimer le fichier et de retirer le service).
    /// </summary>
    internal static bool IsAccessStore(string path) =>
        path.TrimEnd('\\').EndsWith(@"\ProgramData\Microsoft\Windows\CapabilityAccessManager", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Phrase à montrer sous le résultat quand la place occupée dépasse nettement ce qui a été compté et que la base des autorisations
    /// d'accès n'a pas pu être lue ; <c>null</c> sinon. Elle ne conclut pas : MAUS ne connaît pas la taille de cette base.
    /// </summary>
    /// <param name="build">Numéro de Windows ; 0 s'il est inconnu, comme <paramref name="revision"/> : rien n'est alors dit des mises à jour.</param>
    public static string? GapNote(SpaceReport report, int build, int revision)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (report is not { UnreadStore: { } store, Used: { } used } || used - report.Root.Bytes < LargeGapBytes)
        {
            return null;
        }

        var note = T("Plus de {0} Go occupés n'ont pas été comptés (seuil choisi par MAUS). Le dossier {1} peut être l'une des causes : MAUS ne peut pas le mesurer. Les points de restauration peuvent en être une autre. Ne supprimez rien dans ce dossier.", LargeGapBytes >> 30, store);

        // « This update improves disk space usage for the CapabilityAccessManager.db-wal file » (support.microsoft.com, KB5095093, builds
        // 26100.8737 et 26200.8737). Rien n'y est dit d'un fichier déjà gros, ni des autres versions de Windows.
        return build is 26100 or 26200 && revision is > 0 and < 8737
            ? note + " " + T("Il manque à ce PC une mise à jour de Windows qui améliore ce point. Elle ne réduit pas forcément un fichier déjà gros.")
            : note;
    }

    /// <summary>
    /// <c>null</c> : dossier ou fichier que MAUS ne connaît pas ; il n'en dit rien. Un nom de Windows ne compte qu'à la place où Windows le
    /// met : une copie, ou le dossier Windows d'un ancien PC rangé dans un autre dossier, n'est pas entretenue par Windows.
    /// </summary>
    public static SpaceHint? Describe(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        // Découpage explicite sur « \ » : le même code tourne dans les tests sous Linux.
        var lower = path.Replace('/', '\\').TrimEnd('\\').ToLowerInvariant();
        var name = lower[(lower.LastIndexOf('\\') + 1)..];

        // Le chemin sans la lettre du lecteur (« \windows\temp ») ; vide pour un chemin d'une autre forme.
        var place = lower.Length > 2 && lower[1] == ':' ? lower[2..] : "";
        return name switch
        {
            "hiberfil.sys" when place == @"\hiberfil.sys" => new(SpaceCare.YourChoice, T("Veille prolongée et démarrage rapide de Windows. Il disparaît si la veille prolongée est désactivée (commande « powercfg /h off », au prix du démarrage rapide).")),
            "pagefile.sys" when place == @"\pagefile.sys" => new(SpaceCare.LeaveAlone, T("Fichier d'échange : la réserve de mémoire de Windows. Ne pas le supprimer (voir Module 1).")),
            "swapfile.sys" when place == @"\swapfile.sys" => new(SpaceCare.LeaveAlone, T("Fichier d'échange des applications du Store. Géré par Windows.")),
            "winsxs" when place == @"\windows\winsxs" => new(SpaceCare.LeaveAlone, T("Magasin des composants de Windows. Sa taille affichée est exagérée (fichiers partagés). Ne rien supprimer à la main : l'Assistant de stockage le nettoie sans risque.")),
            "softwaredistribution" when place == @"\windows\softwaredistribution" => new(SpaceCare.ByWindows, T("Cache de Windows Update. Nettoyé par l'Assistant de stockage (fichiers de mise à jour).")),
            "windows.old" when place == @"\windows.old" => new(SpaceCare.ByWindows, T("Ancienne version de Windows, gardée 10 jours après une mise à jour pour revenir en arrière. Supprimable par l'Assistant de stockage (« Installations précédentes de Windows »).")),
            "$recycle.bin" when place == @"\$recycle.bin" => new(SpaceCare.YourChoice, T("Corbeille. La vider libère cet espace.")),
            "system volume information" when place == @"\system volume information" => new(SpaceCare.LeaveAlone, T("Points de restauration et index. Taille réglable dans la Protection du système ; ne pas supprimer à la main.")),
            "temp" when place == @"\windows\temp"
                || (place.StartsWith(@"\users\", StringComparison.Ordinal) && place.Contains(@"\appdata\local\temp", StringComparison.Ordinal))
                => new(SpaceCare.ByWindows, T("Fichiers temporaires. L'Assistant de stockage de Windows sait les supprimer.")),
            "downloads" or "téléchargements" => new(SpaceCare.YourChoice, T("Téléchargements : souvent des installateurs devenus inutiles. À trier vous-même.")),
            "steamapps" or "steamlibrary" => new(SpaceCare.YourChoice, T("Jeux Steam. Désinstallez-les depuis Steam, jamais en supprimant le dossier.")),
            "epic games" or "xboxgames" or "riot games" or "battle.net" or "ubisoft game launcher" or "ea games" => new(SpaceCare.YourChoice, T("Jeux d'un lanceur. Désinstallez-les depuis le lanceur.")),
            "installer" when place == @"\windows\installer" => new(SpaceCare.LeaveAlone, T("Copies des programmes installés, nécessaires pour les réparer ou les désinstaller. Ne rien supprimer à la main.")),
            "capabilityaccessmanager" or "capabilityaccessmanager.db-wal" when place.StartsWith(@"\programdata\microsoft\windows\capabilityaccessmanager", StringComparison.Ordinal)
                => new(SpaceCare.LeaveAlone, T("Base de données de Windows pour les autorisations d'accès des applications. Elle peut devenir très grosse. Ne rien y supprimer, ne pas arrêter son service : installez les mises à jour de Windows.")),
            "driverstore" when place == @"\windows\system32\driverstore" => new(SpaceCare.LeaveAlone, T("Réserve des pilotes de Windows. Ne rien supprimer à la main.")),

            // PCWorld, « Don't use Gemini Nano in Chrome? Delete this file, reclaim up to 4GB » (lu le 23/12/2026) : dossier OptGuideOnDeviceModel,
            // fichier weights.bin, téléchargé de nouveau tant que l'IA sur l'appareil reste activée dans Chrome.
            "optguideondevicemodel" or "weights.bin" when lower.Contains(@"\google\chrome\user data\optguideondevicemodel", StringComparison.Ordinal)
                => new(SpaceCare.YourChoice, T("Modèle d'intelligence artificielle de Chrome. Si vous le supprimez, Chrome peut le télécharger de nouveau, tant que l'IA sur l'appareil reste activée dans ses paramètres.")),

            // Sous AppData, « OneDrive » est le dossier du programme, pas celui des fichiers de la personne.
            "onedrive" when !lower.Contains(@"\appdata\", StringComparison.Ordinal) => new(SpaceCare.YourChoice, T("Dossier OneDrive : les fichiers « disponibles en ligne seulement » ne prennent pas de place ici.")),
            _ => null,
        };
    }
}

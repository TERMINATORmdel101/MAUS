using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using Maus.Core.Reporting;
using Maus.Core.Workshop;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels.Workshop;

/// <summary>Une ligne de l'analyse de l'espace : dossier, gros fichier, ou petits fichiers regroupés.</summary>
public sealed class SpaceEntryViewModel
{
    public override string ToString() => Name;

    public SpaceEntryViewModel(string name, string path, long bytes, long parentBytes, bool isFolder, SpaceHint? hint, Action<SpaceEntryViewModel>? open)
    {
        Name = name;
        Path = path;
        Bytes = bytes;
        IsFolder = isFolder;
        Hint = ShownText.For(hint?.ToString());
        Size = WorkshopViewModel.FormatSize(bytes);
        Share = parentBytes > 0 ? (double)bytes / parentBytes : 0;
        Percent = T("{0:0} %", Share * 100);
        OpenCommand = new AsyncCommand(() =>
        {
            open?.Invoke(this);
        });
        ShowCommand = new AsyncCommand(() =>
        {
            ShellLauncher.ShowInFolder(Path);
        });
    }

    public string Name { get; }

    public string Path { get; }

    public long Bytes { get; }

    public bool IsFolder { get; }

    public string Icon => IsFolder ? "" : "";

    public string Size { get; }

    public double Share { get; }

    public string Percent { get; }

    /// <summary>La consigne, puis l'explication ; <c>null</c> pour un dossier que MAUS ne connaît pas.</summary>
    public string? Hint { get; }

    public bool HasHint => Hint is not null;

    public bool CanOpen => IsFolder;

    public ICommand OpenCommand { get; }

    public ICommand ShowCommand { get; }

    /// <summary>Le nom des boutons de la ligne pour un lecteur d'écran : le texte du bouton, puis le nom du dossier ou du fichier.</summary>
    public string ShowName => T("{0} : {1}", Ui.ShowEntry, Name);

    public string OpenName => T("{0} : {1}", Ui.OpenEntry, Name);
}

/// <summary>Atelier, onglet Stockage : « Qu'est-ce qui prend de la place ? » et test de vitesse du disque.</summary>
public sealed partial class WorkshopViewModel
{
    private SpaceNode? _current;
    private bool _isScanning;
    private string _scanStatus = T("Choisissez un lecteur puis « Analyser » : MAUS parcourt vos dossiers sans rien modifier ni supprimer.");
    private Action? _stopScan;
    private TestOption<string>? _drive;
    private TestOption<long> _diskSize;
    private double _diskProgress;
    private string _diskStatus = string.Empty;

    public ObservableCollection<TestOption<string>> Drives { get; } = [];

    public TestOption<string>? Drive
    {
        get => _drive;
        set => SetProperty(ref _drive, value);
    }

    public ObservableCollection<SpaceEntryViewModel> SpaceEntries { get; } = [];

    public ObservableCollection<SpaceEntryViewModel> LargestFiles { get; } = [];

    /// <summary>Avant une analyse, la carte n'a rien à montrer : elle ne prend pas de place, la ligne d'état dit quoi faire.</summary>
    public bool HasLargestFiles => LargestFiles.Count > 0;

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (SetProperty(ref _isScanning, value))
            {
                OnPropertyChanged(nameof(IsNotScanning));
                OnPropertyChanged(nameof(SpaceLines));
            }
        }
    }

    public bool IsNotScanning => !IsScanning;

    public string ScanStatus
    {
        get => _scanStatus;
        private set => SetProperty(ref _scanStatus, value);
    }

    public string CurrentPath => _current is { } node ? T("{0} · {1}", node.Path, FormatSize(node.Bytes)) : string.Empty;

    public bool CanGoUp => _current?.Parent is not null;

    /// <summary>Avant une analyse, aucun dossier n'est ouvert : ni « Remonter » ni « Ouvrir dans l'Explorateur » n'ont de sens.</summary>
    public bool HasCurrentFolder => _current is not null;

    public ICommand ScanCommand { get; }

    public ICommand StopScanCommand { get; }

    public ICommand UpCommand { get; }

    public ICommand OpenCurrentFolderCommand { get; }

    public ICommand StorageSettingsCommand { get; }

    public ICommand StartDiskTestCommand { get; }

    public IReadOnlyList<TestOption<long>> DiskSizes { get; }

    public TestOption<long> DiskSize
    {
        get => _diskSize;
        set => SetProperty(ref _diskSize, value);
    }

    public double DiskProgress
    {
        get => _diskProgress;
        private set => SetProperty(ref _diskProgress, value);
    }

    public string DiskStatus
    {
        get => _diskStatus;
        private set => SetProperty(ref _diskStatus, value);
    }

    internal static string FormatSize(long bytes) => bytes switch
    {
        >= 1L << 30 => T("{0:0.#} Go", bytes / 1073741824.0),
        >= 1L << 20 => T("{0:0.#} Mo", bytes / 1048576.0),
        >= 1L << 10 => T("{0:0} Ko", bytes / 1024.0),
        _ => T("{0} octets", bytes),
    };

    /// <summary>
    /// Un lecteur de Windows. Son type se lit sans l'interroger ; sa place, elle, attend sa réponse, qui peut tarder sur un lecteur
    /// réseau absent. <c>null</c> : lecteur pas prêt.
    /// </summary>
    internal sealed record DriveProbe(string Root, DriveType Type, Func<(long Free, long Total)?> ReadSpace);

    /// <summary>Lecteurs de ce PC ; remplaçable pour les tests.</summary>
    internal Func<IReadOnlyList<DriveProbe>> ReadDrives { get; init; } = () =>
        [.. DriveInfo.GetDrives().Select(d => new DriveProbe(d.Name, d.DriveType, () => d.IsReady ? (d.AvailableFreeSpace, d.TotalSize) : null))];

    /// <summary>Les listes de lecteurs sont à relire : page ou tuile rouverte depuis la dernière lecture.</summary>
    private bool _drivesStale = true;

    /// <summary>
    /// Relit les disques et les clés, hors du fil de la fenêtre, en gardant le lecteur choisi. Un test ou une analyse parti entre-temps
    /// garde sa liste : elle sera relue après.
    /// </summary>
    private async Task ReadDrivesAsync()
    {
        _drivesStale = false;
        try
        {
            var (disks, keys) = await Task.Run(() =>
            {
                var drives = ReadDrives();
                return (DriveOptions(drives, DriveType.Fixed), DriveOptions(drives, DriveType.Removable));
            });
            _drivesStale |= IsTesting || IsScanning;
            if (!IsTesting)
            {
                RemovableDrive = Refill(RemovableDrives, keys, RemovableDrive);
            }

            if (!IsTesting && !IsScanning)
            {
                Drive = Refill(Drives, disks, Drive);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ScanStatus = T("La liste des lecteurs n'a pas pu être lue : {0}", Maus.Core.Diagnostics.ErrorText.For(ex));
        }
    }

    /// <summary>Le type d'abord : un lecteur d'un autre type n'est jamais interrogé. Un lecteur qui répond par une erreur n'est pas proposé.</summary>
    private static List<TestOption<string>> DriveOptions(IReadOnlyList<DriveProbe> drives, DriveType type)
    {
        var options = new List<TestOption<string>>();
        foreach (var drive in drives.Where(d => d.Type == type))
        {
            try
            {
                if (drive.ReadSpace() is { } space)
                {
                    options.Add(new(T("{0} · {1} libres sur {2}", drive.Root.TrimEnd('\\'), FormatSize(space.Free), FormatSize(space.Total)), drive.Root));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Maus.Core.Diagnostics.Breadcrumbs.Add("lecteur sans réponse (" + ex.GetType().Name + ")");
            }
        }

        return options;
    }

    /// <summary>Remplit la liste et rend le lecteur à choisir : le même qu'avant, d'après sa lettre (son libellé contient la place libre).</summary>
    private static TestOption<string>? Refill(ObservableCollection<TestOption<string>> list, List<TestOption<string>> options, TestOption<string>? chosen)
    {
        if (!list.SequenceEqual(options))
        {
            list.Clear();
            foreach (var option in options)
            {
                list.Add(option);
            }
        }

        return options.Find(o => o.Value == chosen?.Value) ?? options.FirstOrDefault();
    }

    private async Task ScanAsync()
    {
        if (IsScanning || Drive is not { Value: var root })
        {
            return;
        }

        if (!IsIdle)
        {
            // L'analyse fausserait la mesure en cours, surtout celle du disque. Un test qui se prépare, un bilan complet entre deux étapes et
            // le benchmark comptent aussi.
            ScanStatus = T("Un test, un benchmark ou une mesure est en cours : attendez la fin, ou arrêtez le test.");
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _stopScan = cancellation.Cancel;
        IsScanning = true;
        SpaceEntries.Clear();
        LargestFiles.Clear();
        OnPropertyChanged(nameof(HasLargestFiles));
        _lastReport = null;
        OnPropertyChanged(nameof(SpaceLines));
        _current = null;
        OnPropertyChanged(nameof(CurrentPath));
        OnPropertyChanged(nameof(CanGoUp));
        OnPropertyChanged(nameof(HasCurrentFolder));
        string end;
        try
        {
            ScanStatus = T("Analyse en cours…");
            var progress = new Progress<long>(files => ScanStatus = T("Analyse en cours… {0:N0} fichiers parcourus", files));
            var report = await EngineHost.Current.ScanSpaceAsync(root, progress, cancellation.Token);

            // Comme ce qui revient du moteur : l'arbre reste en mémoire tant que MAUS est ouvert, sans ses milliers de petits dossiers.
            await Task.Run(() => SpaceAnalyzer.Compact(report.Root, SpaceAnalyzer.MaxChannelEntries));
            foreach (var file in report.Largest)
            {
                LargestFiles.Add(new SpaceEntryViewModel(file.Name, file.Path, file.Bytes, report.Root.Bytes, false, SpaceHints.Describe(file.Path), null));
            }

            OnPropertyChanged(nameof(HasLargestFiles));
            _lastReport = report;
            OnPropertyChanged(nameof(SpaceLines));

            Show(report.Root);

            // Pour le lecteur d'écran, le résultat seulement : le conseil se lit sur la page.
            end = T("{0:N0} fichiers dans {1:N0} dossiers, analysés en {2:0} s.", report.Files, report.Folders, report.Duration.TotalSeconds)
                + (report.Inaccessible > 0 ? " " + T("{0} dossier(s) illisible(s) ou réservé(s) à un autre compte, non comptés.", report.Inaccessible) : string.Empty)
                + (report.Online > 0 ? " " + T("{0} dossier(s) synchronisé(s) non compté(s) : MAUS ne les ouvre pas, pour ne rien faire télécharger.", report.Online) : string.Empty)
                + (report.Used is { } used ? " " + T("Compté : {0}. Occupé selon Windows : {1}. Ces deux chiffres ne coïncident jamais exactement : dossiers non lisibles, points de restauration, fichiers partagés ou compressés.", FormatSize(report.Root.Bytes), FormatSize(used)) : string.Empty);
            var windows = report.UnreadStore is null ? null : ReadWindows();
            var gap = SpaceHints.GapNote(report, windows?.Build ?? 0, windows?.Ubr ?? 0);
            ScanStatus = end + (gap is null ? string.Empty : " " + gap) + " " + T("MAUS ne supprime rien : pour libérer de la place, utilisez l'Assistant de stockage de Windows, et lisez ce qu'il propose avant de cocher.");
        }
        catch (OperationCanceledException)
        {
            end = ScanStatus = T("Analyse arrêtée.");
        }
        catch (Exception ex)
        {
            end = ScanStatus = T("L'analyse n'a pas pu aboutir : {0}", Maus.Core.Diagnostics.ErrorText.For(ex));
        }
        finally
        {
            _stopScan = null;
            IsScanning = false;
        }

        SayEnd(end);
    }

    /// <summary>Dossiers et gros fichiers montrés un par un ; les autres tiennent sur une ligne, pour que le total du dossier se retrouve.</summary>
    private const int MaxSpaceRows = 200;

    private void Show(SpaceNode node)
    {
        _current = node;
        SpaceEntries.Clear();
        SpaceEntryViewModel Folder(SpaceNode f) => new(
            f.Inaccessible ? T("{0} (illisible)", f.Name) : f.Online ? T("{0} (synchronisé, non compté)", f.Name) : f.Name, f.Path, f.Bytes, node.Bytes, true, SpaceHints.Describe(f.Path), Open);

        // Une seule ligne de trop : elle est montrée elle-même plutôt que résumée.
        static (List<SpaceEntryViewModel> Shown, List<SpaceEntryViewModel> Others) Cut(List<SpaceEntryViewModel> rows)
        {
            var kept = rows.Count == MaxSpaceRows + 1 ? rows.Count : MaxSpaceRows;
            return ([.. rows.Take(kept)], [.. rows.Skip(kept)]);
        }

        // Un dossier non lu a une taille inconnue : il a sa propre coupe, car on ne peut pas le dire « plus petit ».
        var (shown, others) = Cut([.. node.Folders.Where(f => !f.IsUnread).Select(Folder)
            .Concat(node.BigFiles.Select(f => new SpaceEntryViewModel(f.Name, f.Path, f.Bytes, node.Bytes, false, SpaceHints.Describe(f.Path), null)))
            .OrderByDescending(e => e.Bytes)]);
        var (unread, moreUnread) = Cut([.. node.Folders.Where(f => f.IsUnread).Select(Folder)]);
        if (node.OtherFiles > 0)
        {
            // Ajoutée après la coupe : cette ligne se voit toujours, à son rang.
            shown.Add(new SpaceEntryViewModel(T("{0:N0} petits fichiers", node.OtherFiles), node.Path, node.OtherBytes, node.Bytes, false, null, null));
        }

        foreach (var entry in shown.OrderByDescending(e => e.Bytes).Concat(unread))
        {
            SpaceEntries.Add(entry);
        }

        if (moreUnread.Count > 0)
        {
            SpaceEntries.Add(new SpaceEntryViewModel(T("{0:N0} autres dossiers non comptés", moreUnread.Count), node.Path, 0, node.Bytes, false, null, null));
        }

        if (others.Count > 0)
        {
            SpaceEntries.Add(new SpaceEntryViewModel(T("{0:N0} autres éléments, plus petits", others.Count), node.Path, others.Sum(e => e.Bytes), node.Bytes, false, null, null));
        }

        OnPropertyChanged(nameof(CurrentPath));
        OnPropertyChanged(nameof(CanGoUp));
        OnPropertyChanged(nameof(HasCurrentFolder));
    }

    /// <summary>Changement de langue : la dernière analyse, au même dossier ; ses lignes sont refaites dans la nouvelle langue, sauf la phrase du haut.</summary>
    private void KeepScanOf(WorkshopViewModel replaced)
    {
        _recycleBin = replaced._recycleBin;
        _recycleBinRead = replaced._recycleBinRead;
        if (replaced._current is not { } node)
        {
            return;
        }

        var root = node;
        while (root.Parent is { } parent)
        {
            root = parent;
        }

        foreach (var file in replaced.LargestFiles)
        {
            LargestFiles.Add(new SpaceEntryViewModel(file.Name, file.Path, file.Bytes, root.Bytes, false, SpaceHints.Describe(file.Path), null));
        }

        OnPropertyChanged(nameof(HasLargestFiles));
        _lastReport = replaced._lastReport;
        ScanStatus = replaced.ScanStatus;
        Show(node);
    }

    private void Open(SpaceEntryViewModel entry)
    {
        if (_current?.Folders.FirstOrDefault(f => f.Path == entry.Path) is { } child)
        {
            Show(child);
        }
    }

    private void GoUp()
    {
        if (_current?.Parent is { } parent)
        {
            Show(parent);
        }
    }

    private async Task RunDiskTestAsync()
    {
        if (Busy)
        {
            return;
        }

        if (IsScanning)
        {
            // Les deux liraient le même disque : le débit serait trop bas, et gardé dans la courbe.
            DiskStatus = T("L'analyse du disque est en cours : attendez la fin ou arrêtez-la.");
            return;
        }

        // Liste pas encore lue (disque lent à répondre, bilan parti tout de suite) : relue ici, comme pour la clé USB.
        if (Drive is null)
        {
            await WithPreparingAsync(ReadDrivesAsync);
        }

        if (Drive is not { Value: var root })
        {
            DiskStatus = T("Aucun disque n'a répondu : le test de vitesse n'a pas été lancé. Réessayez dans quelques secondes.");
            return;
        }

        var folder = string.Equals(Path.GetPathRoot(Path.GetTempPath()), root, StringComparison.OrdinalIgnoreCase) ? Path.GetTempPath() : root;
        long free;
        try
        {
            free = new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DiskStatus = T("Le test n'a pas pu se dérouler : {0}", Maus.Core.Diagnostics.ErrorText.For(ex));
            return;
        }

        if (free < DiskSize.Value + (2L << 30))
        {
            DiskStatus = T("Pas assez de place libre sur {0} pour ce test : il faut {1} de plus que la taille du test.", root, FormatSize(2L << 30));
            return;
        }

        if (!Ask(T("Lancer le test de vitesse du disque ?"), Maus.Core.Reporting.ConfirmationText.Build(T("MAUS va écrire puis relire un fichier temporaire de {0} sur {1}, puis le supprimer. Rien d'autre n'est touché. Le test dure de quelques secondes à une minute.", FormatSize(DiskSize.Value), root), reminder: Maus.Core.Legal.Disclaimer.TestReminder)))
        {
            return;
        }

        await RunGuardedTestAsync(TestTrace.Disk, status => DiskStatus = status, async cancellationToken =>
        {
            DiskStatus = T("Test en cours…");
            var progress = new Progress<DiskSpeedProgress>(p =>
            {
                DiskProgress = p.Percent;
                DiskStatus = T("{0} · {1:0} %", p.Step, p.Percent);
            });
            var size = DiskSize.Value;

            // Lu pendant le test : le résultat s'affiche dès la fin, même si Windows tarde à donner ce nom.
            var disk = Task.Run(() => MeasureHistory.DiskOf(root, new Maus.Core.Platform.WmiCimReader()));
            var result = await DiskSpeedTest.RunAsync(folder, size, progress, cancellationToken);
            DiskProgress = result.Aborted ? DiskProgress : 100;
            if (result.Aborted)
            {
                Report(TestOutcome.Stopped);
                DiskStatus = T("Test interrompu.");
                return;
            }

            Report(TestOutcome.Good);
            DiskStatus = T("Écriture : {0:N0} Mo/s · lecture : {1:N0} Mo/s · accès aléatoires : {2:N0} par seconde ({3:0.00} ms chacun).", result.WriteMegabytesPerSecond, result.ReadMegabytesPerSecond, result.RandomReadsPerSecond, result.RandomLatencyMilliseconds)
                + " " + T("Repères : disque dur 100 à 250 Mo/s et environ 100 accès par seconde ; SSD SATA 450 à 550 Mo/s ; SSD NVMe 2 000 à 7 000 Mo/s et plus, avec des milliers d'accès par seconde. Mesure simple : les chiffres des fabricants, obtenus avec beaucoup de demandes en parallèle, sont plus élevés. Ces repères sont choisis par MAUS, sans source publiée.");
            var name = await MeasureHistory.WithinAsync(disk, TimeSpan.FromSeconds(3));
            SaveScore(new BenchmarkEntry(ScoreTrends.DiskKind(root), result.ReadMegabytesPerSecond ?? 0, true, DateTimeOffset.Now, root, Item: name, TestBytes: size));
        });
    }
}

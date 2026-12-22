using System.Collections.ObjectModel;
using System.Globalization;
using Maus.Core.Platform;
using Maus.Core.Reporting;
using Maus.Core.Workshop;
using static Maus.Core.Localization.Texts;

namespace Maus.App.ViewModels.Workshop;

/// <summary>Une ligne du gestionnaire des tâches à la MAUS.</summary>
public sealed class ProcessRowViewModel(ProcessSample sample, ProcessCatalog catalog, SystemFolders folders) : ObservableObject
{
    public override string ToString() => Name;

    private static readonly LocalFileSystemReader Files = new();

    private (string Category, string What) _explained = catalog.Explain(sample, folders);

    public ProcessSample Sample { get; private set; } = sample;

    /// <summary>Même processus (PID et heure de lancement) relu : la ligne reste, seules ses valeurs changent à l'écran.</summary>
    internal void Update(ProcessSample sample, SystemFolders folders)
    {
        var before = Sample;
        Sample = sample;
        OnPropertyChanged(nameof(Sample));
        if (before.CpuPercent != sample.CpuPercent)
        {
            OnPropertyChanged(nameof(Cpu));
            OnPropertyChanged(nameof(CpuBar));
        }

        if (before.PrivateBytes != sample.PrivateBytes)
        {
            OnPropertyChanged(nameof(Memory));
        }

        if (before.IoBytesPerSecond != sample.IoBytesPerSecond)
        {
            OnPropertyChanged(nameof(Io));
        }

        if (before.GpuPercent != sample.GpuPercent)
        {
            OnPropertyChanged(nameof(Gpu));
        }

        if (before.Path != sample.Path)
        {
            // Le chemin peut arriver après la création de la ligne : l'explication en dépend aussi.
            Trust = ProcessRules.TrustOf(sample, folders);
            _explained = catalog.Explain(sample, folders);
            OnPropertyChanged(nameof(Trust));
            OnPropertyChanged(nameof(TrustLabel));
            OnPropertyChanged(nameof(Category));
            OnPropertyChanged(nameof(What));
            OnPropertyChanged(nameof(Location));
            OnPropertyChanged(nameof(Publisher));
        }
    }

    public int Pid => Sample.Pid;

    public string Name => Sample.Name;

    public string Cpu => CpuText(Sample.CpuPercent);

    internal static string CpuText(double percent) => T("{0} %", percent.ToString("0.0", Culture));

    /// <summary>Largeur de la barre ; rien sous 10 % : elle ne serait qu'un point à côté du chiffre.</summary>
    public double CpuBar => Sample.CpuPercent < 10 ? 0 : Math.Min(60, Sample.CpuPercent * 0.6);

    public string Memory => MemoryText(Sample.PrivateBytes);

    internal static string MemoryText(long bytes) => bytes >= 1073741824
        ? (bytes / 1073741824.0).ToString("0.0 ", Culture) + T("Go")
        : (bytes / 1048576.0).ToString("0 ", Culture) + T("Mo");

    public string Io => IoText(Sample.IoBytesPerSecond);

    internal static string IoText(double bytesPerSecond) => bytesPerSecond >= 1_048_576
        ? T("{0:0.0} Mo/s", bytesPerSecond / 1_048_576)
        : bytesPerSecond > 0 ? T("{0:0} Ko/s", bytesPerSecond / 1024) : "—";

    public string Gpu => Sample.GpuPercent is { } g ? T("{0} %", g.ToString("0", Culture)) : "—";

    public ProcessTrust Trust { get; private set; } = ProcessRules.TrustOf(sample, folders);

    public string TrustLabel => ProcessRules.Describe(Trust);

    public string Category => _explained.Category;

    public string What => ShownText.For(_explained.What)!;

    /// <summary>Lu dans le fichier à la demande : seule la fiche du processus choisi l'affiche.</summary>
    public string Publisher => ProcessRules.DeclaredPublisher(Sample.Path, Files);

    public string Location => Sample.Path ?? T("emplacement protégé (processus système)");

    public string Started => Sample.StartTime is { } start ? start.ToLocalTime().ToString("g", Culture) : "—";

    public string PidText => Pid.ToString(CultureInfo.InvariantCulture);

    public (bool Allowed, string? Reason) Termination => ProcessRules.CanTerminate(Sample, Environment.ProcessId, ProcessRules.CurrentSessionId);

    public bool CanTerminate => Termination.Allowed;

    public string? TerminationNote => Termination.Reason;

}

/// <summary>Une cause de lenteur, avec le module qui aide à la corriger.</summary>
public sealed record CauseViewModel(string Title, string Explanation, string Module, System.Windows.Input.ICommand? OpenModule = null)
{
    public override string ToString() => Title;

    public bool HasModule => OpenModule is not null;

    /// <summary>Mémoire presque pleine : ce qui se lance avec Windows, puis le reste, une ligne chacun. Vide sinon.</summary>
    public string Programs { get; init; } = string.Empty;

    public bool HasPrograms => Programs.Length > 0;

    /// <summary>Le bouton vers les constats du démarrage, où se trouve la correction.</summary>
    public string Startup { get; init; } = string.Empty;

    public System.Windows.Input.ICommand? OpenStartup { get; init; }

    public bool HasStartup => OpenStartup is not null;
}

/// <summary>Données de l'onglet « Processus ».</summary>
public sealed class ProcessListState
{
    public ObservableCollection<ProcessRowViewModel> Rows { get; } = [];

    public ObservableCollection<CauseViewModel> Causes { get; } = [];

    /// <summary>
    /// Affiche ces processus dans cet ordre en gardant les lignes déjà là : un processus se reconnaît à son PID et à son heure de
    /// lancement. La ligne choisie et le focus clavier survivent ainsi à la relecture, toutes les 2 secondes.
    /// </summary>
    public void Show(IReadOnlyList<ProcessSample> samples, ProcessCatalog catalog, SystemFolders folders)
    {
        var known = new Dictionary<(int Pid, DateTime? Start), ProcessRowViewModel>(Rows.Count);
        foreach (var row in Rows)
        {
            known[(row.Pid, row.Sample.StartTime)] = row;
        }

        var wanted = new List<ProcessRowViewModel>(samples.Count);
        foreach (var sample in samples)
        {
            if (known.Remove((sample.Pid, sample.StartTime), out var row))
            {
                row.Update(sample, folders);
            }
            else
            {
                row = new ProcessRowViewModel(sample, catalog, folders);
            }

            wanted.Add(row);
        }

        // Ce qui reste dans « known » a disparu.
        foreach (var gone in known.Values)
        {
            Rows.Remove(gone);
        }

        for (var i = 0; i < wanted.Count; i++)
        {
            if (i < Rows.Count && ReferenceEquals(Rows[i], wanted[i]))
            {
                continue;
            }

            var at = Rows.IndexOf(wanted[i]);
            if (at >= 0)
            {
                Rows.Move(at, i);
            }
            else
            {
                Rows.Insert(i, wanted[i]);
            }
        }

        // Tri choisi d'un clic sur un en-tête : la vue ne le refait pas seule quand seules les valeurs changent.
        if (System.Windows.Data.CollectionViewSource.GetDefaultView(Rows) is { SortDescriptions.Count: > 0 } view)
        {
            view.Refresh();
        }
    }
}

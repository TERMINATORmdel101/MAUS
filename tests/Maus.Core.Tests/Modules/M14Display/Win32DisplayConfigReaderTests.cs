using System.Runtime.InteropServices;
using Maus.Core.Modules.M14Display;
using ModeInfo = Maus.Core.Modules.M14Display.Win32DisplayConfigReader.ModeInfo;
using PathInfo = Maus.Core.Modules.M14Display.Win32DisplayConfigReader.PathInfo;

namespace Maus.Core.Tests.Modules.M14Display;

/// <summary>
/// « Dynamique » dans la réponse de <c>QueryDisplayConfig</c>. Aucun écran réglé ainsi n'a encore été lu en vrai : les réponses de ces essais suivent la
/// page de Microsoft (« DISPLAYCONFIG_PATH_INFO »).
/// </summary>
public class Win32DisplayConfigReaderTests
{
    private const uint Screen = 4357;

    // Drapeaux d'un chemin : actif (1), modes virtuels acceptés (8), « Dynamique » (0x10).
    private const uint Ordinary = 0x9;
    private const uint Dynamic = 0x19;

    /// <summary>Un chemin à 60 Hz ; son mode cible est le premier (16 bits du haut), l'image du bureau le troisième (16 bits du bas).</summary>
    private static PathInfo Path(uint flags = Dynamic, uint index = 0x0000_0002, uint numerator = 60, uint denominator = 1, uint id = Screen) =>
        new() { Flags = flags, TargetLuidLow = 7, TargetId = id, TargetModeInfoIdx = index, RefreshNumerator = numerator, RefreshDenominator = denominator };

    private static ModeInfo Mode(uint numerator = 120, uint denominator = 1, uint type = 2, uint id = Screen, uint adapter = 7) =>
        new() { InfoType = type, Id = id, AdapterLuidLow = adapter, VSyncNumerator = numerator, VSyncDenominator = denominator };

    [Fact]
    public void Dynamic_is_said_by_its_flag_with_the_rate_of_the_path_and_the_rate_of_the_target_mode()
    {
        Assert.Equal(new DynamicRefresh(60, 120), Win32DisplayConfigReader.DynamicOf(Path(), [Mode(), Mode(type: 1), Mode(type: 3)]));
        Assert.Equal(new DynamicRefresh(59.94, 119.88), Win32DisplayConfigReader.DynamicOf(Path(numerator: 5994, denominator: 100), [Mode(11988, 100)]));
    }

    /// <summary>L'index du mode cible n'est dans les 16 bits du haut que si le chemin accepte les modes virtuels ; sinon, il occupe tout le champ.</summary>
    [Theory]
    [InlineData(Dynamic, 0x0001_0000)]
    [InlineData(0x11, 0x0000_0001)]
    public void The_target_mode_is_found_where_the_flags_say(uint flags, uint index) =>
        Assert.Equal(new DynamicRefresh(60, 120), Win32DisplayConfigReader.DynamicOf(Path(flags, index), [Mode(90), Mode(), Mode(90)]));

    /// <summary>Sans le drapeau, jamais « Dynamique », même si les deux fréquences diffèrent ; 165 et 165 : la réponse d'un vrai écran.</summary>
    [Theory]
    [InlineData(165, 165)]
    [InlineData(60, 120)]
    public void An_ordinary_screen_is_never_dynamic(uint path, uint mode) =>
        Assert.Null(Win32DisplayConfigReader.DynamicOf(Path(Ordinary, numerator: path), [Mode(mode)]));

    /// <summary>Une réponse qui ne donne pas clairement deux fréquences, la seconde plus haute : l'écran est jugé comme un écran ordinaire.</summary>
    [Fact]
    public void An_unclear_answer_is_not_dynamic()
    {
        (string Why, PathInfo Path, ModeInfo[] Modes)[] unclear =
        [
            ("aucun mode", Path(), []),
            ("index absent", Path(index: 0xFFFF_FFFF), [Mode()]),
            ("mode d'un autre genre", Path(), [Mode(type: 1)]),
            ("mode d'un autre écran", Path(), [Mode(id: 1)]),
            ("mode d'une autre carte", Path(), [Mode(adapter: 1)]),
            ("fréquence du chemin illisible", Path(denominator: 0), [Mode()]),
            ("fréquence du chemin nulle", Path(numerator: 0), [Mode()]),
            ("fréquence du mode illisible", Path(), [Mode(denominator: 0)]),
            ("deux fois la même fréquence", Path(), [Mode(60)]),
            ("la seconde plus basse", Path(), [Mode(30)]),
        ];

        Assert.All(unclear, answer => Assert.True(Win32DisplayConfigReader.DynamicOf(answer.Path, answer.Modes) is null, answer.Why));
    }

    /// <summary>
    /// Deux écrans, le premier seul sur « Dynamique » : la fréquence affichée vient toujours de la première demande, celle d'avant. La seconde, avec le
    /// drapeau de Windows 11, ne fait que reconnaître « Dynamique », écran par écran ; refusée (Windows plus ancien) ou incomplète, elle ne change rien.
    /// </summary>
    [Fact]
    public void The_windows_11_flag_only_adds_which_screen_is_dynamic()
    {
        (PathInfo[], ModeInfo[]) before = ([Path(Ordinary, numerator: 120), Path(Ordinary, numerator: 165, id: 2)], []);
        (PathInfo[], ModeInfo[]) aware = ([Path(Ordinary, index: 0x0001_0000, numerator: 48, id: 2), Path()], [Mode(), Mode(165, id: 2)]);
        static IEnumerable<(double?, DynamicRefresh?)> Read(Func<uint, (PathInfo[], ModeInfo[])?> query) =>
            Win32DisplayConfigReader.ReadCore(query)!.Select(p => (p.RefreshHz, p.Dynamic));

        Assert.Equal([(120, new DynamicRefresh(60, 120)), (165, null)], Read(flags => flags switch { 0x12 => before, 0x52 => aware, _ => null }));
        Assert.Equal([(120, null), (165, null)], Read(flags => flags == 0x12 ? before : null));
        Assert.Equal([(120, null), (165, null)], Read(flags => flags == 0x12 ? before : ([], [])));
        Assert.Null(Win32DisplayConfigReader.ReadCore(_ => null));
    }

    /// <summary>Tailles et places de <c>wingdi.h</c> : une erreur ferait lire une fausse fréquence, sans rien casser.</summary>
    [Fact]
    public void The_structures_have_the_layout_of_windows()
    {
        static int Place<T>(string field) => (int)Marshal.OffsetOf<T>(field);

        Assert.Equal((72, 64), (Marshal.SizeOf<PathInfo>(), Marshal.SizeOf<ModeInfo>()));
        Assert.Equal((32, 48, 68), (Place<PathInfo>(nameof(PathInfo.TargetModeInfoIdx)), Place<PathInfo>(nameof(PathInfo.RefreshNumerator)), Place<PathInfo>(nameof(PathInfo.Flags))));
        Assert.Equal((0, 4, 8), (Place<ModeInfo>(nameof(ModeInfo.InfoType)), Place<ModeInfo>(nameof(ModeInfo.Id)), Place<ModeInfo>(nameof(ModeInfo.AdapterLuidLow))));
        Assert.Equal((32, 36), (Place<ModeInfo>(nameof(ModeInfo.VSyncNumerator)), Place<ModeInfo>(nameof(ModeInfo.VSyncDenominator))));
    }

    /// <summary>
    /// Lecture réelle, sans rien changer (ou rien, sans écran) : avec le drapeau de Windows 11, le mode cible de chaque écran se retrouve et sa fréquence
    /// est sensée. Le chemin est seulement marqué « Dynamique » dans la copie que lit cet essai, avec une première fréquence d'un dixième de hertz.
    /// </summary>
    [Fact]
    public void The_target_mode_of_a_real_screen_gives_a_sane_rate()
    {
        if (Win32DisplayConfigReader.Query(0x2 | 0x10 | 0x40) is not { } answer)
        {
            return;
        }

        foreach (var real in answer.Paths)
        {
            var path = real;
            (path.Flags, path.RefreshNumerator, path.RefreshDenominator) = (path.Flags | 0x10, 1, 10);
            Assert.True(Win32DisplayConfigReader.DynamicOf(path, answer.Modes) is null or { HighHz: < 1000 });
        }
    }
}

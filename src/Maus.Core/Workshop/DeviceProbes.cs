using System.Runtime.InteropServices;

namespace Maus.Core.Workshop;

/// <summary>Son d'essai des haut-parleurs : 440 Hz pendant 0,8 s, sur la voie gauche, la droite ou les deux.</summary>
public static class TestTone
{
    private const int Rate = 22_050;
    private const int Frames = Rate * 4 / 5;

    public static byte[] Wave(bool left, bool right)
    {
        var bytes = new byte[44 + (Frames * 4)];
        using var writer = new BinaryWriter(new MemoryStream(bytes));
        writer.Write("RIFF"u8);
        writer.Write(36 + (Frames * 4));
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)2);
        writer.Write(Rate);
        writer.Write(Rate * 4);
        writer.Write((short)4);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(Frames * 4);
        for (var i = 0; i < Frames; i++)
        {
            var fade = Math.Min(1, Math.Min(i, Frames - 1 - i) / (Rate * 0.03));
            var sample = (short)(Math.Sin(2 * Math.PI * 440 * i / Rate) * 9000 * fade);
            writer.Write(left ? sample : (short)0);
            writer.Write(right ? sample : (short)0);
        }

        return bytes;
    }
}

/// <summary>Plus grand nombre de mesures de la souris reçues en une seconde.</summary>
public sealed class MouseRate
{
    private long? _windowStart;
    private int _count;

    public int Best { get; private set; }

    public void Add(long milliseconds)
    {
        if (_windowStart is not { } start || milliseconds - start >= 1000)
        {
            _windowStart = milliseconds;
            _count = 0;
        }

        Best = Math.Max(Best, ++_count);
    }
}

/// <summary>Double clic involontaire : deux appuis trop rapprochés pour venir d'un doigt.</summary>
public sealed class ClickBounce
{
    /// <summary>Seuil choisi par MAUS (aucune norme) ; il est annoncé à l'écran.</summary>
    public const int LimitMilliseconds = 60;

    private long? _last;

    public int Count { get; private set; }

    public void Add(long milliseconds)
    {
        if (milliseconds - _last < LimitMilliseconds)
        {
            Count++;
        }

        _last = milliseconds;
    }
}

/// <summary>Messages bruts de la souris pour une fenêtre, seulement quand elle est au premier plan (jamais le clavier).</summary>
public static partial class RawMouse
{
    private const uint Remove = 0x00000001;

    public static bool Listen(nint window) => Register(0, window);

    public static bool Stop() => Register(Remove, 0);

    private static bool Register(uint flags, nint window) =>
        RegisterRawInputDevices([new RawInputDevice { UsagePage = 1, Usage = 2, Flags = flags, Target = window }], 1, (uint)Marshal.SizeOf<RawInputDevice>());

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage;
        public ushort Usage;
        public uint Flags;
        public nint Target;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterRawInputDevices([In] RawInputDevice[] devices, uint count, uint size);
}

/// <summary>Nom d'une touche donné par Windows, dans la disposition active du clavier : « ENTREE », « F10 », « MAJ DROITE ».</summary>
public static partial class KeyNames
{
    /// <summary>
    /// Code de la touche dans le paramètre d'un message du clavier : bits 16 à 23, et bit 24 pour les touches étendues (Entrée du pavé
    /// numérique, Alt et Ctrl de droite). Source : Microsoft Learn, GetKeyNameTextW. 0 si le message n'en porte pas.
    /// </summary>
    public static int ScanCode(nint messageParameter) => (int)(messageParameter >> 16) & 0x1FF;

    /// <summary><c>null</c> si Windows ne nomme pas cette touche.</summary>
    public static string? Read(int scanCode)
    {
        var name = new char[64];
        var length = scanCode == 0 ? 0 : GetKeyNameTextW(scanCode << 16, name, name.Length);
        return length > 0 && new string(name, 0, length).Trim() is { Length: > 0 } text ? text : null;
    }

    [LibraryImport("user32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetKeyNameTextW(int messageParameter, [Out] char[] name, int size);
}

/// <summary>État de la batterie d'après Windows, et autonomie estimée d'après une mesure de décharge.</summary>
public static partial class BatteryProbe
{
    private const byte NoBattery = 128;
    private const byte UnknownBattery = 255;

    /// <param name="OnBattery"><c>null</c> : Windows ne dit pas si le PC est sur secteur ou sur batterie.</param>
    public sealed record State(bool HasBattery, bool? OnBattery, int? Percent);

    public static State Read() => GetSystemPowerStatus(out var status)
        ? From(status.AcLineStatus, status.BatteryFlag, status.BatteryLifePercent)
        : new State(false, null, null);

    /// <summary>Une batterie est-elle là ? <c>null</c> si Windows ne le sait pas ou ne répond pas : ce n'est pas « aucune ».</summary>
    public static bool? Detected() => GetSystemPowerStatus(out var status) ? DetectedFrom(status.BatteryFlag) : null;

    internal static bool? DetectedFrom(byte batteryFlag) => batteryFlag == UnknownBattery ? null : batteryFlag != NoBattery;

    /// <summary>
    /// Valeurs de Windows : secteur 0 (non), 1 (oui) ou 255 (inconnu) ; état de la batterie 128 (aucune) ou 255 (inconnu : rien n'est dit
    /// d'elle). Source : Microsoft Learn, SYSTEM_POWER_STATUS.
    /// </summary>
    internal static State From(byte acLineStatus, byte batteryFlag, byte percent) => batteryFlag == NoBattery
        ? new State(false, false, null)
        : batteryFlag == UnknownBattery ? new State(false, OnBatteryFrom(acLineStatus), null)
        : new State(true, OnBatteryFrom(acLineStatus), percent <= 100 ? percent : null);

    /// <summary>
    /// Windows dit-il que sa « batterie » est un onduleur (capacités d'alimentation : onduleur présent, ou batteries de courte durée) ?
    /// Même lecture que le Module 5. Lecture seule ; <c>false</c> si Windows ne répond pas.
    /// </summary>
    public static bool LooksLikeUps() => new Maus.Core.Modules.M05Power.Win32PowerPlatform().GetCapabilities() is { UpsPresent: true } or { BatteriesAreShortTerm: true };

    /// <summary>Le secteur est un autre champ de Windows que la batterie : il reste lu même quand l'état de la batterie est inconnu.</summary>
    private static bool? OnBatteryFrom(byte acLineStatus) => acLineStatus switch { 0 => true, 1 => false, _ => null };

    /// <summary>
    /// Temps restant si la décharge continue au même rythme ; <c>null</c> si la batterie n'a pas assez baissé pour le dire. Windows donne
    /// la charge au pour cent près : une baisse lue de 4 vaut entre 3 et 5. D'où deux bornes ; pas de borne haute pour une baisse de 1,
    /// qui peut être presque nulle.
    /// </summary>
    public static (TimeSpan Least, TimeSpan? Most)? Remaining(int startPercent, int endPercent, TimeSpan elapsed)
    {
        var drop = startPercent - endPercent;
        return drop <= 0 || endPercent < 0 ? null
            : (elapsed * (endPercent / (drop + 1.0)), drop == 1 ? null : elapsed * (endPercent / (drop - 1.0)));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte AcLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemPowerStatus(out PowerStatus status);
}

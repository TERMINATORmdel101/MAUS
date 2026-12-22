using System.Runtime.InteropServices;

namespace Maus.Core.Platform;

/// <summary>
/// Empêche la mise en veille de Windows pendant un test ou une réparation de Windows (sinon un test de plusieurs heures s'arrêterait
/// avec la veille programmée). <c>SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED)</c> : l'état reste en vigueur jusqu'au prochain
/// appel avec <c>ES_CONTINUOUS</c> (documentation Microsoft). L'écran, lui, peut s'éteindre. Cet état appartient au fil qui le demande :
/// <see cref="Begin"/> et <see cref="End"/> s'appellent tous deux sur le fil de l'interface.
/// </summary>
public static partial class KeepAwake
{
    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;

    private static readonly Requests Current = new(flags => OperatingSystem.IsWindows() ? SetThreadExecutionState(flags) : 0);

    /// <summary>Au moins un travail demande encore à Windows de rester éveillé.</summary>
    internal static bool IsHeld => Current.IsHeld;

    /// <summary>Demande à Windows de rester éveillé ; <c>false</c> si l'appel a échoué. À rendre par <see cref="End"/> dans tous les cas.</summary>
    public static bool Begin() => Current.Begin();

    /// <summary>Fin d'un travail : la veille programmée reprend quand plus aucun autre ne la retient.</summary>
    public static void End() => Current.End();

    /// <summary>Compte les demandes : un test qui finit ne rend pas la veille tant qu'une réparation continue, et l'inverse.</summary>
    internal sealed class Requests(Func<uint, uint> set)
    {
        private int _count;

        public bool IsHeld => _count > 0;

        public bool Begin()
        {
            _count++;
            return set(EsContinuous | EsSystemRequired) != 0;
        }

        public void End()
        {
            if (_count > 0 && --_count == 0)
            {
                _ = set(EsContinuous);
            }
        }
    }

    [LibraryImport("kernel32.dll")]
    private static partial uint SetThreadExecutionState(uint flags);
}

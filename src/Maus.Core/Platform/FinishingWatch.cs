namespace Maus.Core.Platform;

/// <summary>
/// Suit la fin d'un MAUS fermé qui termine ce qu'il avait commencé (<see cref="SingleInstance.IsAnotherFinishing"/>) : on attend tant
/// qu'il travaille, puis encore un court instant, le temps que son processus s'arrête.
/// </summary>
/// <param name="tryTakeLock">Essaie de prendre le verrou de la fenêtre unique, sans attendre.</param>
/// <param name="isFinishing">L'autre MAUS travaille encore.</param>
public sealed class FinishingWatch(Func<bool> tryTakeLock, Func<bool> isFinishing, TimeProvider? clock = null)
{
    /// <summary>Après l'opération, MAUS rend ses capteurs et sa mesure d'images : quelques secondes chacun, au plus.</summary>
    public static readonly TimeSpan ExitTime = TimeSpan.FromSeconds(15);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private long? _finishedAt;

    /// <summary>L'autre MAUS est parti : le verrou est à nous.</summary>
    public bool Taken { get; private set; }

    /// <summary>Faux : verrou obtenu, ou opération finie depuis <see cref="ExitTime"/> sans que l'autre MAUS soit parti.</summary>
    public bool KeepWaiting()
    {
        if (Taken || tryTakeLock())
        {
            Taken = true;
            return false;
        }

        if (isFinishing())
        {
            _finishedAt = null;
            return true;
        }

        _finishedAt ??= _clock.GetTimestamp();
        return _clock.GetElapsedTime(_finishedAt.Value) < ExitTime;
    }
}

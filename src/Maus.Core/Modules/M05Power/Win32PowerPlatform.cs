using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Maus.Core.Modules.M05Power;

/// <summary>
/// Implémentation réelle par P/Invoke. Uniquement des fonctions de lecture : <c>PowerGetActiveScheme</c>,
/// <c>CallNtPowerInformation</c> (niveau SystemPowerCapabilities), abonnement temporaire au mode effectif,
/// <c>DevicePowerEnumDevices</c> et <c>GetLogicalProcessorInformationEx</c>.
/// </summary>
internal sealed partial class Win32PowerPlatform : IPowerPlatform
{
    private const int SystemPowerCapabilitiesLevel = 4;
    private const uint EffectivePowerModeV2 = 2;
    private const int RelationProcessorCore = 0;

    // powrprof.h : DEVICEPOWER_FILTER_DEVICES_PRESENT et DEVICEPOWER_FILTER_WAKEENABLED.
    private const uint PresentDevicesArmedForWake = 0x20000000 | 0x08000000;
    private const int NoMoreItems = 259;
    private const int MaxDevices = 1000;

    /// <summary>Abonnements en cours, indexés par un identifiant passé comme contexte au rappel natif.</summary>
    private static readonly ConcurrentDictionary<nint, TaskCompletionSource<int>> PendingModes = new();
    private static long _nextRegistration;

    public Guid? GetActiveScheme() => Platform.PowerSchemeNative.ReadActive();

    public unsafe PowerCapabilities? GetCapabilities()
    {
        var buffer = new byte[PowerCapabilities.NativeSize];
        fixed (byte* output = buffer)
        {
            if (CallNtPowerInformation(SystemPowerCapabilitiesLevel, null, 0, output, (uint)buffer.Length) != 0)
            {
                return null;
            }
        }

        return PowerCapabilities.Parse(buffer);
    }

    public async Task<EffectivePowerMode?> GetEffectivePowerModeAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var id = (nint)Interlocked.Increment(ref _nextRegistration);
        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        PendingModes[id] = completion;
        var handle = (nint)0;
        try
        {
            if (Register(id, out handle) != 0)
            {
                return null;
            }

            // Le rappel est invoqué une première fois dès l'abonnement, avec le mode courant.
            var mode = await completion.Task.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
            return Enum.IsDefined((EffectivePowerMode)mode) ? (EffectivePowerMode)mode : null;
        }
        catch (TimeoutException)
        {
            return null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
        finally
        {
            if (handle != 0)
            {
                _ = PowerUnregisterFromEffectivePowerModeNotifications(handle);
            }

            PendingModes.TryRemove(id, out _);
        }
    }

    public unsafe int? GetEfficiencyClassCount()
    {
        uint length = 0;
        _ = GetLogicalProcessorInformationEx(RelationProcessorCore, null, ref length);
        if (length == 0)
        {
            return null;
        }

        var buffer = new byte[length];
        fixed (byte* pointer = buffer)
        {
            if (!GetLogicalProcessorInformationEx(RelationProcessorCore, pointer, ref length))
            {
                return null;
            }
        }

        return ProcessorTopology.CountEfficiencyClasses(buffer.AsSpan(0, (int)length));
    }

    public unsafe IReadOnlyList<string>? GetWakeArmedDevices()
    {
        if (!DevicePowerOpen(0))
        {
            return null;
        }

        try
        {
            var names = new List<string>();
            var buffer = new char[1024];
            for (uint index = 0; index < MaxDevices; index++)
            {
                var size = (uint)(buffer.Length * sizeof(char));
                fixed (char* output = buffer)
                {
                    if (!DevicePowerEnumDevices(index, PresentDevicesArmedForWake, 0, output, ref size))
                    {
                        return Marshal.GetLastPInvokeError() == NoMoreItems ? names : null;
                    }
                }

                var name = buffer.AsSpan();
                var end = name.IndexOf('\0');
                names.Add(new string(end < 0 ? name : name[..end]));
            }

            return names;
        }
        finally
        {
            _ = DevicePowerClose();
        }
    }

    /// <summary>Séparé de la méthode asynchrone : un pointeur de fonction exige un contexte unsafe, interdit avec await.</summary>
    private static unsafe int Register(nint id, out nint handle)
    {
        nint registration = 0;
        var result = PowerRegisterForEffectivePowerModeNotifications(EffectivePowerModeV2, &OnEffectivePowerModeChanged, id, &registration);
        handle = registration;
        return result;
    }

    /// <summary>Un rappel tardif (après désabonnement) ne trouve plus son identifiant et est ignoré.</summary>
    [UnmanagedCallersOnly]
    private static void OnEffectivePowerModeChanged(int mode, nint context)
    {
        if (PendingModes.TryGetValue(context, out var completion))
        {
            completion.TrySetResult(mode);
        }
    }

    [LibraryImport("powrprof.dll")]
    private static unsafe partial int CallNtPowerInformation(int informationLevel, void* inputBuffer, uint inputBufferLength, void* outputBuffer, uint outputBufferLength);

    [LibraryImport("powrprof.dll")]
    private static unsafe partial int PowerRegisterForEffectivePowerModeNotifications(uint version, delegate* unmanaged<int, nint, void> callback, nint context, nint* registrationHandle);

    [LibraryImport("powrprof.dll")]
    private static partial int PowerUnregisterFromEffectivePowerModeNotifications(nint registrationHandle);

    [LibraryImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool DevicePowerOpen(uint debugMask);

    [LibraryImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static unsafe partial bool DevicePowerEnumDevices(uint queryIndex, uint queryInterpretationFlags, uint queryFlags, void* returnBuffer, ref uint bufferSize);

    [LibraryImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool DevicePowerClose();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetLogicalProcessorInformationEx(int relationshipType, void* buffer, ref uint returnedLength);
}

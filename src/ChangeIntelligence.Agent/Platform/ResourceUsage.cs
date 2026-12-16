using System.Diagnostics;

namespace ChangeIntelligence.Agent.Platform;

/// <summary>Consommation du processus de l'agent, journalisée périodiquement pour le pilote.</summary>
public sealed record ResourceUsage(double WorkingSetMb, double ManagedHeapMb, TimeSpan TotalCpu, int ThreadCount)
{
    public static ResourceUsage Capture()
    {
        using var process = Process.GetCurrentProcess();
        return new ResourceUsage(
            process.WorkingSet64 / 1024.0 / 1024.0,
            GC.GetTotalMemory(forceFullCollection: false) / 1024.0 / 1024.0,
            process.TotalProcessorTime,
            process.Threads.Count);
    }
}

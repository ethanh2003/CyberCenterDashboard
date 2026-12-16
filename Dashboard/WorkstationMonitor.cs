namespace CyberCenterDashboard;

internal static class WorkstationMonitor
{
    internal static async Task Read(string[] hosts, Func<WorkstationInfo, Task> receive,
        CancellationToken token)
    {
        var remaining = hosts.ToHashSet(StringComparer.OrdinalIgnoreCase);
        await ManagementWorker.Read<WorkstationInfo>("Read-WorkstationInfo.ps1", hosts, async info =>
        {
            if (remaining.Remove(info.Hostname))
                await receive(info);
        }, TimeSpan.FromSeconds(60), token);

        foreach (var host in remaining)
        {
            if (token.IsCancellationRequested)
                break;
            await receive(new WorkstationInfo { Hostname = host });
        }
    }
}

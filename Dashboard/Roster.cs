using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace CyberCenterDashboard;

public sealed record Workstation(string Label, string Hostname, int Port);

internal static partial class Roster
{
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_-]{0,47}$")]
    private static partial Regex Key();

    [GeneratedRegex(@"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?$")]
    private static partial Regex HostSegment();

    internal static Workstation[] Load(string path)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };
        var entries = JsonSerializer.Deserialize<Workstation[]>(File.ReadAllText(path), options);
        if (entries is not { Length: 20 })
            throw new InvalidDataException("The roster must contain exactly 20 workstations.");

        var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (entry?.Label is not { } label || !Key().IsMatch(label) ||
                entry.Hostname is not { Length: > 0 and <= 253 } host ||
                !host.Split('.').All(segment => HostSegment().IsMatch(segment)) ||
                entry.Port is < 1 or > 65535 ||
                !labels.Add(label) || !hosts.Add(host))
                throw new InvalidDataException("The roster has a malformed entry or duplicate label or hostname.");
        }
        return entries;
    }
}

using System.Globalization;
using System.Text;

namespace CyberCenterDashboard;

internal sealed record WorkstationInfo
{
    public string Hostname { get; init; } = "";
    public bool ConsoleKnown { get; init; }
    public string? Username { get; init; }
    public string? SessionId { get; init; }
    public string? SessionState { get; init; }
    public string? Idle { get; init; }
    public string? SignIn { get; init; }
    public string? WindowsEdition { get; init; }
    public string? WindowsBuild { get; init; }
    public DateTimeOffset? LastBoot { get; init; }
    public string? Model { get; init; }
    public ulong? TotalMemoryBytes { get; init; }
    public ulong? FreeMemoryKb { get; init; }
    public string? SystemDrive { get; init; }
    public ulong? DiskSizeBytes { get; init; }
    public ulong? DiskFreeBytes { get; init; }
    public DateTimeOffset CheckedAt { get; init; } = DateTimeOffset.UtcNow;

    internal string UserText => !ConsoleKnown ? "User unknown" :
        string.IsNullOrWhiteSpace(Username) ? "No user signed in" : Username[(Username.LastIndexOf('\\') + 1)..];

    internal string FormatDetails()
    {
        var rows = new StringBuilder();
        rows.AppendLine($"Console user  {(ConsoleKnown && !string.IsNullOrWhiteSpace(Username) ? Username : UserText)}");
        if (!string.IsNullOrWhiteSpace(Username))
        {
            rows.AppendLine($"Session state  {OrUnknown(SessionState)}");
            rows.AppendLine($"Signed in  {OrUnknown(SignIn)}");
            rows.AppendLine($"Idle  {FormatIdle(Idle)}");
        }

        rows.AppendLine();
        rows.AppendLine($"Windows  {OrUnknown(WindowsEdition)}{(string.IsNullOrEmpty(WindowsBuild) ? "" : $" (build {WindowsBuild})")}");
        rows.AppendLine($"Last boot  {LastBoot?.ToLocalTime().ToString("g") ?? "Unknown"}");
        rows.AppendLine($"Model  {OrUnknown(Model)}");
        rows.AppendLine($"RAM  {FormatCapacity(FreeMemoryKb * 1024, TotalMemoryBytes, "available")}");
        rows.AppendLine($"System drive{(SystemDrive is null ? "" : $" {SystemDrive}")}  {FormatCapacity(DiskFreeBytes, DiskSizeBytes, "free")}");
        rows.Append($"Details checked  {CheckedAt.ToLocalTime():HH:mm:ss}");
        return rows.ToString();
    }

    private static string OrUnknown(string? text) => string.IsNullOrWhiteSpace(text) ? "Unknown" : text;

    private static string FormatCapacity(ulong? available, ulong? total, string label) => (available, total) switch
    {
        ({ } free, { } size) => $"{FormatSize(free)} {label} of {FormatSize(size)}",
        ({ } free, null) => $"{FormatSize(free)} {label}",
        (null, { } size) => $"{FormatSize(size)} total",
        _ => "Unknown"
    };

    private static string FormatSize(ulong? bytes) => bytes is { } value
        ? $"{value / 1_073_741_824d:0.#} GiB"
        : "Unknown";

    private static string FormatIdle(string? value)
    {
        if (value is "." || string.Equals(value, "none", StringComparison.OrdinalIgnoreCase))
            return "Under 1 min";
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes))
            return $"{minutes} min";
        if (value is null)
            return "Unknown";

        // Windows uses hours:minutes, with an optional days+ prefix.
        var parts = value.Replace('+', ':').Split(':');
        if (parts.Length is 2 or 3 && parts.All(part => int.TryParse(part, NumberStyles.None,
            CultureInfo.InvariantCulture, out _)))
        {
            var days = parts.Length == 3 ? $"{int.Parse(parts[0], CultureInfo.InvariantCulture)} d " : "";
            return $"{days}{int.Parse(parts[^2], CultureInfo.InvariantCulture)} h {int.Parse(parts[^1], CultureInfo.InvariantCulture)} min";
        }
        return OrUnknown(value);
    }
}

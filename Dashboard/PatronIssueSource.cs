using System.IO;
using System.Text.Json;

namespace CyberCenterDashboard;

internal sealed record PatronIssueSource(string AccessFrontend, string IssueDatabase, string AccountDomain)
{
    internal static PatronIssueSource? Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "issue-log.json");
        if (!File.Exists(path))
            return null;

        var source = JsonSerializer.Deserialize<PatronIssueSource>(File.ReadAllText(path),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (source is null || !IsDatabasePath(source.AccessFrontend) || !IsDatabasePath(source.IssueDatabase) ||
            string.IsNullOrWhiteSpace(source.AccountDomain))
            throw new InvalidDataException("Check the Access database paths and account domain in issue-log.json.");
        return source;
    }

    internal string? GetUserId(string? account)
    {
        if (string.IsNullOrWhiteSpace(account))
            return null;
        var separator = account.IndexOf('\\');
        if (separator <= 0 || !account[..separator].Equals(AccountDomain, StringComparison.OrdinalIgnoreCase))
            return null;
        var userId = account[(separator + 1)..];
        return userId.Length is > 0 and <= 255 && !userId.Contains('\\') ? userId : null;
    }

    internal Task ReadFlags(string[] userIds, Func<PatronIssueFlag, Task> receive, CancellationToken token) =>
        ManagementWorker.Read("Read-PatronIssueFlags.ps1", new { AccessFrontend, IssueDatabase, UserIds = userIds },
            receive, TimeSpan.FromSeconds(15), token);
    private static bool IsDatabasePath(string? path) => !string.IsNullOrWhiteSpace(path) &&
        Path.IsPathFullyQualified(path) && Path.GetExtension(path).Equals(".accdb", StringComparison.OrdinalIgnoreCase);
}

internal sealed record PatronIssueFlag(string UserId, bool HasPriorIssue);
internal sealed record PatronLogin(string UserId, string? SessionId, string? SignIn);

namespace CyberCenterDashboard;

internal enum SessionResult
{
    Success, Waiting, Unavailable, Timeout, Unsupported, Cancelled
}

internal static class ConnectionStatus
{
    internal static string Name(SessionResult result) => result switch
    {
        SessionResult.Success => "Available",
        SessionResult.Waiting or SessionResult.Cancelled => "Waiting",
        SessionResult.Unsupported => "Unsupported security",
        _ => "Unavailable"
    };

    internal static string Detail(SessionResult result) => result switch
    {
        SessionResult.Unsupported => "The workstation does not offer VNC access without a password.",
        SessionResult.Timeout => "The workstation did not complete the connection or first frame within 10 seconds.",
        SessionResult.Unavailable => "The connection could not be opened or was interrupted.",
        _ => Name(result)
    };
}

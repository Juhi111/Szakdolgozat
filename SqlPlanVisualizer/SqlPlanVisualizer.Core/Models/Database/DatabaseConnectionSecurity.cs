using System.Net;
using SqlPlanVisualizer.Core.Enums;

namespace SqlPlanVisualizer.Core.Models.Database;

public static class DatabaseConnectionSecurity
{
    public static bool NeedsTlsWarning(DatabaseConnectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.TlsMode != DatabaseTlsMode.Disable)
            return false;
        string host = options.Host?.Trim() ?? string.Empty;
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!IPAddress.TryParse(host, out var address))
            return true;
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        return !IPAddress.IsLoopback(address);
    }
}

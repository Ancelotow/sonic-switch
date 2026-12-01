namespace SonicSwitch.Core;

public sealed class VpnException(string message) : Exception(message);

public sealed record VpnProfile
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; init; } = "";
    public string Server { get; init; } = "";
    public string Username { get; init; } = "";
    public string Domain { get; init; } = "";
    public bool Favorite { get; init; }

    public const string DefaultDomain = "LocalDomain";

    /// <summary>Trims fields and checks the server address. NetExtender needs a server, user and domain.</summary>
    public VpnProfile Validated()
    {
        var name = Name.Trim();
        var username = Username.Trim();
        var domain = Domain.Trim();
        var server = Server.Trim();
        if (name.Length == 0) throw new VpnException("Indique un nom pour ce profil.");
        if (username.Length == 0) throw new VpnException("Indique l’utilisateur de ce profil.");
        if (domain.Length == 0) domain = DefaultDomain;
        return this with { Name = name, Username = username, Domain = domain, Server = NormalizeServer(server) };
    }

    public static string NormalizeServer(string server)
    {
        var address = server.Contains("://") ? server : "https://" + server;
        if (server.Length == 0 || server.Any(char.IsWhiteSpace)
            || !Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != "https"
            || uri.Host.Length == 0 || uri.UserInfo.Length > 0 || uri.Query.Length > 0
            || uri.Fragment.Length > 0 || uri.AbsolutePath != "/")
            throw new VpnException("Serveur invalide. Utilise un nom d’hôte ou une IP, avec un port facultatif, sans chemin ni identifiants.");
        var host = uri.HostNameType == UriHostNameType.IPv6 ? $"[{uri.IdnHost}]" : uri.IdnHost;
        // Keep any port written, even 443: NECLI's default is not the https one, so dropping it changes the server.
        var authority = address[(address.IndexOf("://") + 3)..].TrimEnd('/');
        return System.Text.RegularExpressions.Regex.IsMatch(authority, @":\d+$") ? $"{host}:{uri.Port}" : host;
    }

    public static IEnumerable<VpnProfile> Sorted(IEnumerable<VpnProfile> profiles) =>
        profiles.OrderByDescending(p => p.Favorite).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase);
}

namespace SonicSwitch.Core;

public interface IVpnTransport
{
    Task EnsureClientAvailableAsync(CancellationToken ct);
    Task<VpnState> StatusAsync(CancellationToken ct);
    Task DisconnectAsync(CancellationToken ct);
    /// <summary>Runs NECLI connect. Returns once it reports a tunnel; throws with its message otherwise.</summary>
    Task ConnectAsync(VpnProfile profile, string password, Func<string, Task<string?>> askCode, CancellationToken ct);
}

public enum ConnectionStage { Disconnecting, Connecting }

/// <summary>NetExtender holds one tunnel at a time: switching means disconnect, confirm, then connect.</summary>
public sealed class VpnConnector(IVpnTransport transport, TimeSpan? disconnectTimeout = null,
                                 TimeSpan? connectionTimeout = null, TimeSpan? pollInterval = null)
{
    readonly TimeSpan disconnectTimeout = disconnectTimeout ?? TimeSpan.FromSeconds(20);
    readonly TimeSpan connectionTimeout = connectionTimeout ?? TimeSpan.FromMinutes(2);
    readonly TimeSpan pollInterval = pollInterval ?? TimeSpan.FromSeconds(1);
    int busy;

    /// <summary>Profile connected by this app, if NetExtender still reports a tunnel.</summary>
    public Guid? ActiveProfile { get; private set; }

    public async Task ConnectAsync(VpnProfile profile, string? password, Func<string, Task<string?>> askCode,
                                   Action<ConnectionStage> progress, CancellationToken ct)
    {
        await Exclusive(async () =>
        {
            profile = profile.Validated();
            if (string.IsNullOrEmpty(password))
                throw new VpnException("Aucun mot de passe enregistré pour ce profil. Modifie le profil pour l’ajouter.");
            await transport.EnsureClientAvailableAsync(ct);
            var state = await transport.StatusAsync(ct);
            if (state == VpnState.Connected && ActiveProfile == profile.Id) return;
            progress(ConnectionStage.Disconnecting);
            await StopAndWaitAsync(state, ct);
            progress(ConnectionStage.Connecting);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(connectionTimeout);
            try { await transport.ConnectAsync(profile, password, askCode, timeout.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new VpnException("Connexion non confirmée après 2 minutes. Vérifie le serveur, les identifiants ou le code MFA.");
            }
            if (await transport.StatusAsync(ct) != VpnState.Connected)
                throw new VpnException("NetExtender n’a pas confirmé le tunnel. Consulte le journal NetExtender.");
            ActiveProfile = profile.Id;
        });
    }

    public Task DisconnectAsync(CancellationToken ct) =>
        Exclusive(async () => await StopAndWaitAsync(await transport.StatusAsync(ct), ct));

    /// <summary>
    /// Forgets the active profile when NetExtender no longer reports a tunnel. When a tunnel runs to
    /// a server the active profile does not point at (opened outside this app, or before it started),
    /// adopts the only saved profile with that host.
    /// shortcut: compares hosts as written, so a profile saved by name does not match a server shown as IP; resolve DNS if needed.
    /// </summary>
    public void Observe(VpnState state, string? server = null, IEnumerable<VpnProfile>? profiles = null)
    {
        if (state == VpnState.Disconnected) { ActiveProfile = null; return; }
        if (state != VpnState.Connected || server is null || profiles is null) return;
        var host = Host(server);
        if (host is null) return; // unparsable server: null == null would match any profile with a bad host
        var list = profiles.ToList();
        if (list.Any(p => p.Id == ActiveProfile && Host(p.Server) == host)) return;
        var matches = list.Where(p => Host(p.Server) == host).Take(2).ToList();
        ActiveProfile = matches.Count == 1 ? matches[0].Id : null;
    }

    static string? Host(string server) =>
        Uri.TryCreate(server.Contains("://") ? server : "https://" + server, UriKind.Absolute, out var uri)
            ? uri.IdnHost.ToLowerInvariant() : null;

    async Task StopAndWaitAsync(VpnState state, CancellationToken ct)
    {
        if (state == VpnState.Unknown)
            throw new VpnException("État NetExtender inconnu. Aucun basculement effectué.");
        if (state == VpnState.Disconnected) { ActiveProfile = null; return; }
        await transport.DisconnectAsync(ct);
        var deadline = DateTime.UtcNow + disconnectTimeout;
        while (DateTime.UtcNow < deadline)
        {
            if (await transport.StatusAsync(ct) == VpnState.Disconnected) { ActiveProfile = null; return; }
            await Task.Delay(pollInterval, ct);
        }
        throw new VpnException("Le VPN précédent reste actif. Aucun autre VPN n’a été lancé.");
    }

    async Task Exclusive(Func<Task> action)
    {
        if (Interlocked.Exchange(ref busy, 1) == 1) throw new VpnException("Une opération VPN est déjà en cours.");
        try { await action(); }
        finally { Volatile.Write(ref busy, 0); }
    }
}

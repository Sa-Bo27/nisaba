using System.Net;
using System.Net.Sockets;

namespace ChangeIntelligence.Infrastructure.Ai.Http;

/// <summary>
/// Client HTTP vers le serveur de modèles local, qui ne peut joindre que la boucle locale : sans proxy (un proxy
/// d'entreprise recevrait les prompts), sans redirection, et chaque connexion vérifie que l'adresse résolue est
/// bien locale (même si « localhost » était détourné vers une autre adresse).
/// </summary>
public static class LoopbackHttpClient
{
    /// <returns>Message d'erreur, ou null si l'adresse est acceptée (http, hôte local, sans identifiants ni chemin).</returns>
    public static string? Validate(string? endpoint)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri))
        {
            return "adresse invalide (attendu : http://127.0.0.1:11434)";
        }

        if (uri.Scheme != Uri.UriSchemeHttp)
        {
            return "seul http:// est accepté (serveur local)";
        }

        if (uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0 || uri.AbsolutePath != "/")
        {
            return "l'adresse ne doit contenir ni identifiants, ni chemin, ni paramètres";
        }

        var host = uri.Host.Trim('[', ']');
        var isLoopback = host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address));
        return isLoopback ? null : "le serveur de modèles doit être local (127.0.0.1, ::1 ou localhost) : rien ne doit quitter le poste";
    }

    public static HttpClient Create(string endpoint, TimeSpan timeout, HttpMessageHandler? handler = null)
    {
        if (Validate(endpoint) is { } error)
        {
            throw new ArgumentException(error, nameof(endpoint));
        }

        var client = new HttpClient(handler ?? CreateHandler(), disposeHandler: true)
        {
            BaseAddress = new Uri(endpoint),
            Timeout = timeout,
            MaxResponseContentBufferSize = 1024 * 1024,
        };
        return client;
    }

    private static SocketsHttpHandler CreateHandler() => new()
    {
        UseProxy = false,
        AllowAutoRedirect = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        ConnectCallback = ConnectLoopbackAsync,
    };

    private static async ValueTask<Stream> ConnectLoopbackAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var host = context.DnsEndPoint.Host.Trim('[', ']');
        var addresses = IPAddress.TryParse(host, out var literal)
            ? [literal]
            : await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
        var loopback = addresses.Where(IPAddress.IsLoopback).ToArray();
        if (loopback.Length == 0)
        {
            throw new HttpRequestException($"Connexion refusée : « {host} » ne désigne pas une adresse locale.");
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(loopback, context.DnsEndPoint.Port, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}

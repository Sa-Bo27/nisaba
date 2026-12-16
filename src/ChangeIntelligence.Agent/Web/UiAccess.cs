using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ChangeIntelligence.Agent.Web;

/// <summary>Adresse de l'interface, publiée dans ui.json pour <c>--open</c> et les diagnostics.</summary>
public sealed record UiEndpoint(string Url, int Port, int ProcessId, DateTimeOffset StartedAtUtc);

/// <summary>Accès à l'interface locale : jeton secret, choix du port, publication de l'adresse.</summary>
public static class UiAccess
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    /// <summary>Jeton fourni par le processus parent (AppHost Aspire en développement).</summary>
    public const string TokenVariable = "NISABA_UI_TOKEN";

    /// <summary>
    /// Lit le jeton, ou le crée (256 bits aléatoires). Le fichier est dans le profil de l'utilisateur :
    /// un autre compte du poste ne peut pas le lire. Sous Unix, ses droits sont restreints à 600.
    /// </summary>
    public static string LoadOrCreateToken(string tokenFile)
    {
        // Développement sous Aspire : l'AppHost fournit un jeton éphémère, le fichier de l'utilisateur n'est pas touché.
        var provided = Environment.GetEnvironmentVariable(TokenVariable);
        if (provided is { Length: >= 32 })
        {
            return provided;
        }

        if (File.Exists(tokenFile))
        {
            var existing = File.ReadAllText(tokenFile).Trim();
            if (existing.Length >= 32)
            {
                return existing;
            }
        }

        var token = Base64Url(RandomNumberGenerator.GetBytes(32));
        File.WriteAllText(tokenFile, token);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(tokenFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        return token;
    }

    /// <summary>Comparaison en temps constant : la durée ne révèle rien du jeton attendu.</summary>
    public static bool IsValid(string? candidate, string token) =>
        candidate is not null
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(candidate), Encoding.UTF8.GetBytes(token));

    /// <summary>Port configuré s'il est libre sur 127.0.0.1, sinon 0 (Kestrel choisit un port libre).</summary>
    public static int ChoosePort(int preferredPort)
    {
        if (preferredPort == 0)
        {
            return 0;
        }

        try
        {
            var probe = new TcpListener(IPAddress.Loopback, preferredPort);
            probe.Start();
            probe.Stop();
            return preferredPort;
        }
        catch (SocketException)
        {
            return 0;
        }
    }

    public static void WriteEndpoint(string endpointFile, UiEndpoint endpoint) =>
        File.WriteAllText(endpointFile, JsonSerializer.Serialize(endpoint, JsonOptions));

    public static UiEndpoint? ReadEndpoint(string endpointFile)
    {
        try
        {
            return File.Exists(endpointFile)
                ? JsonSerializer.Deserialize<UiEndpoint>(File.ReadAllText(endpointFile), JsonOptions)
                : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// URL à ouvrir dans le navigateur : l'interface échange le code contre une session puis le retire de l'adresse.
    /// Le code passe par la ligne de commande du navigateur (visible des outils de supervision et des journaux
    /// de sécurité) : c'est pourquoi ce n'est jamais le jeton, mais un code à usage unique et de courte durée.
    /// </summary>
    public static string LaunchUrl(UiEndpoint endpoint, string launchCode) => $"{endpoint.Url}/#code={launchCode}";

    /// <summary>
    /// Code de lancement pour <c>--open</c> : « nonce.secondes.signature », signé par HMAC-SHA256 avec le jeton.
    /// <c>--open</c> le fabrique seul, sans contacter l'agent : le jeton ne quitte jamais le profil de l'utilisateur.
    /// </summary>
    public static string CreateLaunchCode(string token, DateTimeOffset nowUtc)
    {
        var nonce = Base64Url(RandomNumberGenerator.GetBytes(16));
        var seconds = nowUtc.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        return $"{nonce}.{seconds}.{Sign(token, nonce, seconds)}";
    }

    /// <summary>Vérifie la signature d'un code de lancement ; la fraîcheur et l'usage unique relèvent de <see cref="UiSessions"/>.</summary>
    public static bool TryReadLaunchCode(string? code, string token, out string nonce, out DateTimeOffset issuedAtUtc)
    {
        nonce = string.Empty;
        issuedAtUtc = default;
        var parts = code?.Split('.');
        if (parts is not { Length: 3 }
            || parts[0].Length != 22
            || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || seconds > DateTimeOffset.MaxValue.ToUnixTimeSeconds()
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(parts[2]), Encoding.ASCII.GetBytes(Sign(token, parts[0], parts[1]))))
        {
            return false;
        }

        nonce = parts[0];
        issuedAtUtc = DateTimeOffset.FromUnixTimeSeconds(seconds);
        return true;
    }

    private static string Sign(string token, string nonce, string seconds) =>
        Base64Url(HMACSHA256.HashData(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes($"ci-launch\n{nonce}\n{seconds}")));

    internal static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

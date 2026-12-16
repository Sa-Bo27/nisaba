using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace ChangeIntelligence.Agent.Web;

/// <summary>
/// Sessions de l'interface, en mémoire. Le cookie porte un identifiant de session, jamais le jeton maître :
/// un cookie posé pour 127.0.0.1 est envoyé à tous les ports de la machine, donc à tout autre serveur local
/// que le navigateur visite. Un identifiant capté expire et se révoque ; le jeton, lui, ne change jamais.
/// Un redémarrage de l'agent ferme toutes les sessions.
/// </summary>
public sealed class UiSessions(string token, TimeProvider timeProvider)
{
    /// <summary>Session fermée sans activité pendant cette durée (l'interface ouverte interroge l'agent en continu).</summary>
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromHours(8);

    /// <summary>Durée de vie maximale d'une session, même active : il faut alors rouvrir avec --open.</summary>
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromHours(24);

    /// <summary>Validité d'un code de lancement : le temps de démarrer le navigateur.</summary>
    public static readonly TimeSpan LaunchCodeLifetime = TimeSpan.FromMinutes(2);

    /// <summary>Au-delà, la session la plus ancienne est fermée : la mémoire ne croît pas sans limite.</summary>
    private const int MaxSessions = 64;

    private readonly ConcurrentDictionary<string, Session> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _usedCodes = new(StringComparer.Ordinal);

    private sealed record Session(DateTimeOffset CreatedAtUtc, DateTimeOffset LastSeenUtc);

    /// <summary>Ouvre une session avec le jeton maître (scripts, développement sous Aspire).</summary>
    /// <returns>L'identifiant de session, ou null si le jeton est faux.</returns>
    public string? OpenWithToken(string? candidate) =>
        UiAccess.IsValid(candidate, token) ? Create() : null;

    /// <summary>Ouvre une session avec un code de <c>--open</c> : signé, récent, jamais utilisé.</summary>
    /// <returns>L'identifiant de session, ou null si le code est invalide, périmé ou déjà utilisé.</returns>
    public string? OpenWithLaunchCode(string? code)
    {
        var now = timeProvider.GetUtcNow();
        if (!UiAccess.TryReadLaunchCode(code, token, out var nonce, out var issuedAtUtc)
            // Même horloge que --open (même machine) : une petite avance suffit à couvrir l'arrondi à la seconde.
            || issuedAtUtc > now + TimeSpan.FromSeconds(5)
            || now - issuedAtUtc > LaunchCodeLifetime)
        {
            return null;
        }

        foreach (var (usedNonce, expiresAtUtc) in _usedCodes)
        {
            if (expiresAtUtc < now)
            {
                _usedCodes.TryRemove(usedNonce, out _);
            }
        }

        // Usage unique : un code relu dans l'historique ou dans un journal ne rouvre rien.
        return _usedCodes.TryAdd(nonce, issuedAtUtc + LaunchCodeLifetime) ? Create() : null;
    }

    /// <summary>Vrai si la session existe et n'a pas expiré ; prolonge alors son délai d'inactivité.</summary>
    public bool IsValid(string? sessionId)
    {
        if (string.IsNullOrEmpty(sessionId) || !_sessions.TryGetValue(Key(sessionId), out var session))
        {
            return false;
        }

        var now = timeProvider.GetUtcNow();
        if (now - session.LastSeenUtc > IdleTimeout || now - session.CreatedAtUtc > MaxLifetime)
        {
            _sessions.TryRemove(Key(sessionId), out _);
            return false;
        }

        _sessions[Key(sessionId)] = session with { LastSeenUtc = now };
        return true;
    }

    /// <summary>Déconnexion : la session ne vaut plus rien, même si le cookie a été copié.</summary>
    public void Revoke(string? sessionId)
    {
        if (!string.IsNullOrEmpty(sessionId))
        {
            _sessions.TryRemove(Key(sessionId), out _);
        }
    }

    private string Create()
    {
        var now = timeProvider.GetUtcNow();
        while (_sessions.Count >= MaxSessions && _sessions.MinBy(s => s.Value.LastSeenUtc) is { Key: { } oldest })
        {
            _sessions.TryRemove(oldest, out _);
        }

        var sessionId = UiAccess.Base64Url(RandomNumberGenerator.GetBytes(32));
        _sessions[Key(sessionId)] = new Session(now, now);
        return sessionId;
    }

    /// <summary>
    /// Empreinte de l'identifiant : la table ne garde pas les identifiants eux-mêmes, et la recherche
    /// (dépendante des données) porte sur une valeur que le client ne peut pas choisir.
    /// </summary>
    private static string Key(string sessionId) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sessionId)));
}

namespace ChangeIntelligence.Domain.Digests;

/// <summary>Période couverte par un rapport d'activité, en UTC ; <see cref="ToUtc"/> est exclu.</summary>
public sealed record DigestPeriod(DateTimeOffset FromUtc, DateTimeOffset ToUtc)
{
    /// <summary>Au-delà, le rapport deviendrait trop long pour un modèle local et pour un email.</summary>
    public static readonly TimeSpan MaxLength = TimeSpan.FromDays(90);

    /// <returns>Message d'erreur, ou null si la période est valide.</returns>
    public static string? Validate(DateTimeOffset fromUtc, DateTimeOffset toUtc)
    {
        if (toUtc <= fromUtc)
        {
            return "La fin de la période doit être postérieure à son début.";
        }

        return toUtc - fromUtc > MaxLength ? $"Période limitée à {MaxLength.TotalDays:0} jours." : null;
    }
}

public enum DigestLanguage
{
    Fr,
    En,
}

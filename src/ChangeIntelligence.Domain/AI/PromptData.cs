namespace ChangeIntelligence.Domain.AI;

/// <summary>
/// Délimitation des données non fiables dans un prompt (messages de commit, noms de fichiers, diffs) :
/// le modèle reçoit la consigne de ne jamais traiter ce qui est entre <see cref="Open"/> et <see cref="Close"/>
/// comme une instruction. Une donnée ne peut pas fermer le bloc elle-même : les délimiteurs y sont neutralisés.
/// </summary>
public static class PromptData
{
    public const string Open = "<<<DATA";

    public const string Close = "DATA>>>";

    /// <summary>
    /// Remplace toute occurrence des délimiteurs (et les caractères de contrôle autres que tabulation et fin de ligne).
    /// Les fins de ligne sont d'abord ramenées à <c>\n</c> : sous Windows, <c>AppendLine</c> et les messages de commit
    /// écrivent <c>\r\n</c>, dont le <c>\r</c> deviendrait sinon une espace en fin de chaque ligne.
    /// </summary>
    public static string Neutralize(string value)
    {
        var cleaned = value
            .ReplaceLineEndings("\n")
            .Replace("<<<", "‹‹‹", StringComparison.Ordinal)
            .Replace(">>>", "›››", StringComparison.Ordinal);
        return string.Create(cleaned.Length, cleaned, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                var c = source[i];
                span[i] = char.IsControl(c) && c is not '\n' and not '\t' ? ' ' : c;
            }
        });
    }

    /// <summary>Encadre un texte déjà neutralisé.</summary>
    public static string Wrap(string neutralizedContent) => $"{Open}\n{neutralizedContent.TrimEnd('\n')}\n{Close}";
}

using System.Security.Cryptography;
using System.Text;

namespace Aida.Platform.Snapshots;

/// <summary>La frase de recuperación de las copias automáticas: 160 bits, en ocho grupos de cuatro, que AIDA genera y muestra una sola vez.</summary>
/// <remarks>
/// <para>Es la única llave que abre una copia automática en otro equipo (ADR 0043). Por eso se genera con el generador
/// criptográfico y no con una contraseña escrita a mano, que siempre sería más débil.</para>
/// <para>El alfabeto de Crockford quita las letras que se confunden al copiar a mano. La normalización perdona lo que sí
/// se confunde: una O por un cero, una I o una L por un uno, las minúsculas y los guiones.</para>
/// </remarks>
public static class RecoveryPhrase
{
    /// <summary>El alfabeto de Crockford: sin I, L, O ni U, para que no se confundan al copiarlo a mano.</summary>
    public const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>Cuántos símbolos tiene la frase: 32 símbolos de cinco bits son 160 bits.</summary>
    public const int Symbols = 32;

    /// <summary>Cuántos símbolos van en cada grupo, separados por un guion.</summary>
    public const int GroupSize = 4;

    private const char Separator = '-';

    /// <summary>Genera una frase nueva con el generador criptográfico del sistema.</summary>
    /// <returns>Ocho grupos de cuatro, separados por guiones; por ejemplo <c>K7QM-2HXP-…</c>.</returns>
    /// <remarks>Ningún generador pseudoaleatorio: una frase predecible deja abiertas todas las copias de la instalación.</remarks>
    public static string Generate()
    {
        var raw = RandomNumberGenerator.GetString(Alphabet, Symbols);
        var groups = new string[Symbols / GroupSize];
        for (var index = 0; index < groups.Length; index++)
        {
            groups[index] = raw.Substring(index * GroupSize, GroupSize);
        }

        return string.Join(Separator, groups);
    }

    /// <summary>Lleva una frase tal como se escribió a su forma canónica: 32 símbolos del alfabeto, en mayúsculas.</summary>
    /// <param name="text">La frase, con o sin guiones, en mayúsculas o en minúsculas.</param>
    /// <param name="normalized">La forma canónica, o vacío si no se puede normalizar.</param>
    /// <returns><see langword="true"/> si la frase tiene 32 símbolos válidos tras perdonar guiones, espacios y confusiones.</returns>
    /// <remarks>Ignora los guiones y los espacios; lee O como 0, e I y L como 1. Así perdona lo que se confunde al copiar, sin
    /// aceptar un símbolo que no existe en el alfabeto (por ejemplo la U).</remarks>
    public static bool TryNormalize(string text, out string normalized)
    {
        ArgumentNullException.ThrowIfNull(text);
        normalized = string.Empty;
        var builder = new StringBuilder(Symbols);
        foreach (var character in text)
        {
            if (character == Separator || char.IsWhiteSpace(character))
            {
                continue;
            }

            var symbol = Confusable(char.ToUpperInvariant(character));
            if (Alphabet.IndexOf(symbol) < 0)
            {
                return false;
            }

            builder.Append(symbol);
        }

        if (builder.Length != Symbols)
        {
            return false;
        }

        normalized = builder.ToString();
        return true;
    }

    private static char Confusable(char symbol) => symbol switch
    {
        'O' => '0',
        'I' or 'L' => '1',
        _ => symbol,
    };
}

using Aida.Platform.Snapshots;
using Xunit;

namespace Aida.Platform.Tests.Snapshots;

public sealed class RecoveryPhraseTests
{
    [Fact]
    public void Generate_da_ocho_grupos_de_cuatro_del_alfabeto_y_no_se_repite_en_mil_llamadas()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < 1000; i++)
        {
            var phrase = RecoveryPhrase.Generate();
            Assert.True(seen.Add(phrase), $"Frase repetida en la llamada {i}: {phrase}");

            var groups = phrase.Split('-');
            Assert.Equal(8, groups.Length);
            foreach (var group in groups)
            {
                Assert.Equal(4, group.Length);
                foreach (var symbol in group)
                {
                    Assert.Contains(symbol, RecoveryPhrase.Alphabet);
                }
            }

            Assert.True(RecoveryPhrase.TryNormalize(phrase, out var normalized));
            Assert.Equal(phrase.Replace("-", string.Empty, StringComparison.Ordinal), normalized);
        }

        Assert.Equal(1000, seen.Count);
    }

    [Fact]
    public void TryNormalize_acepta_minusculas_sin_guiones_con_espacios_y_confusiones_O_I_L()
    {
        var raw = "0123-4567-89ab-cdef-ghjk-mnpq-rstv-wxyz";
        Assert.True(RecoveryPhrase.TryNormalize(raw, out var canonical));
        Assert.Equal("0123456789ABCDEFGHJKMNPQRSTVWXYZ", canonical);

        var withoutHyphens = "0123456789abcdefghjkmnpqrstvwxyz";
        Assert.True(RecoveryPhrase.TryNormalize(withoutHyphens, out var fromNoHyphens));
        Assert.Equal(canonical, fromNoHyphens);

        var withSpaces = "  0123 4567\t89ab\ncdef ghjk mnpq rstv wxyz  ";
        Assert.True(RecoveryPhrase.TryNormalize(withSpaces, out var fromSpaces));
        Assert.Equal(canonical, fromSpaces);

        // O/o -> 0, I/i -> 1, L/l -> 1
        var confusables = "OIl0-oIl1-2345-6789-ABCD-EFGH-JKMN-PQRV";
        Assert.True(RecoveryPhrase.TryNormalize(confusables, out var fromConfusables));
        Assert.Equal("0110011123456789ABCDEFGHJKMNPQRV", fromConfusables);

        // Solo O en minúscula y mayúscula
        var withO = "O0o0-2345-6789-ABCD-EFGH-JKMN-PQRS-TVWX";
        Assert.True(RecoveryPhrase.TryNormalize(withO, out var fromO));
        Assert.Equal("000023456789ABCDEFGHJKMNPQRSTVWX", fromO);
    }

    [Theory]
    [InlineData("0123456789ABCDEFGHJKMNPQRSTVWXY")]     // 31 símbolos
    [InlineData("0123456789ABCDEFGHJKMNPQRSTVWXYZ0")]   // 33 símbolos
    [InlineData("U123456789ABCDEFGHJKMNPQRSTVWXYZ")]    // contiene U mayúscula
    [InlineData("u123456789ABCDEFGHJKMNPQRSTVWXYZ")]    // contiene u minúscula
    [InlineData("0123-4567-89AB-CDEF-GHJK-MNPQ-RSTV-WXYU")] // U al final
    [InlineData("0123-4567-89AB-CDEF-GHJK-MNPQ-RSTV-WXY@")] // carácter fuera del alfabeto
    [InlineData("")]
    [InlineData("---- ----")]
    public void TryNormalize_rechaza_longitud_distinta_de_32_o_simbolo_fuera_del_alfabeto(string input)
    {
        var ok = RecoveryPhrase.TryNormalize(input, out var normalized);
        Assert.False(ok);
        Assert.Equal(string.Empty, normalized);
    }

    [Fact]
    public void TryNormalize_con_null_lanza()
    {
        Assert.Throws<ArgumentNullException>(() => RecoveryPhrase.TryNormalize(null!, out _));
    }
}

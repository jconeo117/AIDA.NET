using System.Globalization;
using System.Text.RegularExpressions;

namespace Aida.Arms.Health.Setup;

/// <summary>Qué valores acepta una medida al guardar: la agudeza visual, la presión intraocular y la visión próxima, de <c>encounter.yaml</c>.</summary>
/// <remarks>
/// <para>Se valida al guardar y no al firmar: ahí es donde quien escribe puede corregirlo, y lo firmado ya no se cambia
/// (ADR 0040). Un valor que no se entiende, como «20/abc», no debe acabar firmado como dato clínico.</para>
/// <para>Los rangos y la lista de valores son del pack, para que la clínica los ajuste sin tocar el código (N019, D3). La
/// lista se compara exacta, tras recortar: «cuenta dedos» en minúsculas no vale por «Cuenta dedos».</para>
/// </remarks>
public sealed class MeasureRules
{
    private readonly AcuityLimits? _acuity;
    private readonly PressureLimits? _pressure;
    private readonly NearLimits? _near;

    internal MeasureRules(AcuityLimits? acuity, PressureLimits? pressure, NearLimits? near)
    {
        _acuity = acuity;
        _pressure = pressure;
        _near = near;
    }

    /// <summary>Los valores de agudeza visual que se eligen de la lista.</summary>
    public IReadOnlyList<string> AcuityValues => _acuity?.Values ?? [];

    /// <summary>Los valores de presión intraocular que se eligen de la lista.</summary>
    public IReadOnlyList<string> PressureValues => _pressure?.Values ?? [];

    /// <summary>Los valores de visión próxima que se eligen de la lista.</summary>
    public IReadOnlyList<string> NearValues => _near?.Values ?? [];

    /// <summary>Si un valor se acepta para ese tipo de apartado.</summary>
    /// <param name="kind">El tipo del apartado.</param>
    /// <param name="value">El valor, tal como se escribió; se recorta antes de comparar.</param>
    /// <returns><see langword="true"/> si el valor se acepta. Un texto, o un texto por ojo, siempre se acepta.</returns>
    public bool Accepts(SectionKind kind, string value)
    {
        var text = value.Trim();
        return kind switch
        {
            SectionKind.Acuity => _acuity?.Accepts(text) ?? false,
            SectionKind.Pressure => _pressure?.Accepts(text) ?? false,
            SectionKind.Near => _near?.Accepts(text) ?? false,
            _ => true,
        };
    }

    /// <summary>Los límites de la agudeza visual: el numerador, el rango del denominador y la lista de valores.</summary>
    /// <remarks>La forma es <c>numerador/denominador</c>, con la línea opcional <c>-1</c> a <c>-5</c> o <c>+1</c> a <c>+5</c> de la
    /// corrección. Las cifras son ASCII a propósito: un dígito de otro alfabeto no debe pasar por una medida.</remarks>
    internal sealed record AcuityLimits(int Numerator, int Min, int Max, IReadOnlyList<string> Values)
    {
        private Regex Shape { get; } = new($"^{Numerator}/([0-9]{{1,3}})([+-][1-5])?$", RegexOptions.CultureInvariant);

        internal bool Accepts(string text)
        {
            if (Values.Contains(text, StringComparer.Ordinal))
            {
                return true;
            }

            var match = Shape.Match(text);
            if (!match.Success)
            {
                return false;
            }

            var denominator = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            return denominator >= Min && denominator <= Max;
        }
    }

    /// <summary>Los límites de la presión intraocular: el rango en mmHg y la lista de valores.</summary>
    /// <remarks>Solo cifras enteras de hasta tres dígitos: una presión con decimales no se corrige sola, se pide otra vez.</remarks>
    internal sealed record PressureLimits(int Min, int Max, IReadOnlyList<string> Values)
    {
        private static readonly Regex _digits = new("^[0-9]{1,3}$", RegexOptions.CultureInvariant);

        internal bool Accepts(string text)
        {
            if (Values.Contains(text, StringComparer.Ordinal))
            {
                return true;
            }

            if (!_digits.IsMatch(text))
            {
                return false;
            }

            var mmHg = int.Parse(text, CultureInfo.InvariantCulture);
            return mmHg >= Min && mmHg <= Max;
        }
    }

    /// <summary>Los límites de la visión próxima: la letra del pack, el rango del número y la lista de valores.</summary>
    /// <remarks>El prefijo es el de la notación de la visión próxima (la <c>J</c> de Jaeger), y se escapa en la expresión: lo que
    /// escribe el pack es texto, no una expresión. Solo cifras de uno o dos dígitos, como la escala que se usa.</remarks>
    internal sealed record NearLimits(string Prefix, int Min, int Max, IReadOnlyList<string> Values)
    {
        private Regex Shape { get; } = new($"^{Regex.Escape(Prefix)}([0-9]{{1,2}})$", RegexOptions.CultureInvariant);

        internal bool Accepts(string text)
        {
            if (Values.Contains(text, StringComparer.Ordinal))
            {
                return true;
            }

            var match = Shape.Match(text);
            if (!match.Success)
            {
                return false;
            }

            var number = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            return number >= Min && number <= Max;
        }
    }
}

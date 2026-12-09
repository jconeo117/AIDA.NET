using System.Globalization;

namespace Aida.Web.Components.Pages.Health;

/// <summary>Cómo se escribe en pantalla el instante de una atención o de una nota.</summary>
/// <remarks>Lo usan la cabecera de la atención y la lista de notas. Vive en un solo sitio para que las dos no se separen:
/// un mismo instante tiene que verse igual en los dos lugares.</remarks>
internal static class HealthStamp
{
    /// <summary>El instante, como <c>yyyy-MM-dd HH:mm</c>, invariante.</summary>
    /// <param name="at">El instante.</param>
    /// <returns>El texto.</returns>
    internal static string Of(DateTimeOffset at) => at.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}

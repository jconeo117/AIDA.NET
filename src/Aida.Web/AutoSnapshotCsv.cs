using System.Globalization;
using System.Text;
using Aida.Platform.Snapshots;

namespace Aida.Web;

/// <summary>Escribe la constancia de las copias automáticas en CSV, para descargarla y entregarla a la inspección.</summary>
/// <remarks>
/// <para>La cabecera sale del pack, en el idioma de la clínica. Los valores de cada fila son los códigos tal cuales, sin traducir:
/// un motivo como <c>folder_missing</c> se busca igual en cualquier versión del informe.</para>
/// <para>Lleva el BOM de UTF-8: sin él, una hoja de cálculo abre las tildes como caracteres raros.</para>
/// </remarks>
internal static class AutoSnapshotCsv
{
    private const string Stamp = "yyyy-MM-dd'T'HH:mm:sszzz";
    private const string Succeeded = "ok";
    private const string Failed = "failed";
    private const string Newline = "\r\n";

    /// <summary>La constancia completa, con su cabecera, en bytes listos para descargar.</summary>
    /// <param name="header">La cabecera, del pack.</param>
    /// <param name="runs">Los intentos, en el orden en que los da el almacén.</param>
    /// <returns>El archivo en UTF-8 con BOM.</returns>
    internal static byte[] Build(string header, IEnumerable<AutoSnapshotRun> runs)
    {
        var text = new StringBuilder(header).Append(Newline);
        foreach (var run in runs)
        {
            text.Append(Row(run)).Append(Newline);
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())];
    }

    private static string Row(AutoSnapshotRun run) => string.Join(',',
        Cell(run.StartedAt.ToString(Stamp, CultureInfo.InvariantCulture)),
        Cell(run.FinishedAt.ToString(Stamp, CultureInfo.InvariantCulture)),
        run.Succeeded ? Succeeded : Failed,
        Cell(run.File ?? string.Empty),
        Cell(run.Bytes?.ToString(CultureInfo.InvariantCulture) ?? string.Empty),
        Cell(run.Reason ?? string.Empty),
        Cell(run.Trigger),
        Cell(run.Actor));

    /// <summary>Entre comillas si el valor lleva coma, comilla o salto: así una fila nunca se parte en dos columnas.</summary>
    private static string Cell(string value) =>
        value.IndexOfAny([',', '"', '\r', '\n']) < 0 ? value : $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
}

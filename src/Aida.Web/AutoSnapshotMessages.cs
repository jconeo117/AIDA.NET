using Aida.Platform.Wording;

namespace Aida.Web;

/// <summary>El texto de pantalla de un resultado de la copia automática: de un código de la URL, a lo que se muestra.</summary>
/// <remarks>Como <see cref="SnapshotMessages"/>, solo los códigos conocidos llegan a la pantalla: un código escrito a mano en la URL
/// no puede meter un texto en la página.</remarks>
internal static class AutoSnapshotMessages
{
    /// <summary>El texto del resultado, o nada si el código no es uno conocido.</summary>
    /// <param name="text">Los textos del armazón.</param>
    /// <param name="code">El código de la URL; <see langword="null"/> si no viene.</param>
    /// <returns>El texto para la pantalla, o <see langword="null"/>.</returns>
    internal static string? For(ShellWording text, string? code) => code switch
    {
        "saved" => text["auto_snapshot_saved"],
        "bad_password" or "not_configured" or "not_absolute" or "folder_missing" or "keep_out_of_range" or "time_out_of_range"
            or "no_phrase" or "key_missing" or "key_file_blocked" or "write_failed" or "verify_failed" or "too_large"
            or "prepare_failed"
            => text[$"auto_snapshot_error_{code}"],
        _ => null,
    };
}

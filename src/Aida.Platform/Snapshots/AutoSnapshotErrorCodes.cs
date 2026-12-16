namespace Aida.Platform.Snapshots;

/// <summary>El código, en <c>snake_case</c>, de cada motivo de la copia automática.</summary>
/// <remarks>Es el mismo papel que <see cref="SnapshotException.Code"/> para la copia manual: el código viaja a la URL, a la
/// constancia y a la auditoría, y el texto lo pone el pack. Un motivo sin código no se puede guardar, por eso el switch no tiene
/// salida por defecto que lo tape.</remarks>
public static class AutoSnapshotErrorCodes
{
    /// <summary>El código de un motivo.</summary>
    /// <param name="error">El motivo.</param>
    /// <returns>El código, por ejemplo <c>folder_missing</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Si el motivo no tiene código, lo que solo pasa si se añade un motivo y se olvida aquí.</exception>
    public static string Of(this AutoSnapshotError error) => error switch
    {
        AutoSnapshotError.NotConfigured => "not_configured",
        AutoSnapshotError.NotAbsolute => "not_absolute",
        AutoSnapshotError.FolderMissing => "folder_missing",
        AutoSnapshotError.KeepOutOfRange => "keep_out_of_range",
        AutoSnapshotError.TimeOutOfRange => "time_out_of_range",
        AutoSnapshotError.NoPhrase => "no_phrase",
        AutoSnapshotError.KeyMissing => "key_missing",
        AutoSnapshotError.KeyFileBlocked => "key_file_blocked",
        AutoSnapshotError.WriteFailed => "write_failed",
        AutoSnapshotError.VerifyFailed => "verify_failed",
        AutoSnapshotError.TooLarge => "too_large",
        AutoSnapshotError.PrepareFailed => "prepare_failed",
        _ => throw new ArgumentOutOfRangeException(nameof(error), error, "motivo de copia automática sin código"),
    };
}

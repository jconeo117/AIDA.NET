namespace Aida.Platform.Snapshots;

/// <summary>Dónde y cuándo se hace la copia automática, y si ya tiene su frase de recuperación.</summary>
/// <remarks>La carpeta, la hora y cuántas copias guarda son de la instalación, y se cambian sin tocar la frase. La sal y las
/// iteraciones no son secretas: sin la frase no sirven de nada, y sin ellas la frase no abre nada (ADR 0043).</remarks>
/// <param name="Folder">La carpeta de las copias, con ruta absoluta.</param>
/// <param name="Hour">La hora de la copia diaria, de 0 a 23.</param>
/// <param name="Minute">El minuto de la copia diaria, de 0 a 59.</param>
/// <param name="Keep">Cuántas copias se guardan, de 7 a 30.</param>
/// <param name="InstallSalt">La sal de la instalación, de 16 bytes; <see langword="null"/> mientras no hay frase.</param>
/// <param name="Iterations">Las iteraciones de PBKDF2 con las que se hizo la clave de la copia; <see langword="null"/> sin frase.</param>
/// <param name="PhraseSetAt">Cuándo se generó la frase; <see langword="null"/> sin frase.</param>
/// <param name="RecoveryCheck">El comprobante de la frase para recuperar el acceso (ADR 0044); <see langword="null"/> sin frase, o si
/// la frase es anterior a N022 y no lo tiene.</param>
public sealed record AutoSnapshotSettings(string Folder, int Hour, int Minute, int Keep,
    byte[]? InstallSalt, int? Iterations, DateTimeOffset? PhraseSetAt, byte[]? RecoveryCheck = null)
{
    /// <summary>Si hay frase de recuperación: sin ella no hay copias automáticas.</summary>
    /// <remarks>Es la sal la que decide, porque la base la guarda junto con las iteraciones y la fecha: las tres van juntas o no van.</remarks>
    public bool HasPhrase => InstallSalt is not null;
}

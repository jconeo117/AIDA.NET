namespace Aida.Platform.Snapshots;

/// <summary>Una configuración o una copia automática que no se pudo hacer, con su motivo.</summary>
/// <remarks>Es el hermano de <see cref="SnapshotException"/> para la copia automática: sus motivos (<see cref="AutoSnapshotError"/>)
/// no son los de la copia manual, porque una carpeta que no existe o una hora mal escrita no son fallos de la copia en sí.</remarks>
public sealed class AutoSnapshotException : Exception
{
    /// <summary>Crea la excepción.</summary>
    /// <param name="error">El motivo.</param>
    /// <param name="inner">La excepción que lo causó, si la hay.</param>
    public AutoSnapshotException(AutoSnapshotError error, Exception? inner = null)
        : base($"copia automática: {error}", inner)
    {
        Error = error;
    }

    /// <summary>El motivo.</summary>
    public AutoSnapshotError Error { get; }

    /// <summary>El código del motivo, el que va en la URL, en la constancia y en la auditoría.</summary>
    public string Code => Error.Of();
}

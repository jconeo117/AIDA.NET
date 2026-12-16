namespace Aida.Platform.Snapshots;

/// <summary>Por qué no se pudo configurar o hacer una copia automática.</summary>
/// <remarks>Cada motivo tiene su código en <see cref="AutoSnapshotErrorCodes.Of"/>: el código es el que se guarda en la
/// constancia y en la auditoría, y el texto de la pantalla sale de <c>ui.yaml</c>, como con <see cref="SnapshotError"/>.</remarks>
public enum AutoSnapshotError
{
    /// <summary>Aún no se guardó la carpeta ni la hora.</summary>
    NotConfigured,

    /// <summary>La carpeta no es una ruta absoluta.</summary>
    NotAbsolute,

    /// <summary>La carpeta no existe o no está conectada. No se crea: una carpeta creada en un disco equivocado no protege nada.</summary>
    FolderMissing,

    /// <summary>Cuántas copias se guardan no está entre 7 y 30.</summary>
    KeepOutOfRange,

    /// <summary>La hora o el minuto no son válidos.</summary>
    TimeOutOfRange,

    /// <summary>No hay frase de recuperación.</summary>
    NoPhrase,

    /// <summary>La clave de la copia no se abre en este equipo.</summary>
    KeyMissing,

    /// <summary>El archivo de la clave está ocupado o sin permiso: la clave puede estar bien, pero ahora no se puede leer ni guardar.</summary>
    KeyFileBlocked,

    /// <summary>No se pudo escribir el archivo en la carpeta.</summary>
    WriteFailed,

    /// <summary>La copia se escribió, pero no pasó la verificación.</summary>
    VerifyFailed,

    /// <summary>La copia pasa del tope de tamaño.</summary>
    TooLarge,

    /// <summary>No se pudo preparar la copia en la carpeta de paso de AIDA, antes de escribir nada en la carpeta de las copias.</summary>
    PrepareFailed,
}

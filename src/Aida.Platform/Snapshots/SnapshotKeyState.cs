namespace Aida.Platform.Snapshots;

/// <summary>Cómo está la clave de las copias automáticas en este equipo.</summary>
/// <remarks>«Falta» y «ocupada» piden cosas contrarias: una frase nueva, o justo no cambiar la que hay (ADR 0043).</remarks>
public enum SnapshotKeyState
{
    /// <summary>Se abre y coincide con la base: se puede copiar.</summary>
    Available,

    /// <summary>No está, no es de este equipo o no coincide con la base: hace falta una frase nueva.</summary>
    Missing,

    /// <summary>El archivo está ocupado o sin permiso: no se puede saber, y la frase no se cambia.</summary>
    Blocked,
}

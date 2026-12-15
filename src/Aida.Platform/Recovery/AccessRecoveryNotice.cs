using Aida.Platform.Identity;

namespace Aida.Platform.Recovery;

/// <summary>El aviso de una recuperación de acceso que nadie dio por vista.</summary>
/// <remarks>Lo que ve quien gestiona usuarios: cuándo, y de qué cuenta. Nada más: la frase no se guarda en ningún sitio (ADR 0044).</remarks>
/// <param name="Id">El número de la recuperación.</param>
/// <param name="At">Cuándo se recuperó.</param>
/// <param name="Account">La cuenta recuperada: la que cambió de contraseña o la que se creó.</param>
/// <param name="Created">Si la cuenta se creó (<see langword="true"/>) o solo cambió su contraseña.</param>
public sealed record AccessRecoveryNotice(long Id, DateTimeOffset At, UserAccount Account, bool Created);

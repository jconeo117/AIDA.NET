using System.Globalization;
using Aida.Platform.Audit;

namespace Aida.Platform.Identity;

/// <summary>Un usuario del servidor, sin su contraseña.</summary>
/// <remarks>La huella de la contraseña nunca sale de <see cref="UserStore"/>.</remarks>
/// <param name="Id">El identificador, que no cambia.</param>
/// <param name="UserName">Con qué entra: minúsculas, sin espacios.</param>
/// <param name="DisplayName">Cómo se muestra y cómo firma en la auditoría.</param>
/// <param name="RoleId">Su rol, declarado en <c>roles.yaml</c>.</param>
/// <param name="Active">Si puede entrar.</param>
/// <param name="ProfessionalRegistration">Su número de registro o tarjeta profesional, si lo tiene. Lo copia un documento al
/// firmarse (ADR 0041).</param>
/// <param name="MustChangePassword">Si la contraseña la puso otra persona y todavía no la cambió. Mientras sea así, vale para
/// entrar y para nada más: ni se firma ni se abre otra página que la de cambiarla (ADR 0044).</param>
public sealed record UserAccount(long Id, string UserName, string DisplayName, string RoleId, bool Active,
    string? ProfessionalRegistration = null, bool MustChangePassword = false)
{
    /// <summary>El autor con el que firma sus hechos.</summary>
    public Actor Actor => new(Id.ToString(CultureInfo.InvariantCulture), DisplayName);
}

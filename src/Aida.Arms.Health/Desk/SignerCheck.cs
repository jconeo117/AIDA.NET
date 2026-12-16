using Aida.Engine.Actions;
using Aida.Platform.Identity;

namespace Aida.Arms.Health.Desk;

/// <summary>Comprueba si quien firma puede firmar ahora: tiene registro profesional, una contraseña que eligió y la escribe.</summary>
/// <remarks>
/// <para>El registro y la contraseña temporal van antes que la contraseña: sin ellos no se firma de todos modos, y así no se gasta
/// un intento. Una contraseña temporal la puso otra persona, así que no puede firmar por quien la tiene (ADR 0044).</para>
/// <para>La cuenta se relee de la base porque el registro se pudo anotar después de entrar: con la cuenta de la sesión de antes, la
/// firma saldría sin registro aunque ya lo tuviera.</para>
/// <para>La contraseña se verifica contra la cuenta de la sesión y no contra cualquiera: firmar en el puesto de otro con la
/// sesión propia no pasa aquí (ADR 0039).</para>
/// </remarks>
internal static class SignerCheck
{
    /// <summary>Si quien firma puede firmar ahora.</summary>
    /// <param name="users">Las cuentas, para releer la suya y verificar la contraseña.</param>
    /// <param name="user">La cuenta de la sesión.</param>
    /// <param name="password">La contraseña escrita.</param>
    /// <param name="signer">La cuenta releída de la base, con su registro de hoy.</param>
    /// <returns><c>bad_password</c> si la cuenta ya no existe, <c>missing_registration</c>, <c>temporary_password</c>, <c>wait</c> o
    /// <c>bad_password</c>, en ese orden; o <see langword="null"/> si puede firmar.</returns>
    internal static ToolResult? Ready(UserStore users, UserAccount user, string password, out UserAccount signer)
    {
        signer = user;
        if (users.Find(user.Id) is not { } fresh)
        {
            return ToolResult.Rejected("bad_password");
        }

        signer = fresh;
        if (string.IsNullOrWhiteSpace(fresh.ProfessionalRegistration))
        {
            return ToolResult.Rejected("missing_registration");
        }

        if (fresh.MustChangePassword)
        {
            return ToolResult.Rejected("temporary_password");
        }

        return Verify(users, user, password);
    }

    /// <summary>Comprueba la contraseña de quien firma: la de la cuenta de su sesión, y no otra.</summary>
    /// <param name="users">Las cuentas.</param>
    /// <param name="user">Quien firma.</param>
    /// <param name="password">La contraseña escrita.</param>
    /// <returns>El rechazo <c>wait</c> o <c>bad_password</c>, o <see langword="null"/> si es la suya.</returns>
    private static ToolResult? Verify(UserStore users, UserAccount user, string password)
    {
        try
        {
            var verified = users.Verify(user.UserName, password);
            return verified.Id == user.Id ? null : ToolResult.Rejected("bad_password");
        }
        catch (IdentityException exception)
        {
            return ToolResult.Rejected(exception.Error == IdentityError.Wait ? "wait" : "bad_password");
        }
    }
}

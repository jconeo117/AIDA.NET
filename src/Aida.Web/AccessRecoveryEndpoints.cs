using Aida.Platform.Identity;
using Aida.Platform.Recovery;
using Aida.Platform.Roles;
using Microsoft.AspNetCore.Antiforgery;

namespace Aida.Web;

/// <summary>La puerta para dar por visto el aviso de una recuperación de acceso.</summary>
/// <remarks>Pide el permiso de gestionar usuarios aquí y otra vez en <see cref="AccessRecoveryNotices.Dismiss"/>, que además impide
/// que la cuenta recuperada quite su propio aviso: ocultar el botón no cierra la puerta (ADR 0044).</remarks>
internal static class AccessRecoveryEndpoints
{
    /// <summary>Registra la ruta.</summary>
    /// <param name="app">La aplicación.</param>
    internal static void MapAccessRecoveryEndpoints(this WebApplication app) =>
        app.MapPost("/recuperaciones/{id:long}/visto", Dismiss)
            .RequireAuthorization(PlatformPermission.ManageUsers)
            .WithMetadata(new RequireAntiforgeryTokenAttribute());

    private static IResult Dismiss(HttpContext http, long id, AccessRecoveryNotices notices)
    {
        if (SessionGate.CurrentUser(http) is not { } user)
        {
            return Results.StatusCode(403);
        }

        try
        {
            notices.Dismiss(user.Id, AidaWebApp.Workstation(http), id);
        }
        catch (IdentityException)
        {
            return Results.StatusCode(403);
        }

        return Results.Redirect("/");
    }
}

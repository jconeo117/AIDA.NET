using System.Globalization;
using Aida.Platform.Identity;
using Aida.Platform.Roles;
using Aida.Platform.Snapshots;
using Aida.Platform.Wording;
using Aida.Web.Components.Snapshots;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Aida.Web;

/// <summary>Las puertas de la copia automática: el lugar, la frase, la copia de ahora y la constancia.</summary>
/// <remarks>
/// <para>Son formularios, como las de la copia manual, y cada una comprueba su permiso aquí. La frase la genera quien tiene el
/// permiso y su propia contraseña (D6): cambiarla sin ella dejaría sin abrir las copias anteriores, y eso no se hace por un clic
/// suelto.</para>
/// <para>Ninguna respuesta lleva la frase en una URL ni en un <c>value</c>: la del kit se pinta una vez, en el cuerpo de la
/// respuesta, y se pide que no se guarde en caché.</para>
/// </remarks>
internal static class AutoSnapshotEndpoints
{
    private const string Settings = "/ajustes";
    private const string Sensitive = "no-store";

    /// <summary>Registra las rutas de la copia automática.</summary>
    /// <param name="app">La aplicación.</param>
    internal static void MapAutoSnapshotEndpoints(this WebApplication app)
    {
        app.MapPost("/ajustes/copias/lugar", SetPlace).RequireAuthorization(PlatformPermission.CreateSnapshot);
        app.MapPost("/ajustes/copias/frase", NewPhrase).RequireAuthorization(PlatformPermission.CreateSnapshot);
        app.MapPost("/ajustes/copias/ahora", RunNow).RequireAuthorization(PlatformPermission.CreateSnapshot);
        app.MapGet("/ajustes/copias/constancia.csv", Constancia).RequireAuthorization(PlatformPermission.CreateSnapshot);
    }

    private static IResult SetPlace(HttpContext http, [FromForm] string? folder, [FromForm] string? time, [FromForm] string? keep,
        AutoSnapshotSetup setup)
    {
        if (SessionGate.CurrentUser(http) is not { } user)
        {
            return Results.StatusCode(403);
        }

        if (!TimeOnly.TryParseExact(time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
        {
            return Results.Redirect($"{Settings}?auto={AutoSnapshotError.TimeOutOfRange.Of()}");
        }

        if (!int.TryParse(keep, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count))
        {
            return Results.Redirect($"{Settings}?auto={AutoSnapshotError.KeepOutOfRange.Of()}");
        }

        try
        {
            setup.SetPlace(user.Actor, AidaWebApp.Workstation(http), folder ?? string.Empty, at.Hour, at.Minute, count);
            return Results.Redirect($"{Settings}?auto=saved");
        }
        catch (AutoSnapshotException exception)
        {
            return Results.Redirect($"{Settings}?auto={exception.Code}");
        }
    }

    private static IResult NewPhrase(HttpContext http, [FromForm] string? password, AutoSnapshotSetup setup, UserStore users, TimeProvider time)
    {
        if (SessionGate.CurrentUser(http) is not { } user)
        {
            return Results.StatusCode(403);
        }

        if (!PasswordIsOwn(users, user, password ?? string.Empty))
        {
            return Results.Redirect($"{Settings}?auto=bad_password");
        }

        try
        {
            var phrase = setup.NewPhrase(user.Actor, AidaWebApp.Workstation(http));
            http.Response.Headers["Cache-Control"] = Sensitive;
            return new RazorComponentResult<RecoveryKit>(new { Phrase = phrase, At = time.GetLocalNow() });
        }
        catch (AutoSnapshotException exception)
        {
            return Results.Redirect($"{Settings}?auto={exception.Code}");
        }
    }

    private static IResult RunNow(HttpContext http, AutoSnapshotRunner runner)
    {
        if (SessionGate.CurrentUser(http) is not { } user)
        {
            return Results.StatusCode(403);
        }

        var run = runner.RunNow(user.Actor, AidaWebApp.Workstation(http));
        return Results.Redirect($"{Settings}?auto={(run.Succeeded ? "saved" : run.Reason)}");
    }

    private static IResult Constancia(HttpContext http, AutoSnapshotStore store, ShellWording text)
    {
        if (SessionGate.CurrentUser(http) is null)
        {
            return Results.StatusCode(403);
        }

        return Results.File(AutoSnapshotCsv.Build(text["auto_snapshot_csv_header"], store.Runs()), "text/csv; charset=utf-8", "constancia-copias.csv");
    }

    /// <summary>Si la contraseña escrita es la de la cuenta de la sesión, y no la de otra.</summary>
    /// <remarks>Igual que la firma de historias: la verificación va contra la cuenta de la sesión (ADR 0039). Un intento fallido,
    /// o la espera tras demasiados, se lee como contraseña mala: la pantalla no dice qué falló.</remarks>
    private static bool PasswordIsOwn(UserStore users, UserAccount user, string password)
    {
        try
        {
            return users.Verify(user.UserName, password).Id == user.Id;
        }
        catch (IdentityException)
        {
            return false;
        }
    }
}

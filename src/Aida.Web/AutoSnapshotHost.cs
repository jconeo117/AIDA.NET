using Aida.Platform.Snapshots;

namespace Aida.Web;

/// <summary>Hace la copia automática en segundo plano: tras cinco minutos al arrancar, y después cada minuto.</summary>
/// <remarks>
/// <para>Cada minuto se pregunta si toca, y la pregunta es barata: la decisión la toma <see cref="AutoSnapshotSchedule"/>. Así una
/// copia que debía hacerse mientras AIDA estaba apagada se hace al encender, sin que nadie la pida (ADR 0043).</para>
/// <para>Los cinco minutos de espera dejan arrancar la aplicación, cargar la sesión y la base antes de que una copia de cientos de
/// megas pida disco. Un fallo de un intento se registra y no tira el servicio: el siguiente minuto vuelve a preguntar.</para>
/// <para>El ejecutor llega como una función y no como una instancia: si se resolviera al arrancar, un equipo sin protector de clave
/// (fuera de Windows, en producción) no podría arrancar del todo. Así, cada intento lo resuelve dentro de su propio control de
/// errores, y la aplicación sigue viva para el resto de las pantallas.</para>
/// </remarks>
internal sealed class AutoSnapshotHost : BackgroundService
{
    private static readonly TimeSpan StartupDelay = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    private readonly Func<AutoSnapshotRunner> _runner;
    private readonly TimeProvider _time;
    private readonly ILogger<AutoSnapshotHost> _logger;

    /// <summary>Crea el servicio.</summary>
    /// <param name="runner">Cómo obtener el ejecutor de las copias; se llama en cada intento, no al arrancar.</param>
    /// <param name="time">El reloj, para las esperas.</param>
    /// <param name="logger">El registro del host.</param>
    public AutoSnapshotHost(Func<AutoSnapshotRunner> runner, TimeProvider time, ILogger<AutoSnapshotHost> logger)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(StartupDelay, _time, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                await RunOnceAsync(stoppingToken);
                await Task.Delay(Interval, _time, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Al apagar la aplicación la espera se cancela: es la salida normal del servicio.
        }
    }

    private async Task RunOnceAsync(CancellationToken stoppingToken)
    {
        try
        {
            // La copia puede tardar; va en el pool para no bloquear el host mientras escribe.
            await Task.Run(() => _runner().RunIfDue(), stoppingToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogError(exception, "The automatic snapshot attempt failed unexpectedly; the next attempt is in one minute.");
        }
    }
}

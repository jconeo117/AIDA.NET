using System.Globalization;
using Aida.Arms.Health.Actions;
using Aida.Arms.Health.Setup;
using Aida.Engine.Actions;
using Aida.Engine.Events;
using Aida.Engine.Ontology;
using Aida.Platform.Audit;
using Aida.Platform.Identity;
using Aida.Platform.Keys;
using Aida.Platform.People;
using Aida.Platform.Sealing;
using Aida.Platform.Storage;

namespace Aida.Arms.Health.Desk;

/// <summary>La puerta de la historia clínica: una transacción por petición, la puerta del motor y la auditoría en la misma
/// transacción que el cambio.</summary>
/// <remarks>
/// <para>Lo que hacía el mostrador para cada cambio, sin cambiar nada: un cerrojo de proceso ordena las peticiones de todos los
/// puestos, cada una tiene su conexión y su transacción, y la línea <c>health_changed</c> se confirma con el cambio o no se
/// confirma. Vive aparte para que <c>HealthDesk</c> decida permisos y pida datos, sin llevar el registro de la puerta.</para>
/// <para>Las lecturas que dejan huella (<c>records_listed</c>, <c>record_viewed</c>) usan el mismo cerrojo y la misma forma de
/// transacción, por <see cref="Locked{T}"/>.</para>
/// </remarks>
internal sealed class HealthGateway
{
    private static readonly AgentId _owner = new(HealthDeclarations.ArmId);

    private readonly PlatformDatabase _database;
    private readonly AuditLog _audit;
    private readonly ActionCatalog _catalog;
    private readonly Reversibility _ceiling;
    private readonly EncounterTemplate _template;
    private readonly Sealer _sealer;
    private readonly PersonKeys _personKeys;
    private readonly TimeProvider _time;
    private readonly EventLog _log = new();
    private readonly Lock _sync = new();
    private long _tick;

    /// <summary>Crea la puerta.</summary>
    /// <param name="database">La base del servidor.</param>
    /// <param name="audit">La auditoría.</param>
    /// <param name="catalog">Las acciones y su reversibilidad.</param>
    /// <param name="ceiling">El techo de la puerta, que fija la composición.</param>
    /// <param name="template">Los apartados y los textos.</param>
    /// <param name="machineKey">La clave del equipo, de la que salen la que sella y la de las huellas de la persona.</param>
    /// <param name="time">El reloj.</param>
    internal HealthGateway(PlatformDatabase database, AuditLog audit, ActionCatalog catalog, Reversibility ceiling,
        EncounterTemplate template, MachineKey machineKey, TimeProvider time)
    {
        _database = database;
        _audit = audit;
        _catalog = catalog;
        _ceiling = ceiling;
        _template = template;
        _sealer = new Sealer(machineKey);
        _personKeys = PersonKeys.From(machineKey);
        _time = time;
    }

    /// <summary>Lee con el cerrojo y una transacción de la petición.</summary>
    /// <typeparam name="T">Lo que devuelve la lectura.</typeparam>
    /// <param name="read">La lectura; hace su <c>Commit</c> si deja auditoría.</param>
    /// <returns>Lo que devolvió <paramref name="read"/>.</returns>
    internal T Locked<T>(Func<HealthWork, T> read)
    {
        lock (_sync)
        {
            using var work = HealthWork.Begin(_database, _sealer, _personKeys);
            return read(work);
        }
    }

    /// <summary>Deja la petición en la puerta y, si la acción termina, audita el cambio en la misma transacción.</summary>
    /// <param name="user">Quien pide; su actor queda en la auditoría.</param>
    /// <param name="workstation">Desde qué puesto.</param>
    /// <param name="action">La acción.</param>
    /// <param name="arguments">Los argumentos de la puerta; se añade <c>by</c>.</param>
    /// <param name="fields">El texto de la atención o de la nota: va a la herramienta, nunca a la puerta (ADR 0029).</param>
    /// <param name="authorizedBy">Quién autoriza, si la acción pasa por encima del techo; o <see langword="null"/>.</param>
    /// <returns>Cómo acabó.</returns>
    internal ToolResult Run(UserAccount user, string workstation, string action, Dictionary<string, string> arguments,
        IReadOnlyDictionary<string, string> fields, string? authorizedBy)
    {
        var by = user.Actor.Id;
        arguments["by"] = by;
        lock (_sync)
        {
            using var work = HealthWork.Begin(_database, _sealer, _personKeys);
            var tool = new HealthTool(work.Records, work.People, _template, fields, workstation, _time, user);
            var gate = new ActionGate(_catalog, _ceiling, tool, _log, _owner, () => ++_tick);
            var result = gate.Submit(new ActionRequest(new ActionId(action), arguments, by, authorizedBy));
            if (result.Status == ToolStatus.Done)
            {
                var record = long.Parse(result.Data["record"], NumberStyles.Integer, CultureInfo.InvariantCulture);
                var person = work.Records.Summary(record)!.Person;
                var data = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["action"] = action,
                    ["record"] = result.Data["record"],
                    ["person"] = person.ToString(CultureInfo.InvariantCulture),
                };
                if (result.Data.TryGetValue("note", out var note))
                {
                    data["note"] = note;
                }

                if (result.Data.TryGetValue("carried_from", out var carriedFrom))
                {
                    data["carried_from"] = carriedFrom;
                }

                _audit.Record(work.Connection, work.Transaction, HealthDeclarations.Changed, user.Actor, workstation, data);
                work.Commit();
            }

            return result;
        }
    }

    /// <summary>Los hechos de la puerta, en JSON canónico; para los tests.</summary>
    /// <returns>Una línea por hecho, en orden.</returns>
    internal IReadOnlyList<string> EventLines()
    {
        lock (_sync)
        {
            return [.. _log.Select(recorded => recorded.ToJson())];
        }
    }
}

# Aida.Arms.Health

- **Estado:** creado vacío en N000.
  - **N016** trae la historia clínica I: la atención como documento firmado de la plataforma, con apartados de texto
    del pack, borrador del autor, firma con contraseña (la primera acción irreversible de AIDA), «No consta.» con aviso
    y registro de cada acceso.
  - **N017** trae las notas aclaratorias: cualquier profesional con `health.sign` aclara una atención firmada con un
    texto y un motivo, y la firma con su contraseña al escribirla. La retención entra con la respuesta A5 del abogado.
  - **N018** trae la identificación y la firma con registro profesional: crear y firmar exigen la identificación de
    A8, firmar exige el registro profesional, y lo firmado guarda una copia de quién era la persona y quién firmó
    ([0041](../adr/0041-lo-firmado-lleva-quien-era-y-quien-firmo.md)).
  - **N019** trae el examen de oftalmología:
    - la plantilla 2 de A8, por grupos;
    - apartados por ojo, con la agudeza visual y la presión intraocular validadas;
    - los apartados que se traen de la última atención firmada, con su origen;
    - las atenciones de la plantilla 1, leídas con sus apartados de entonces.
  - **N020** trae el motivo de lo vacío: el profesional elige por qué falta cada hueco, y AIDA ya no escribe
    «No consta.» por su cuenta ([0042](../adr/0042-lo-vacio-lleva-el-motivo-del-profesional.md)). La agudeza visual se
    parte en sin corrección, con corrección, estenopeica y visión próxima.
  - **N022** impide firmar con una contraseña temporal: la firma pide una que solo conozca quien firma
    ([0044](../adr/0044-recuperar-el-acceso-y-la-contrasena-propia.md)).
  - Después:
    - N023, la fórmula de lentes;
    - N024, CIE-10 y RIPS;
    - N025, el consentimiento de la dilatación;
    - en M5, el dictado.
- **ADR:** [0002](../adr/0002-agnosticismo-de-dominio.md), [0007](../adr/0007-autoridad-y-puerta-de-herramientas.md), [0011](../adr/0011-brazos-y-comunicacion.md), [0013](../adr/0013-python-como-oraculo.md), [0021](../adr/0021-local-primero-y-salidas-autorizadas.md), [0022](../adr/0022-facturacion-con-emisor-externo.md), [0038](../adr/0038-la-persona-en-la-plataforma.md), [0039](../adr/0039-autorizar-lo-irreversible.md), [0040](../adr/0040-el-documento-firmado.md), [0041](../adr/0041-lo-firmado-lleva-quien-era-y-quien-firmo.md), [0042](../adr/0042-lo-vacio-lleva-el-motivo-del-profesional.md), [0044](../adr/0044-recuperar-el-acceso-y-la-contrasena-propia.md)

## Responsabilidad
La atención clínica:
- **la historia clínica, de la que AIDA es el sistema de registro.** Cada atención es un documento de la plataforma
  ([0040](../adr/0040-el-documento-firmado.md)) con los apartados que declara `packs/health/encounter.yaml`;
- **AIDA registra, ordena y valida; no emite juicio clínico** (ruta 140 del repositorio de proceso, postura
  provisional hasta el abogado);
- **los permisos:**
  - `health.read`: leer lo firmado y ver qué borradores hay;
  - `health.record`: escribir un borrador propio;
  - `health.sign`: firmar lo propio.

  En el pack por defecto los tiene solo el rol profesional;
- más adelante: su envío a destinos clínicos declarados, los RIPS que acompañan a la factura y, en M5, el dictado.

Sus pantallas (componentes Blazor) se montan en `Aida.Web`.

## Depende de
`Aida.Platform` (la persona, el documento, la auditoría y los roles) y `Aida.Engine` (la puerta de acciones). Usa los
puertos de captura por interfaz, nunca `Aida.Capture` directamente.

## Expone
| Espacio de nombres | Tipos públicos | Para qué |
|---|---|---|
| `Aida.Arms.Health` | `HealthDeclarations` | El id del brazo, sus permisos, su clase de hecho (`health_changed`) y su clase de documento |
| `Aida.Arms.Health.Setup` | `HealthManifest`, `EncounterTemplate`, `EncounterSection`, `EncounterGroup`, `SectionKind`, `MeasureRules`, `AbsentReason` | Las acciones de `arm.yaml` y los apartados de la atención, con sus textos |
| `Aida.Arms.Health.Desk` | `HealthDesk`, `EncounterList`, `EncounterView`, `EncounterLine`, `EncounterNote`, `EncounterIdentity`, `EncounterEntry`, `EncounterGap` | Ver las atenciones de una persona, abrir una, escribir el borrador, firmarlo y aclararlo, siempre con la contraseña |

## Lo que no hace
- No referencia otro brazo (agenda, facturación, inventario) ni ningún adaptador. La cita atendida de la que sale una
  atención llega como un número de referencia, desde la web.
- No sugiere diagnósticos ni tratamientos.
- No emite facturas.

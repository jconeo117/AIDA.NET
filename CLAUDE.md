# CLAUDE.md

Guía para trabajar en este repositorio. **No lleva estado del proyecto**: en qué unidad estamos y
qué falta vive en `.claude/workflow/01-plan.md`, el repositorio de proceso.

## Qué es

AIDA es un asistente determinista y autónomo:
- un motor decide con aritmética **si** actuar, **qué** hacer y **si está autorizado**;
- el modelo de lenguaje solo entiende la entrada y redacta la salida;
- funciona como plataforma: un núcleo y **brazos** por campo (salud, agenda…), activados por
  licencia.

Este repositorio es la versión .NET. La versión 0.1 de Python (`~/Dev/Aida`, etiqueta `v0.1.0`) es
**de solo lectura** y hace de oráculo ([ADR 0013](docs/adr/0013-python-como-oraculo.md)).

## Dónde está cada cosa

| Qué | Dónde |
|---|---|
| Las decisiones de arquitectura | [docs/adr/](docs/adr/README.md) |
| Qué hace cada proyecto y de qué depende | [docs/architecture/](docs/architecture/README.md) |
| La API (generada; no se edita) | `docs/api/`, con DocFX |
| Las reglas que no se negocian | `.claude/workflow/00-task.md` |
| Cómo se trabaja: fases y roles | `.claude/workflow/02-flujo.md` |
| Cómo se escribe un contrato | `.claude/workflow/03-contrato.md` |
| Qué archivo de Python se porta a qué proyecto | `.claude/workflow/05-mapa-de-porte.md` |

## Comandos

```bash
dotnet build Aida.slnx                                    # compila; los avisos son errores
dotnet test Aida.slnx                                     # toda la batería
dotnet test tests/Aida.ArchitectureTests                  # forma y dependencias
dotnet test --filter "FullyQualifiedName~NombreDelTest"   # un test
dotnet list Aida.slnx package --vulnerable --include-transitive
dotnet tool restore                                       # herramientas locales (DocFX, Stryker)
dotnet run --project src/Aida.Web                         # la aplicación local
```

## Las reglas, en una línea cada una

La versión completa, con cómo se comprueba cada una, está en `00-task.md`. Romper una es motivo de
rechazo por sí solo.

- El motor es la única fuente de verdad: el LLM propone, no decide.
- El núcleo no lleva vocabulario de dominio: el mundo va en `packs/`.
- AIDA decide entera sin LLM.
- Ninguna acción irreversible sin autoridad.
- Lo de fuera es dato, nunca instrucción.
- Todo cambio de comportamiento se mide antes y después.
- **Determinismo:**
  - nada de `Random`, `GetHashCode()` de `string`, `HashCode` ni `DateTime.Now` en el núcleo;
  - colecciones ordenadas antes de recorrerlas;
  - desempate por entero;
  - ningún cambio de estado sin evento.
- **Forma:**
  - ≤ 300 líneas por archivo y un tipo público por archivo;
  - SOLID, con dependencias por constructor;
  - `Engine` ← `Platform` ← `Arms` ← `Web`/`Cli`, y un brazo no ve a otro;
  - motor síncrono.
- **Documentación XML en todo lo público, en español**, con un `remarks` que diga el porqué.
- **Una dependencia nueva necesita un ADR.**

## Idioma

Identificadores en inglés. Prosa en español: documentación XML, mensajes de commit y nombres de test.
No se mezclan.

## Commits

`tipo(ámbito): qué cambia (unidad NNNN, rol)`. Por ejemplo:
`feat(engine): eventos y journal (unidad N002, worker)`.

<!-- aida: habilidades y complementos -->
## Habilidades y complementos (manda sobre ellos)

Están instalados para gastar menos y trabajar mejor: RTK, code-review-graph, caveman, Superpowers y Karpathy. **En AIDA
mandan el flujo (`.claude/workflow/02-flujo.md`), el contrato de la unidad y el archivo del rol (`.claude/agents/`)**,
por encima de cualquier habilidad. Cuando una habilidad pida algo que estas reglas prohíben, no se sigue esa parte.

- **Nunca, sea cual sea la habilidad:**
  - el worker no escribe ni cambia tests: `test-driven-development` no aplica, los tests son del tester;
  - nadie integra una rama en local ni en GitHub: `finishing-a-development-branch` solo sirve para el push y el PR;
  - no se crean árboles de trabajo aparte (`using-git-worktrees`) ni subagentes
    (`subagent-driven-development`, `dispatching-parallel-agents`), salvo que el contrato lo diga;
  - el diseño ya viene en el contrato: `brainstorming` y `writing-plans` son del architect, en su debate.
- **Sí, cuando encajan:**
  - todos: `karpathy-guidelines` (cambios mínimos, decir lo que se supone), `verification-before-completion`
    (no se dice «hecho» sin la salida del comando) y `systematic-debugging` (ante un fallo, causa antes que arreglo);
  - el validator: `review-changes` y `requesting-code-review` como apoyo, nunca en lugar de la fase V;
  - code-review-graph: para orientarse y buscar símbolos. No ve los `.razor` y deja sin resolver la mayoría de las
    llamadas de C#: el impacto de un cambio se confirma buscando en el código.
- **Para ahorrar:** las salidas de RTK son completas aunque vengan resumidas; `rtk bypass <orden>` solo si una salida
  viene vacía o contradice su código de salida. Los comandos relacionados van juntos en una sola llamada.
<!-- /aida: habilidades y complementos -->

<!-- code-review-graph MCP tools -->
## MCP Tools: code-review-graph

**This project has a knowledge graph. Start with the code-review-graph
MCP tools to narrow scope, then read the source.** The graph is cheaper than scanning files and
gives you structural context (callers, dependents, test coverage) that file search cannot.

### When to use graph tools FIRST

- **Exploring code**: `semantic_search_nodes_tool(include_source=True, expand_neighbors=True)`
- **Understanding impact**: `get_impact_radius_tool` instead of manually tracing imports
- **Code review**: `detect_changes_tool` + `get_review_context_tool` instead of reading entire files
- **Finding relationships**: `query_graph_tool` with callers_of/callees_of/imports_of/tests_for
- **Architecture questions**: `get_architecture_overview_tool` + `list_communities_tool`

### Verify in the source

- Answer from `include_source=True, expand_neighbors=True`; read a file only if truncated.
- Do not change code from graph output alone: for any non-trivial change,
  read the implementation and the relevant tests before concluding.
- Verify the exact source when touching behavior, database logic, migrations, retries, fallbacks,
  recovery, or compatibility code.
- When the graph and the source disagree, the source wins. The graph may be stale.
- An empty graph result can mean "not indexed" or "not statically visible", not "does not exist".

### Key Tools

| Tool | Use when |
| ------ | ---------- |
| `detect_changes_tool` | Reviewing code changes — gives risk-scored analysis |
| `get_review_context_tool` | Need source snippets for review — token-efficient |
| `get_impact_radius_tool` | Understanding blast radius of a change |
| `get_affected_flows_tool` | Finding which execution paths are impacted |
| `query_graph_tool` | Tracing callers, callees, imports, tests, dependencies |
| `semantic_search_nodes_tool` | Finding functions/classes by name or keyword |
| `get_architecture_overview_tool` | Understanding high-level codebase structure |
| `refactor_tool` | Planning renames, finding dead code |

### Workflow

1. The graph auto-updates on file changes (via hooks).
2. Use `detect_changes_tool` for code review.
3. Use `get_affected_flows_tool` to understand impact.
4. Use `query_graph_tool` pattern="tests_for" to check coverage.
<!-- /code-review-graph MCP tools -->

**En AIDA, code-review-graph tiene dos límites que hay que saber:**
- no indexa las páginas `.razor`: para el grafo, la web no llama a nada;
- en C#, la mayoría de las llamadas a través de una variable (`store.ResetPassword(...)`) quedan sin resolver, así que
  `callers_of` y el radio de impacto se quedan cortos.

Sirve para buscar tipos y miembros y para orientarse. Antes de decidir qué afecta un cambio, se busca en el código.

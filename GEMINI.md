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

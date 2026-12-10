# 0042 — Lo vacío lleva el motivo del profesional: AIDA no escribe «No consta.» por su cuenta

- **Estado:** Aceptado
- **Fecha:** 2026-12-09
- **Relacionados:** sustituye la regla del «No consta.» del [0040](0040-el-documento-firmado.md) y precisa el
  [0041](0041-lo-firmado-lleva-quien-era-y-quien-firmo.md); [0037](0037-asistente-sin-llm.md),
  [0039](0039-autorizar-lo-irreversible.md)

## Contexto
- Desde N016, un apartado obligatorio vacío se firmaba con «No consta.», después de un aviso. Desde N019, campo a
  campo.
- **La respuesta provisional a A8** (2026-12-09, hipótesis de trabajo, pendiente del abogado) dice que rellenar
  «No consta.» de forma automática puede dar hallazgos en una auditoría de habilitación, porque parece un
  diligenciamiento incompleto. El profesional tiene que decir **por qué** falta cada cosa.
- Hay apartados que no pueden faltar nunca: el motivo de consulta, la agudeza visual sin corrección, la impresión
  diagnóstica y la conducta.
- El resumen digital de atención (RDA, en HL7 FHIR; ruta 141, A13, por verificar) distingue un dato ausente por su
  motivo (`dataAbsentReason`). Guardar el motivo con un código, y no solo con un texto, lo deja preparado.

## Decisión
- **AIDA no escribe nada por su cuenta en lo firmado.** Lo que queda en un campo vacío es el **motivo que eligió el
  profesional**, de una lista del pack que la clínica ajusta.
- **Un hueco es:**
  - un apartado entero vacío, obligatorio o no;
  - o, en un apartado por ojo empezado a medias, cada ojo vacío.

  Un apartado opcional del todo vacío no es un hueco: no existe para la historia.
- **Cada hueco necesita su motivo para poder firmar.** Se elige en la revisión, antes de la contraseña, y se vuelve a
  comprobar detrás de la puerta.
- **Un apartado puede no admitir motivo** (`reason: false` en el pack): mientras esté vacío, no se firma. La pantalla
  pide escribirlo.
- **Al firmar**, cada campo de un hueco guarda:
  - el texto del motivo, que es lo que se lee;
  - su código en `absent.<campo>`, una clave con punto que no puede ser de un apartado, igual que las de la copia del
    [0041](0041-lo-firmado-lleva-quien-era-y-quien-firmo.md).

  La huella cubre los dos.
- **Lo firmado antes de este ADR con «No consta.»** no se toca, porque es inalterable. Solo hay documentos de prueba.

## Consecuencias
- Lo firmado dice quién decidió que faltaba algo, y por qué. Un auditor no ve un hueco sin explicación.
- Firmar pide un paso más cuando hay huecos. Por eso los apartados que casi nunca se llenan (la agudeza con corrección,
  la estenopeica, la visión próxima, el estado refractivo) son opcionales, y no piden motivo si quedan del todo vacíos.
- Lo que se trae de la atención anterior (N019) nunca copia un motivo: un motivo es del día en que se decidió.

## Cómo se hace cumplir
- Tests del brazo:
  - un hueco sin motivo no se firma;
  - un apartado con `reason: false` vacío no se firma, ni siquiera con un motivo;
  - un motivo que no está en la lista, o para algo que no es un hueco, se rechaza;
  - lo firmado lleva el texto y `absent.<campo>`, y la huella los cubre;
  - nada firmado contiene un texto que no escribiera o eligiera el profesional.
- Test de la web: cada hueco tiene su `<select required>`, y un apartado sin motivo posible no deja firmar.

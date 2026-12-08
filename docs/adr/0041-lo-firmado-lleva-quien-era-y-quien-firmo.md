# 0041 — Lo firmado lleva quién era la persona y quién firmó: la identificación y el registro profesional se copian al firmar

- **Estado:** Aceptado
- **Fecha:** 2026-12-07
- **Relacionados:** precisa el [0030](0030-identidad-del-personal.md), el [0038](0038-la-persona-en-la-plataforma.md) y el [0040](0040-el-documento-firmado.md); [0002](0002-agnosticismo-de-dominio.md), [0029](0029-que-se-sella.md), [0039](0039-autorizar-lo-irreversible.md)

## Contexto
- **El abogado respondió A8 y A9** (2026-12-07):
  - la historia clínica incluye la **identificación** de la persona: nombre, tipo y número de documento, fecha de
    nacimiento, sexo, **ocupación, dirección, teléfono y entidad aseguradora**;
  - **cada anotación** lleva fecha, hora, nombre completo, **número de registro o tarjeta profesional** y la firma de
    quien la hace;
  - se diligencia sin espacios en blanco.
- Hasta N017, lo firmado guarda los apartados que escribió el profesional. La identificación se lee de la persona al
  abrir la historia, y el autor es un identificador. **Si la persona cambia de dirección, una historia ya firmada
  mostraría la dirección nueva**: lo firmado cambiaría sin que nadie lo tocara.
- Las cuentas del personal no tienen el registro profesional, y la persona no tiene ocupación, dirección ni quién paga.
- A9 dice además «firma digital o electrónica certificada». Lo que exige «certificada» es la pregunta A3, que sigue
  abierta. Este ADR no cambia **cómo** se firma, solo **qué** queda firmado.

## Decisión
- **La persona gana tres datos opcionales** en la plataforma: la ocupación, la dirección y quién paga (`Payer`: el
  nombre de la entidad, o «Particular»). Van sellados, como el resto de lo que la identifica
  ([0029](0029-que-se-sella.md)). Siguen siendo opcionales para la plataforma: es el brazo que los necesita el que
  los exige.
- **La cuenta del personal gana el registro profesional** (`ProfessionalRegistration`), en claro como el resto de la
  cuenta ([0029](0029-que-se-sella.md), [0030](0030-identidad-del-personal.md)). Lo anota quien gestiona usuarios, y
  queda en la auditoría (`user_registration_changed`). La plataforma lo llama «registro profesional» y no «tarjeta
  médica»: también lo tienen un abogado o un contador ([0002](0002-agnosticismo-de-dominio.md)).
- **Al firmar, el brazo copia en lo firmado quién era la persona y quién firma.** Los campos llevan una clave con
  punto, que no puede ser la de un apartado:
  - `person.*`: el nombre, el teléfono, el documento, la fecha de nacimiento, el sexo, la ocupación, la dirección y
    quién paga;
  - `signer.*`: el nombre y el registro profesional de quien firma.

  La huella cubre esa copia, así que la identificación y el firmante quedan inalterables con el resto. Una nota
  aclaratoria lleva su propio `signer.*`.
- **Lo firmado se lee de esa copia**, nunca de la persona de hoy. Lo firmado antes de este ADR, que no la tiene, se
  sigue leyendo de la persona.
- **El brazo de salud exige** la identificación completa para crear y para firmar una atención, y el registro
  profesional para firmar una atención o una nota. Sin registro, el rechazo llega antes de pedir la contraseña, así
  que no gasta un intento.
- **Lo firmado no deja espacios en blanco:**
  - un apartado obligatorio vacío ya se firmaba con «No consta.» ([0040](0040-el-documento-firmado.md));
  - uno opcional vacío no se muestra.
- **La forma de firmar no cambia** (contraseña repetida, huella y bloqueo; [0039](0039-autorizar-lo-irreversible.md)).
  Si A3 exige un certificado, se cambia en el sitio donde se verifica al firmante, sin tocar lo que se firma.

## Consecuencias
- Una historia firmada se lee igual dentro de diez años, aunque la persona se haya mudado o el profesional haya
  cambiado de registro.
- La copia repite datos que ya están en la persona. Es lo que se pide: lo firmado tiene que bastarse solo.
- Un profesional sin registro no puede firmar hasta que administración lo anote.
- La plataforma sigue sin saber qué es una historia: guarda campos y firma. Qué se copia y cuándo lo decide el brazo.

## Cómo se hace cumplir
- Tests del brazo:
  - tras firmar, cambiar la dirección de la persona no cambia la atención firmada;
  - la huella se recalcula con la copia y coincide;
  - sin registro profesional no se firma, y no se gasta un intento de contraseña;
  - la nota lleva el registro de quien la firma.
- Tests de la plataforma:
  - la ocupación, la dirección y quién paga no aparecen en claro en los bytes de `people`;
  - una base en la versión 5 sube a la 6 sin tocar lo que había, y se sigue entrando con las cuentas de antes.

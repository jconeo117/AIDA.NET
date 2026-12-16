# 0043 — Las copias automáticas: una frase de recuperación que AIDA genera, una clave por archivo y la copia comprobada

- **Estado:** Aceptado; precisado por [0044](0044-recuperar-el-acceso-y-la-contrasena-propia.md)
- **Fecha:** 2026-12-10
- **Relacionados:** precisa el [0036](0036-copia-de-seguridad.md), que las dejaba para «su propia decisión»;
  [0017](0017-cadena-de-suministro.md), [0021](0021-local-primero-y-salidas-autorizadas.md),
  [0029](0029-que-se-sella.md), [0034](0034-clave-del-equipo.md)

## Contexto
- La copia de N011 es manual: alguien la descarga y recuerda su frase. Si el disco del equipo falla y nadie la
  descargó, la clínica pierde sus historias. Eso es un riesgo alto para la habilitación (ruta 141, A6, provisional).
- **Una copia sin nadie delante** necesita cifrar sin que nadie escriba la frase. AIDA tiene que guardar algo con lo que
  cifrar, y la copia tiene que poder abrirse en otro equipo, donde eso que se guardó no existe.
- **El formato `AIDACOPIA2` no admite reutilizar la clave.** El nonce de cada trozo es solo su número. Es seguro porque
  cada archivo saca su clave de una sal nueva. Cifrar varios archivos con la misma clave repetiría los nonces de
  AES-GCM, y eso rompe la confidencialidad y la integridad.
- Respuestas provisionales (L1 a L5 y P1 a P5, 2026-12-10):
  - la frase en papel, en un sobre sellado, es aceptable;
  - la copia puede ir a la carpeta de nube de la clínica, y esa relación es de la clínica con su proveedor;
  - la verificación de cada copia es la constancia que piden en las auditorías;
  - la frase sirve también para recuperar el acceso de administración (N022), con claves separadas.

## Decisión
- **La frase de recuperación la genera AIDA.** Son 32 símbolos del alfabeto de Crockford (sin I, L, O ni U), es decir,
  160 bits, escritos en 8 grupos de 4 separados por guiones. Al leerla se aceptan las minúsculas y se ignoran los
  guiones y los espacios; O se lee como 0, e I y L como 1. Nadie la elige, porque una frase inventada es débil.
- **De la frase salen dos claves separadas:**
  - `maestra = PBKDF2-SHA256(frase normalizada, sal de la instalación, 600 000)`;
  - `clave de copias = HKDF-Expand(maestra, "aida-snapshot-v1")`;
  - `clave de recuperación = HKDF-Expand(maestra, "aida-admin-recovery-v1")`, que se usará en N022 y que N021 no
    calcula.
- **El equipo guarda la clave de copias con la sal y las iteraciones de las que salió**, las tres en un solo archivo
  envuelto con su protector (DPAPI, [0034](0034-clave-del-equipo.md)), `keys/snapshot.key`. La frase y la maestra no
  se guardan nunca. Restaurar en otro equipo pide la frase.
- **Sin acuerdo entre ese archivo y la base no se copia.** La base también guarda la sal y las iteraciones de la última
  frase que AIDA mostró. Son dos escrituras, y entre una y otra algo puede fallar. Si no coinciden, la clave del equipo
  no es la de la frase que tiene la clínica: la copia se rechaza (`key_missing`) y administración ve el aviso de
  generar la frase de nuevo.
- **No poder leer la clave no es lo mismo que no tenerla.** Un archivo ocupado por otro programa, o sin permiso, es
  `key_file_blocked`: no se copia, se avisa, y el aviso dice que **no** se genere otra frase. Pedir una frase nueva por
  un bloqueo de un segundo dejaría sin valor el papel que la clínica tiene guardado.
- **Cada archivo tiene su clave:** `HKDF(clave de copias, sal del archivo, "aida-snapshot-file")`. El formato
  `AIDACOPIA3` lleva en la cabecera la sal de la instalación, las iteraciones y la sal del archivo. Lo demás es lo de
  `AIDACOPIA2`: los trozos, los datos asociados y el contenido. La restauración lee los dos formatos, y la copia
  manual sigue siendo `AIDACOPIA2`.
- **Una copia automática solo cuenta si se lee entera:** se descifra, se extrae y se comprueba la base como al
  restaurar. Se escribe con un nombre temporal, y solo cambia a su nombre final si la comprobación pasa.
- **Las copias viejas se borran solo después de una copia buena**, y solo los archivos con el nombre exacto de las
  copias automáticas. **No poder borrar una vieja no estropea la nueva**: en cuanto la copia está comprobada y
  con su nombre final, el intento es bueno. La que no se dejó borrar se vuelve a intentar con la copia siguiente, y la
  auditoría dice cuántas quedaron. Si contara como un fallo, AIDA repetiría la copia cada hora y llenaría la carpeta.
- **Cuándo se hace:** una vez al día, a la hora que fija administración. Si AIDA estaba apagada a esa hora, se hace al
  arrancar. Tras un fallo se reintenta como mucho cada hora.
- **Cada intento queda en dos sitios:**
  - la auditoría (`auto_snapshot_created` o `auto_snapshot_failed`), firmada por el actor del sistema;
  - una tabla de intentos, que alimenta el estado, el aviso y la constancia en CSV.
- **Sin dependencias nuevas** ([0017](0017-cadena-de-suministro.md)): `HKDF`, `Rfc2898DeriveBytes`, `AesGcm` y
  `RandomNumberGenerator` son de la biblioteca base. El código QR del kit se deja para cuando haga falta, con su ADR.

## Consecuencias
- **La comprobación de una copia usa la clave guardada, no la frase**, que AIDA no tiene. Por eso no puede notar sola
  que la frase del papel es otra, y por eso se exige el acuerdo de arriba antes de copiar.
- Si la respuesta con el kit se pierde por el camino, la frase queda puesta y nadie la vio. Quien la generó no tiene su
  hoja, y tiene que generarla otra vez.
- La clínica tiene una copia comprobada cada día sin que nadie haga nada, y una hoja con la frase para restaurarla en
  otro equipo.
- **Si se pierde la frase, las copias automáticas no se pueden abrir en otro equipo.** Por eso el kit se imprime al
  generarla, y por eso N022 la usa también para recuperar el acceso: un solo papel que guardar.
- Cambiar la frase no vuelve a cifrar las copias anteriores: siguen pidiendo la frase vieja hasta que roten.
- Quien controla el equipo en marcha puede abrir la clave de copias, pero también tiene la base, así que no gana
  nada. Quien solo tiene la carpeta de copias, sin la frase, no puede leer nada.
- AIDA escribe en una carpeta que elige la clínica. Si esa carpeta se sincroniza con su nube, la relación es entre la
  clínica y su proveedor, y la empresa no se vuelve encargada ([0021](0021-local-primero-y-salidas-autorizadas.md)).

## Cómo se hace cumplir
- Tests del formato:
  - `AIDACOPIA3` da y vuelve;
  - la clave de cada archivo es la de HKDF con su sal, y no la clave de copias;
  - una cabecera retocada no verifica;
  - `AIDACOPIA2` se sigue restaurando.
- Tests de la ejecución:
  - un fallo no borra ninguna copia anterior;
  - si la base falla después de guardar la clave, no se copia con esa clave y el estado lo dice;
  - el reparto de las copias viejas solo toca los nombres exactos;
  - una copia vieja que no se deja borrar no convierte en fallida la nueva, ni impide borrar las demás;
  - con el archivo de la clave ocupado, las páginas de administración se abren y dicen qué pasa;
  - la frase no aparece en ningún byte de la carpeta de datos ni de la base.
- La guarda A2: nada de esto se llama «backup» en `Aida.Platform`.

# 0044 — Recuperar el acceso de administración con la frase, y una contraseña que solo conoce su dueño

- **Estado:** Aceptado
- **Fecha:** 2026-12-15
- **Relacionados:** precisa el [0030](0030-identidad-del-personal.md), que no dejaba otra salida que reinstalar, y el
  [0043](0043-copias-automaticas-con-frase-de-recuperacion.md), que reservó la clave de recuperación;
  [0029](0029-que-se-sella.md), [0039](0039-autorizar-lo-irreversible.md)

## Contexto
- Si el único administrador olvida su contraseña o se va, nadie puede gestionar usuarios, copias ni ajustes. La empresa
  no debe ser la salida: para ayudar tendría que abrir la base, y prometemos que no vemos los datos.
- La clínica ya guarda una hoja con una frase de 160 bits ([0043](0043-copias-automaticas-con-frase-de-recuperacion.md)).
- **La contraseña que firma no era solo de quien firma.** Administración escribe la contraseña de cada cuenta al crearla
  o restablecerla, y con esa misma contraseña se firma una historia ([0039](0039-autorizar-lo-irreversible.md)). Según
  la respuesta provisional del 2026-12-15 (ruta 141), la firma electrónica pide el control exclusivo de quien firma
  (Ley 527 de 1999, art. 7; Decreto 2364 de 2012). Falta que lo confirme el abogado.

## Decisión

### Recuperar el acceso
- **Se recupera con la frase vigente y desde el propio servidor**, con la petición llegando por loopback, como el
  primer administrador. No hay llave maestra del fabricante ni recuperación por correo.
- **La base guarda un comprobante, nunca la frase:** `SHA-256(clave de recuperación)`, con la clave del 0043,
  `HKDF-Expand(PBKDF2(frase, sal de la instalación, iteraciones), "aida-admin-recovery-v1")`. Se guarda en la misma
  escritura que la sal, y se compara en tiempo constante. Como está en la base, también sirve después de restaurar una
  copia en otro equipo.
- **Quien recupera elige:**
  - poner una contraseña nueva a una cuenta **activa** que ya gestiona usuarios;
  - crear una cuenta nueva de administración. Es la opción cuando el administrador se fue: entrar con la cuenta de otro
    pondría a su nombre lo que haga quien llega.
- **La frase se comprueba antes que nada.** Con una frase mala no se dice si la cuenta existe.
- **No hay espera tras los fallos.** 160 bits no se adivinan, y una espera solo estorbaría al dueño. Cada intento queda
  en la auditoría: `access_recovered`, o `access_recovery_failed` a nombre del sistema.
- **Se avisa.** Quien gestiona usuarios ve un aviso con la fecha y la cuenta hasta que alguien lo da por visto, y eso
  también queda en la auditoría. La cuenta recuperada no puede quitar su propio aviso, salvo que sea la única que
  gestiona usuarios.
- **Recuperar cierra las sesiones abiertas de esa cuenta.**

### La contraseña propia
- **La contraseña que pone otra persona es temporal.** Vale para entrar y para nada más: hasta cambiarla, toda página
  lleva a `/mi-contrasena` y los demás puntos de entrada contestan como si no hubiera sesión.
- **Con una contraseña temporal no se firma.** Se comprueba también en el brazo, no solo en la web.
- **Cualquiera cambia la suya cuando quiera**, escribiendo la actual. La nueva tiene que ser distinta. Cambiarla cierra
  las demás sesiones de esa cuenta y deja `password_changed`, que dice si la anterior era temporal.
- **Las cuentas que ya existían pasan a temporales** al subir al esquema 8, porque nadie puede probar quién conoce su
  contraseña.

## Consecuencias
- Un solo papel resuelve las dos pérdidas: el equipo y el administrador.
- **Quien tiene la hoja y acceso al servidor puede hacerse administrador.** Administración no ve historias, pero puede
  crear una cuenta que sí las vea. Lo frenan el sobre y el acceso físico, y lo delatan el aviso y la auditoría.
- **Si se pierden a la vez la frase y toda cuenta de administración, AIDA no ofrece ninguna salida** para recuperar la
  administración. Los profesionales siguen entrando y viendo sus historias. El kit y el contrato con la clínica lo dicen.
- **Esto no es «conocimiento cero», y no se anuncia así.** El servidor guarda la clave con la que abre los datos. Quien
  controla ese Windows controla AIDA, también la empresa si la clínica le da acceso remoto.
- **El cambio obligatorio no impide del todo una suplantación.** Administración puede restablecer la contraseña de un
  profesional, entrar primero y poner otra. No puede hacerlo en silencio: el profesional se queda sin poder entrar, y la
  auditoría tiene el restablecimiento, el cambio y el puesto.
- Una frase generada antes de este cambio no tiene comprobante y no recupera el acceso: hay que generar otra. No había
  ninguna instalación en uso.
- La frase nueva sustituye a la anterior para recuperar el acceso. La anterior solo sirve para sus copias.

## Cómo se hace cumplir
- Tests de la recuperación:
  - la frase en minúsculas y sin guiones recupera, y una frase anterior no;
  - con una frase mala nada cambia, y el error es el mismo exista o no la cuenta;
  - una cuenta desactivada o sin permiso de gestionar usuarios no se recupera;
  - la frase no aparece en la base, en la auditoría ni en una respuesta;
  - funciona después de restaurar una copia en un equipo vacío;
  - desde otro equipo de la red no se recupera nada.
- Tests de la contraseña temporal:
  - una cuenta creada o restablecida por otro no abre ninguna página ni firma nada hasta cambiarla;
  - la sesión que ya estaba abierta cuando se restableció tampoco;
  - cambiarla cierra las demás sesiones.

<!--
Nota para quien mantiene este documento (no aparece en el PDF):
- Este archivo es la fuente editable del manual. El PDF se genera a partir de él en
  web/projects/app/public/ayuda/manual-de-uso.pdf y el panel lo sirve en /ayuda/manual-de-uso.pdf.
- Desde la carpeta web/: `npm run manual` vuelve a tomar las capturas (docs/manual/img) y genera el PDF.
  `npm run manual:screenshots` solo toma las capturas y `npm run manual:pdf` solo genera el PDF.
- `npm run manual:web` genera el manual web (web/projects/app/public/manual) desde este archivo; `npm run manual` también lo regenera.
- Las capturas salen del panel real con datos de ejemplo ficticios (web/e2e/manual). Los textos entre comillas
  («Ingresar», «Emitir factura»…) son los del panel: si cambian en el panel, cámbielos también aquí.
-->

# Manual de uso de ImpiFact

## Introducción

ImpiFact es un servicio de facturación electrónica ante la DIAN. Desde su panel web usted puede configurar su empresa para facturar, emitir facturas electrónicas, notas crédito y débito y documentos soporte, registrar ante la DIAN los eventos RADIAN de las facturas que recibe, consultar el estado de cada documento ante la DIAN, descargar sus archivos y enviarlos por correo a sus clientes.

Este manual explica, paso a paso, las tareas del día a día. Las imágenes muestran el panel con datos de ejemplo ficticios: la empresa «Café La Montaña SAS» y sus clientes no existen.

### Quién hace qué

Lo que usted ve en el panel depende de su rol:

| Rol                                | Qué puede hacer                                                                                                                                                               |
| ---------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Administrador de la plataforma     | Crea las empresas y su primer usuario dueño, administra los usuarios de cada empresa y los planes.                                                                            |
| Dueño                              | Configura la empresa y la pasa a producción, administra sus usuarios, emite y consulta documentos, administra clientes, productos y llaves de API, y consulta su plan.        |
| Administrador                      | Hace lo mismo que el dueño, salvo administrar dueños: no crea, cambia ni desactiva a un dueño, no da el rol de dueño y no cambia su propio rol.                              |
| Vendedor                           | Consulta documentos, clientes y productos. Si tiene permiso para emitir, también emite facturas y notas.                                                                      |
| Auxiliar de facturación            | Emite facturas (todos sus tipos) y sus notas crédito y débito, y consulta documentos, clientes y productos. No emite documento soporte, no registra eventos RADIAN ni configura. |
| Contador                           | Consulta documentos, documentos recibidos, reportes y exportaciones, y el plan. No emite ni configura.                                                                        |
| Cliente                            | Ve la página de inicio y los avisos.                                                                                                                                          |

### Requisitos

- Un navegador actualizado (Chrome, Edge, Firefox o Safari) en computador, tableta o celular.
- El correo y la contraseña de su cuenta de ImpiFact. Las cuentas las crea el administrador de la plataforma (el primer dueño de cada empresa) o el dueño de la empresa (vea «Usuarios de la empresa»).

## Ingresar al panel

### Iniciar sesión

1. Abra la dirección del panel que le entregó su proveedor de ImpiFact. A la izquierda está el formulario de ingreso y a la derecha un resumen de lo que hace ImpiFact (en el celular, debajo del formulario).
2. Escriba su **Correo electrónico** y su **Contraseña**. El ojo del campo de la contraseña la muestra u oculta.
3. Haga clic en «Ingresar».

![Pantalla «Iniciar sesión».](img/01-inicio-sesion.png)

Si el correo o la contraseña no son correctos, el panel muestra «El correo o la contraseña no son correctos.». Después de varios intentos fallidos debe esperar un minuto antes de intentar de nuevo.

### Recuperar la contraseña

1. En la pantalla de inicio de sesión, haga clic en «¿Olvidó su contraseña?».
2. Escriba el correo de su cuenta y haga clic en «Enviar el enlace».
3. Abra el correo que recibe y siga el enlace. El enlace vence en 30 minutos y solo sirve una vez.
4. Escriba la **Contraseña nueva** (entre 10 y 256 caracteres), repítala en **Confirme la contraseña nueva** y haga clic en «Guardar la contraseña».

![Pantalla «Recuperar la contraseña».](img/02-recuperar-contrasena.png)

> **Nota:** por seguridad, el panel muestra el mismo mensaje exista o no el correo. Si no recibe el enlace, revise la carpeta de correo no deseado. Al guardar la contraseña nueva se cierran todas sus sesiones abiertas.

### Elegir la empresa

Si su cuenta trabaja con varias empresas, después de ingresar el panel le pide elegir una:

1. Busque la empresa en la lista **Seleccionar empresa**. Cada empresa aparece en una tarjeta con su inicial, su razón social y su NIT.
2. Haga clic en cualquier parte de la tarjeta de la empresa.

![Pantalla «Seleccionar empresa».](img/03-seleccionar-empresa.png)

La tarjeta de la empresa con la que ya está trabajando dice «Empresa activa». Una empresa marcada «Empresa inactiva» no se puede elegir: debajo dice «La plataforma desactivó esta empresa: nadie puede trabajar en ella hasta que la reactive.». Pida al administrador de la plataforma que la reactive.

Todo lo que haga después (emitir, consultar, configurar) se hace sobre esa empresa, la **empresa activa**. Para cambiarla, abra el menú de su cuenta y elija «Cambiar de empresa».

## La pantalla del panel

La pantalla tiene tres partes:

1. **La barra lateral**, a la izquierda, con las secciones agrupadas: «Inicio»; **Emisión** («Nueva factura», «Nota crédito», «Nota débito», «Documento soporte»); **Consulta** («Documentos», «Documentos recibidos», «Clientes», «Productos»), y **Ajustes** («Empresa», «Paso a producción», «Usuarios», «Respaldos», «Llaves de API», «Mi plan», «Avisos»). Solo aparecen las secciones que su rol permite; «Documento soporte» y «Documentos recibidos», además, solo si el plan de la empresa incluye su paquete.
2. **La barra superior**, con el nombre de la empresa activa, el botón de la luna o el sol (cambia entre el modo claro y el oscuro), «Ayuda» (abre este manual en otra pestaña), la campana de avisos (con el número de avisos sin leer) y el menú de su cuenta.
3. **El contenido** de la sección elegida.

![Estructura de la pantalla: barra lateral, barra superior y contenido (aquí, el tablero).](img/04-estructura-pantalla.png)

El menú de su cuenta, a la derecha de la barra superior, muestra su correo y las opciones «Cambiar de empresa» (si trabaja con varias) y «Cerrar sesión».

![Menú de la cuenta abierto.](img/05-menu-cuenta.png)

### En el celular o la tableta

En pantallas angostas la barra lateral se oculta. Toque el botón de menú (las tres líneas, arriba a la izquierda) para abrirla y la «X» para cerrarla.

![Menú de navegación abierto en un celular.](img/06-celular-menu.png)

### Modo claro y oscuro

El panel abre en modo claro. Para trabajar con colores oscuros, haga clic en la luna de la barra superior; para volver al modo claro, haga clic en el sol. El panel recuerda su elección en ese navegador, también en la pantalla de inicio de sesión.

### Campos, listas y fechas

- **Ayuda de cada campo:** el ícono de información (una «i» en un círculo) junto al nombre del campo explica qué escribir. Pase el puntero sobre él, selecciónelo con el teclado o tóquelo en el celular.
- **Ejemplos:** los campos vacíos muestran en gris un ejemplo de lo que se espera (por ejemplo, «Calle 10 # 20-30» en la dirección). El ejemplo no se guarda: escriba el dato real.
- **Listas:** haga clic en la lista y elija una opción. Las listas largas traen un buscador arriba: escriba parte del nombre y elija en los resultados.
- **Fechas:** escriba la fecha como dd/mm/aaaa o haga clic en el calendario y elija el día.
- **Ruta de la página:** arriba del título de algunas páginas aparece la ruta, por ejemplo «Clientes › Nuevo cliente». Haga clic en «Clientes» para volver a la lista.
- **Cambios sin guardar:** si sale de un formulario sin guardar lo que escribió, el panel pregunta en el diálogo **Cambios sin guardar**. «Seguir editando» lo deja en el formulario con lo que escribió; «Salir sin guardar» descarta los cambios.
- **Campos obligatorios:** llevan un asterisco rojo (*). Si falta uno al guardar, el panel lo marca en rojo con el mensaje «Este campo es obligatorio.».
- **Mensajes del panel:** cuando algo se guarda o falla, el panel muestra un mensaje arriba a la derecha, debajo de la barra superior, con un ícono según su tipo (confirmación, información, advertencia o error). Los de confirmación e información se cierran solos después de unos segundos; los de advertencia y error quedan hasta que usted los cierre con la «X» del mensaje.

## Administración de la plataforma

Esta sección es solo para el administrador de la plataforma. Su barra lateral muestra el grupo **Plataforma**, con «Planes», «Empresas», «Monitoreo» y «Auditoría», y la barra superior dice «Administración de la plataforma».

### Crear una empresa

1. En la barra lateral, haga clic en «Empresas». Verá la lista **Empresas de la plataforma**, con su plan actual y su estado. Use **Buscar empresa** para encontrar una por razón social o NIT.
2. Haga clic en «Nueva empresa».
3. Llene los datos de la empresa tal como aparecen en su RUT:
   - **NIT**: solo dígitos, sin puntos ni dígito de verificación. El **Dígito de verificación** se calcula solo.
   - **Razón social**, **Tipo de identificación**, **Tipo de organización** y **Régimen**.
   - **Responsabilidades fiscales**: marque al menos una.
   - **Departamento** y **Municipio**: abra la lista, escriba parte del nombre en el buscador y elíjalo. El municipio queda bloqueado hasta que elija el departamento.
   - **Dirección**, **Teléfono** (entre 7 y 10 dígitos), **Correo electrónico** y **Matrícula mercantil** (si no tiene, escriba 0000000-00).
4. Haga clic en «Crear empresa».

![Formulario «Nueva empresa» con los datos de una empresa de ejemplo.](img/11-plataforma-nueva-empresa.png)

> **Consejo:** cada campo tiene un ícono de información (una «i» en un círculo) con una explicación de qué escribir. Pase el puntero sobre él o selecciónelo con el teclado.

La empresa nueva queda en habilitación (pruebas) para todos sus documentos y recibe una llave de API inicial para su integración.

### Guardar la llave de la empresa

Al crear la empresa, el panel muestra el diálogo **Copie la llave de la empresa**.

1. Haga clic en «Copiar llave» y guárdela en un lugar seguro.
2. Haga clic en «Ya la copié».

![Diálogo «Copie la llave de la empresa».](img/12-plataforma-llave-empresa.png)

> **Importante:** la llave se muestra solo esta vez. Después de cerrar el diálogo no se puede volver a ver.

### Crear el primer dueño

Enseguida el panel abre **Crear usuario** para la empresa nueva. El dueño es quien configura la empresa y crea los demás usuarios.

1. Escriba el **Correo electrónico**, el **Nombre** y, si quiere, el **Teléfono** de la persona.
2. Escriba una **Contraseña** de al menos 10 caracteres.
3. Deje el **Rol** en «Dueño» (o elija «Vendedor» para crear un vendedor).
4. Haga clic en «Crear usuario».

![Diálogo para crear el usuario dueño de la empresa.](img/13-plataforma-crear-dueno.png)

> **Nota:** el panel no guarda la contraseña. Entréguela a la persona por un medio seguro. Para crear más usuarios de una empresa ya creada, abra «Acciones» en su fila de la lista de empresas y elija «Crear usuario».

![Lista «Empresas de la plataforma», con el botón «Acciones» de cada fila.](img/10-plataforma-empresas.png)

Cada fila tiene un botón «Acciones» con «Asignar plan», «Crear usuario», «Usuarios», «Generar respaldo» y «Respaldos», y además «Desactivar» si la empresa está activa o «Reactivar» si está inactiva.

![Menú «Acciones» de una empresa abierto.](img/10-plataforma-empresas-acciones.png)

### Administrar los usuarios de una empresa

1. En «Empresas», busque la empresa, abra «Acciones» en su fila y elija «Usuarios».
2. Se abre la página de usuarios de esa empresa, por ejemplo **Usuarios de Café La Montaña SAS**, con la ruta «Empresas de la plataforma › Usuarios de Café La Montaña SAS». Haga clic en «Empresas de la plataforma» para volver a la lista.
3. Desde ahí cree usuarios con «Nuevo usuario», cambie su rol, desactívelos o reactívelos, igual que el dueño de la empresa (vea «Usuarios de la empresa»).

![Página «Usuarios de Café La Montaña SAS» vista por el administrador de la plataforma.](img/17-plataforma-usuarios-empresa.png)

Como el administrador de la plataforma no es usuario de la empresa, todas las filas muestran sus acciones, también las de los dueños.

### Desactivar o reactivar una empresa

Una empresa nunca se borra: sus facturas son documentos fiscales y se conservan. En su lugar se desactiva.

1. En «Empresas», busque la empresa, abra «Acciones» en su fila y elija «Desactivar».
2. El panel pregunta «¿Desactivar …?» y explica qué pasa: la empresa deja de emitir documentos, sus API keys se revocan para siempre y sus usuarios pierden el acceso (se cierran sus sesiones y ya no pueden elegirla). Las facturas y demás documentos se conservan.
3. Haga clic en «Desactivar empresa» para seguir, o en «Cancelar» para dejarla como está.

La fila pasa a «Inactiva» sin recargar la página, y el panel dice cuántas API keys se revocaron y a cuántos usuarios se les cerró la sesión. Lo ya enviado a la DIAN se sigue consultando; lo que faltaba enviar espera a que la empresa se reactive.

Para que vuelva a trabajar, abra «Acciones» en su fila, elija «Reactivar» y confirme con «Reactivar empresa». Sus usuarios pueden volver a elegirla, pero las API keys revocadas no vuelven: un dueño de la empresa debe crear llaves nuevas.

> **Nota:** solo el administrador de la plataforma puede desactivar o reactivar una empresa.

### Alertas de las empresas

Sobre la lista de «Empresas» hay seis tarjetas. Cada una muestra cuántas empresas tienen esa alerta, contando solo las que coinciden con la búsqueda actual:

- **Todas**: el total de empresas.
- **Certificado vencido**: el certificado digital activo ya venció. La empresa no puede firmar documentos.
- **Certificado por vencer**: el certificado activo vence en 30 días o menos.
- **Sin certificado**: la empresa no tiene un certificado activo.
- **Configuración incompleta**: en el ambiente actual de la factura falta el software de factura o una resolución de factura activa.
- **Resolución por agotar o vencer**: a alguna resolución activa le queda menos del 10 % de sus números o vence en menos de 30 días.

Haga clic en una tarjeta para ver solo las empresas con esa alerta; la tarjeta elegida queda resaltada. Para volver a la lista completa, haga clic en «Todas». La columna **Alertas** de cada fila muestra un ícono por alerta, el mismo de su tarjeta; pase el puntero sobre el ícono para leer su nombre. Las empresas sin alertas dicen «Sin alertas».

![Empresas filtradas por la tarjeta «Configuración incompleta», con los íconos de sus alertas.](img/18-plataforma-alertas.png)

La búsqueda y la tarjeta elegida quedan en la dirección de la página. Puede guardarla o compartirla con otro administrador, y se abrirá con el mismo filtro; el botón «Atrás» del navegador vuelve al filtro anterior.

### Exportar la lista de empresas

1. En «Empresas», escriba la búsqueda o elija la tarjeta de la alerta que necesita.
2. Haga clic en «Exportar» y elija «CSV» o «Excel (.xlsx)».

El archivo (`empresas.csv` o `empresas.xlsx`) trae las empresas que cumplen la búsqueda y el filtro actuales, con su razón social, NIT, correo, plan, estado y alertas. Admite hasta 50.000 empresas; si son más, el panel muestra un mensaje para que acote la búsqueda o filtre por una alerta.

### Respaldos de una empresa

El administrador de la plataforma puede generar y descargar el respaldo de cualquier empresa.

1. En «Empresas», busque la empresa, abra «Acciones» en su fila y elija «Generar respaldo».
2. Se abre el diálogo **Respaldos de …** con el respaldo nuevo en estado «Pendiente». La lista se actualiza sola mientras se prepara; no hace falta recargar la página.
3. Cuando el respaldo quede «Listo», haga clic en «Descargar».

![Diálogo «Respaldos de Café La Montaña SAS» con un respaldo nuevo «Pendiente».](img/18-plataforma-respaldos.png)

Para ver los respaldos sin pedir uno nuevo, elija «Respaldos» en el mismo menú. El contenido y los plazos son los mismos que ve la empresa (vea «Respaldos»). Si la empresa ya tiene un respaldo en preparación, el panel lo avisa y no pide otro.

### Planes

Un plan define qué familias de documentos puede emitir una empresa y cuántos documentos de cada una en cada periodo. Un documento cuenta cuando la DIAN lo acepta; al llegar al límite, la emisión se rechaza.

El plan se vende por paquetes, uno por familia de documentos:

| Paquete                  | Qué incluye                                                                                                         |
| ------------------------ | ------------------------------------------------------------------------------------------------------------------- |
| Facturas y notas         | La factura electrónica en todos sus tipos (AIU, mandato, transporte, exportación…) y sus notas.                     |
| Nómina electrónica       | Los documentos de nómina electrónica.                                                                               |
| Eventos RADIAN           | Los eventos sobre las facturas recibidas (acuse de recibo, recibo del bien, aceptación, reclamo…).                  |
| Documento soporte        | El documento soporte en adquisiciones a no obligados a facturar y su nota de ajuste.                                |
| Factura del sector salud | La factura de los prestadores de servicios de salud (IPS, clínicas). Sus notas son del paquete de facturas y notas. |

1. En la barra lateral, haga clic en «Planes». Verá la lista **Planes de la plataforma** con el periodo, la cantidad de cada paquete y el estado de cada plan. Un paquete que el plan no incluye aparece como «No incluido».
2. Para crear uno, haga clic en «Nuevo plan». Para cambiar uno existente, haga clic en «Editar» en su fila.
3. Escriba el **Nombre** (no se puede repetir) y elija el **Periodo** («Mensual», «Anual» o «Paquete»).
4. En **Documentos por periodo**, marque los paquetes que incluye el plan (por ejemplo, «Incluye factura del sector salud») y escriba la cantidad de documentos de cada uno (0 = el paquete está incluido pero no deja emitir documentos). Un plan nuevo trae marcados facturas y notas, nómina, eventos RADIAN y documento soporte; la factura del sector salud se marca aparte. Debe quedar al menos un paquete marcado.
5. Deje marcado **Plan activo** y haga clic en «Guardar».

Si una empresa intenta emitir un documento de un paquete que su plan no incluye, ImpiFact lo rechaza con un mensaje que nombra el paquete; ese rechazo es distinto del que aparece cuando se agotan los documentos de un paquete incluido.

![Lista de planes.](img/14-plataforma-planes.png)

![Diálogo «Nuevo plan».](img/15-plataforma-nuevo-plan.png)

> **Nota:** un plan inactivo no deja emitir a las empresas que lo tienen asignado. Para suspender un plan sin borrarlo, desmarque **Plan activo**. Con «Empresas», en la fila de un plan, ve qué empresas lo tienen.

> **Nota:** el panel de la empresa oculta lo que su plan no incluye: sin el paquete de documento soporte no aparece «Documento soporte», sin eventos RADIAN no aparece «Documentos recibidos» y sin el paquete de salud el tipo «Factura del sector salud» no aparece en «Tipo de factura». Una empresa sin plan asignado no tiene límites y ve todo.

### Asignar un plan a una empresa

1. En «Empresas», busque la empresa, abra «Acciones» en su fila y elija «Asignar plan».
2. Elija el **Plan** y haga clic en «Asignar plan».

![Diálogo «Asignar plan».](img/16-plataforma-asignar-plan.png)

El plan empieza en ese momento y queda activo; los que la empresa tenía activos se desactivan. Asignar el mismo plan otra vez lo renueva: el periodo empieza de nuevo y el consumo vuelve a cero.

### Monitoreo

En la barra lateral, haga clic en «Monitoreo» para revisar en una sola página cómo va el trabajo de todas las empresas. La tarjeta **Estado de la DIAN** resume las llamadas al servicio de la DIAN de la última hora: «En línea» si la mayoría tuvo respuesta, «Con fallas» si la mayoría quedó sin respuesta y «Sin datos» si no hubo llamadas; también muestra la hora de la última respuesta y de la última falla. La tarjeta **Cola de envíos** cuenta las tareas pendientes (y cuánto lleva esperando la más antigua), en proceso y fallidas, los documentos que esperan la respuesta de la DIAN y los lotes en cola. La tabla **Errores recientes** lista los 20 más recientes, con la fecha, la empresa y su NIT (o «Sistema» si la tarea no es de una empresa), qué falló y el detalle, por ejemplo la regla de la DIAN que rechazó un documento. La página se actualiza sola cada minuto y dice la hora de la última actualización; no hace falta recargarla. Si una actualización falla, sigue mostrando los datos anteriores con un aviso y lo intenta de nuevo en el minuto siguiente.

![Página «Monitoreo»: estado de la DIAN y cola de envíos.](img/19-plataforma-monitoreo.png)

### Registros de auditoría

En la barra lateral, «Auditoría» abre los **Registros de auditoría**: los cambios sensibles de todas las empresas y de la propia plataforma, del más reciente al más antiguo, con la fecha y hora de Colombia, la empresa (o «Sin empresa»), quién hizo el cambio (un usuario del panel, una llave de API, la plataforma o el sistema), la acción y la entidad afectada. Puede filtrar por **NIT de la empresa** (sin dígito de verificación), **Acción**, **Tipo de entidad**, **Actor** y un rango de días con **Desde** y **Hasta**; haga clic en «Aplicar filtros» y la dirección de la página guarda los filtros, así puede compartirla o recargarla y ver lo mismo. Use «Siguiente» y «Anterior» para moverse entre páginas. «Ver» abre el detalle del registro, con su correlación, la dirección IP, el navegador o cliente y los cambios guardados.

![Página «Registros de auditoría» con sus filtros.](img/19-plataforma-auditoria.png)

Quedan registradas estas acciones, cada una con su nombre en español y, debajo, el nombre que se escribe en el filtro **Acción**:

| Acción | Nombre para el filtro | Qué guarda en «Cambios guardados» |
| --- | --- | --- |
| Inicio de sesión | `auth.login_succeeded` | Nada; el usuario es el actor y la empresa es la que eligió. |
| Inicio de sesión fallido | `auth.login_failed` | El motivo: contraseña equivocada, usuario inactivo o bloqueado. Solo si el correo es de un usuario; nunca la contraseña. |
| Cierre de sesión | `auth.logout` | Nada. |
| Contraseña restablecida | `auth.password_reset` | Nada; nunca el enlace ni la contraseña. |
| Empresa creada | `company.created` | Los datos de la empresa. |
| Datos de la empresa actualizados | `company.updated` | Solo los campos que cambiaron, con su valor nuevo. |
| Software DIAN actualizado | `company.software_updated` | La familia, el ambiente y lo que cambió; del PIN, del identificador del software y del id del set de pruebas solo `pin_changed`, `software_id_changed` y `test_set_id_changed` con el valor `true`. |
| Certificado cargado | `company.certificate_uploaded` | El titular, el emisor y la vigencia; nunca el archivo ni su contraseña. |
| Servidor de correo actualizado | `company.mail_settings_updated` | Los campos que cambiaron (servidor, puerto, usuario, cifrado, remitente y si usa el servidor de la plataforma) con su valor nuevo; de la contraseña solo `password_changed: true`. |
| Logo actualizado | `company.logo_updated` | El tipo de imagen y su tamaño en bytes; nunca el archivo. |
| Resolución creada o actualizada | `company.resolution_created`, `company.resolution_updated` | Los datos de la resolución o lo que cambió (también el próximo número); de la clave técnica solo `technical_key_changed: true`. |
| Paso a producción o cambio de ambiente | `company.production_switched`, `company.environment_changed` | Las familias que cambiaron y su ambiente nuevo. |
| Empresa desactivada o reactivada | `company.deactivated`, `company.reactivated` | El estado y, al desactivar, cuántas llaves de API se revocaron. |
| Respaldo solicitado o descargado | `company.backup_requested`, `company.backup_downloaded` | El tipo de respaldo: `manual` o `scheduled` (programado). Un respaldo programado queda a nombre del sistema. |
| Usuario creado | `user.created` | Correo, nombre, teléfono y rol; nunca la contraseña. |
| Rol cambiado, usuario desactivado o reactivado | `user.role_changed`, `user.deactivated`, `user.reactivated` | El rol nuevo o el estado nuevo en la empresa. |
| Llave de API creada o revocada | `api_key.created`, `api_key.revoked` | El nombre, los alcances y el vencimiento; nunca la llave. |
| Plan creado, actualizado o asignado | `plan.created`, `plan.updated`, `plan.assigned` | Los valores del plan, lo que cambió o el plan y su fecha de inicio. |

Una solicitud rechazada (por ejemplo, con un dato inválido) no deja registro, salvo el inicio de sesión fallido. Los documentos no están aquí: tienen su propio historial de estados y eventos.

> **Nota:** los datos sensibles nunca se muestran: el PIN del software, las contraseñas, los certificados, las llaves y los tokens aparecen como `***`. Solo el administrador de la plataforma ve esta pantalla.

![Detalle de un registro: el cambio del software guarda solo `pin_changed`, nunca el PIN.](img/19-plataforma-auditoria-detalle.png)

## Configurar la empresa

Antes de facturar, el dueño completa la configuración de la empresa. En la barra lateral, haga clic en «Empresa». La pantalla **Configuración de la empresa** tiene seis pestañas: «Datos», «Ambientes», «Software», «Certificado», «Resoluciones» y «Paso a producción».

### Datos de la empresa

1. Abra la pestaña «Datos».
2. Revise o complete la identificación tributaria (razón social, tipo de identificación, tipo de organización, régimen y responsabilidades fiscales) y la ubicación y contacto (departamento, municipio, dirección, teléfono, correo electrónico y matrícula mercantil).
3. Haga clic en «Guardar». El panel confirma con «Los cambios se guardaron.».

![Pestaña «Datos» de la configuración de la empresa.](img/20-empresa-datos.png)

La dirección y el correo salen en los documentos electrónicos que emita.

### Ambientes

Cada familia de documentos se envía a la DIAN en **Habilitación (pruebas)** o en **Producción**. La pestaña «Ambientes» muestra el ambiente actual de cada familia. En **Cambiar de ambiente** elija solo las familias que cambian; las demás quedan como están.

![Pestaña «Ambientes».](img/21-empresa-ambientes.png)

> **Advertencia:** pasar una familia a producción es un paso sin vuelta atrás. Lea la sección «Paso a producción» antes de hacerlo.

### Software

En la pestaña «Software» registre los datos que la DIAN le asignó a la empresa en su portal de habilitación:

1. **Identificador del software**: el que aparece en el portal de la DIAN, en «Configurar modos de operación».
2. **PIN del software**: cinco dígitos. No se vuelve a mostrar después de guardar; si lo deja vacío, se conserva el PIN guardado.
3. **Identificador del set de pruebas (TestSetId)**: lo da la DIAN al asociar el software en habilitación.
4. Haga clic en «Guardar». El software queda en la tabla **Software registrado**.

![Pestaña «Software».](img/22-empresa-software.png)

**Software del documento soporte.** Solo si la empresa compra a proveedores no obligados a facturar. El documento soporte tiene su propio software en la DIAN, distinto del de la factura, con su propio identificador, PIN y set de pruebas. Cuando la DIAN habilite el software de la empresa para el «Documento para no obligados a facturar», llene la tarjeta **Software del documento soporte**:

1. **Identificador (documento soporte)**: el del software de documento soporte en el portal de la DIAN, en «Configurar modos de operación».
2. **PIN (documento soporte)**: cinco dígitos. Como el de la factura, no se vuelve a mostrar y, si lo deja vacío, se conserva el guardado.
3. **Identificador del set de pruebas (documento soporte)**: el que le dio la DIAN al asociar el software de documento soporte en habilitación. Es distinto del set de pruebas de la factura.
4. Haga clic en «Guardar el software del documento soporte». El software queda en la tabla **Software registrado** como «Documento soporte», con su set de pruebas.

Guarde también en «Resoluciones» la resolución de numeración del documento soporte (tipo 11, por ejemplo con el prefijo SEDS) que le autorizó la DIAN.

### Certificado digital

Los documentos se firman con el certificado de firma digital de la empresa (archivo .p12 o .pfx).

1. Abra la pestaña «Certificado». Verá los certificados de la empresa, con su titular, emisor, fecha de vencimiento y días restantes.
2. En **Cargar un certificado**, haga clic en «Seleccionar archivo» y elija el **Archivo del certificado** (.p12 o .pfx, máximo 1 MB). Si el archivo no es de ese tipo o pesa más, el panel lo avisa enseguida.
3. Escriba la **Contraseña del certificado**.
4. Haga clic en «Cargar certificado». El panel confirma cuántos días le quedan de vigencia.

![Pestaña «Certificado» con un certificado activo y uno reemplazado.](img/23-empresa-certificado.png)

> **Nota:** el certificado nuevo reemplaza al activo. La contraseña no se guarda en el panel. Renueve el certificado antes de que venza: sin un certificado vigente no se pueden firmar ni enviar documentos.

### Resoluciones de numeración

La pestaña «Resoluciones» guarda los rangos de numeración que la DIAN autorizó para cada tipo de documento.

1. Abra la pestaña «Resoluciones».
2. En **Agregar o actualizar una resolución**, elija el **Tipo de documento** y escriba el **Prefijo**, el **Número de resolución**, la **Fecha de la resolución**, la **Clave técnica** (solo para facturas), el rango (**Desde el número**, **Hasta el número**) y la vigencia (**Vigente desde**, **Vigente hasta**).
3. Haga clic en «Guardar resolución». La resolución aparece en la tabla, con el próximo número, cuántos números quedan y los días de vigencia.

**Ejemplo de habilitación.** Mientras la empresa está en habilitación, la DIAN usa el prefijo SETP con la resolución 18760000001, del 990000000 al 995000000. Haga clic en «Usar el ejemplo de habilitación (SETP)» y el panel llena el formulario con esos datos; luego haga clic en «Guardar resolución».

![Formulario de resolución lleno con el ejemplo de habilitación (SETP).](img/24-empresa-resolucion-ejemplo.png)

![Resolución guardada en la tabla de resoluciones.](img/25-empresa-resoluciones.png)

Otras opciones de esta pestaña:

- **Rangos autorizados en la DIAN**: «Consultar en la DIAN» muestra los rangos que la DIAN tiene registrados para el software de la empresa; «Usar este rango» los copia al formulario.
- «Cambiar próximo número»: úselo si la empresa viene de otro sistema de facturación o ya usó números del rango. El número debe estar dentro del rango y no puede ser menor que el próximo número actual.

### Paso a producción

La pestaña «Paso a producción» (también en la barra lateral) es un asistente con seis pasos en orden y uno opcional, el del documento soporte. Cada paso muestra si está «Completo», «Pendiente», «En curso» o «Bloqueado», y un enlace para ir a la sección donde se completa.

1. **Datos de la empresa**: los datos obligatorios están completos.
2. **Certificado digital**: hay un certificado activo y vigente.
3. **Resolución de numeración**: la factura de venta tiene una resolución vigente, con clave técnica, en el ambiente actual (en habilitación, la de prefijo SETP).
4. **Software y set de pruebas**: el software y el identificador del set de pruebas están guardados.
5. **Set de pruebas de la DIAN**: envía facturas de prueba al set de pruebas.
6. **Documento soporte (opcional)**: el software, la resolución tipo 11 y el set de pruebas del documento soporte; en habilitación, envía documentos soporte de prueba a su set. No bloquea los demás pasos.
7. **Producción**: pasa cada familia de documentos a producción.

![Asistente «Paso a producción» con los primeros pasos completos.](img/26-paso-produccion.png)

Para el set de pruebas:

1. En el paso **Set de pruebas de la DIAN**, haga clic en «Enviar factura de prueba». El panel envía una factura de ejemplo (1 unidad de 10.000 pesos con IVA del 19 % a consumidor final).
2. Espere el resultado, por ejemplo «Factura SETP990000000: Aceptada». La DIAN aprueba el set cuando recibe todos los documentos que pide; puede enviar varias.
3. Si cambió algo en otra pestaña, haga clic en «Volver a revisar» para actualizar el estado de los pasos.

Cuando la DIAN aprueba el set, el paso muestra «La DIAN ya aprobó el set de pruebas.» y ya no ofrece enviar más facturas de prueba. Si el set ya estaba aprobado (por ejemplo, porque lo completó con otro sistema), la primera factura que envíe le trae esa respuesta de la DIAN: esa factura queda rechazada, porque la DIAN ya no valida documentos de un set aprobado, y el paso queda completo.

![Set de pruebas aceptado y paso «Producción» disponible.](img/27-paso-produccion-set-aceptado.png)

Para el set de pruebas del documento soporte (solo si la empresa lo usa):

1. Guarde el software del documento soporte con su set de pruebas en la pestaña «Software» y su resolución tipo 11 en «Resoluciones». Mientras falte el set de pruebas, el paso **Documento soporte (opcional)** lo pide y enlaza a la pestaña «Software».
2. En el paso **Documento soporte (opcional)**, haga clic en «Enviar documento soporte de prueba». El panel envía un documento soporte de ejemplo: la empresa compra 1 unidad de un servicio de 10.000 pesos sin IVA a un proveedor ficticio no obligado a facturar. El botón necesita un certificado vigente.
3. Espere el resultado, por ejemplo «Documento soporte SEDS984000001: Aceptado», con la respuesta de la DIAN. La DIAN indica en su portal cuántos documentos pide el set de pruebas; puede enviar varios.

Cuando la DIAN aprueba el set del documento soporte, el paso queda completo y muestra «La DIAN ya aprobó el set de pruebas del documento soporte.». Como en la factura, si el set ya estaba aprobado, el documento que envíe queda rechazado con la respuesta «Set de prueba con identificador … se encuentra Aceptado» y el paso queda completo. Luego pase a producción la familia «Documento soporte» en el paso **Producción**.

Cuando la DIAN apruebe el set de pruebas en su portal, pase a producción.

> **Advertencia: este paso no se puede deshacer.** Al pasar a producción, la DIAN registra la fecha de inicio de la facturación en producción de la empresa y ese registro no se revierte. Desde ese momento cada documento tiene efecto fiscal real ante la DIAN y no se puede borrar: solo se corrige con notas. Antes de confirmar, verifique los datos de la empresa y el certificado, y tenga a mano la resolución de numeración de producción que le autorizó la DIAN para registrarla en «Resoluciones».

Para pasar a producción:

1. En el paso **Producción**, haga clic en el botón de la familia que va a pasar, por ejemplo «Pasar a producción: Factura electrónica y notas».
2. Lea el diálogo **Confirmar el paso a producción**.
3. Marque «Entiendo que los documentos tendrán efecto fiscal real.».
4. Haga clic en «Pasar a producción».

![Diálogo «Confirmar el paso a producción».](img/28-paso-produccion-confirmar.png)

## Usuarios de la empresa

El dueño y el administrador manejan las personas que trabajan con la empresa en el panel. En la barra lateral, en **Ajustes**, haga clic en «Usuarios». Solo los dueños y los administradores ven esta sección.

La página **Usuarios** muestra el **Nombre**, el **Correo**, el **Teléfono**, el **Rol** («Dueño», «Administrador», «Vendedor», «Auxiliar de facturación» o «Contador») y el **Estado** («Activo» o «Inactivo») de cada usuario. Su propia fila dice «(usted)» y no tiene acciones: «Es su cuenta: no puede cambiar su rol ni desactivarla.».

![Página «Usuarios» con la lista de usuarios de la empresa.](img/29-usuarios-empresa.png)

Debajo de la lista, el recuadro **Qué puede hacer cada rol** resume los cinco roles:

- **Dueño:** configura la empresa, administra los usuarios y las llaves de API, y emite y consulta todos los documentos.
- **Administrador:** hace lo mismo que el dueño, salvo administrar dueños.
- **Vendedor:** emite y consulta todos los documentos, incluidos el documento soporte y los eventos RADIAN. No configura la empresa.
- **Auxiliar de facturación:** emite facturas y sus notas crédito y débito, y consulta documentos. No emite documento soporte, no registra eventos RADIAN y no configura la empresa.
- **Contador:** consulta documentos, reportes y exportaciones, y el plan. No emite ni configura.

Cada persona ve en la barra lateral solo las opciones de su rol. Si escribe en el navegador la dirección de una página que su rol no permite, el panel la lleva a la página de inicio.

### Crear un usuario

1. Haga clic en «Nuevo usuario».
2. Escriba el **Correo electrónico** y el **Nombre** de la persona y, si quiere, su **Teléfono**.
3. Escriba una **Contraseña** de al menos 10 caracteres.
4. Elija el **Rol**. Debajo del campo aparece lo que esa persona podrá hacer. Viene en «Vendedor». El administrador no ve la opción «Dueño»: solo un dueño o el administrador de la plataforma crean dueños.
5. Haga clic en «Crear usuario». El usuario aparece en la lista y ya puede iniciar sesión.

![Diálogo «Nuevo usuario».](img/29-usuarios-nuevo.png)

> **Nota:** el panel no guarda la contraseña. Entréguela a la persona por un medio seguro.

### Cambiar el rol, desactivar o reactivar un usuario

En la fila del usuario:

- «Cambiar rol» abre la lista de los otros roles. Al elegir uno, el rol cambia enseguida.
- «Desactivar» le quita el acceso. Lea el diálogo de confirmación y haga clic en «Desactivar». La persona pierde el acceso a esta empresa y se cierran sus sesiones abiertas. Los documentos que emitió conservan su autor.
- «Reactivar» le devuelve el acceso a un usuario inactivo.

El administrador no cambia ni desactiva a un dueño: en la fila de un dueño ve «Solo un dueño puede cambiar el rol de un dueño o desactivarlo.». Tampoco puede cambiar su propio rol.

> **Importante:** la empresa siempre debe tener al menos un dueño activo. Si el cambio la dejaría sin dueño, el panel no lo hace y muestra «La empresa debe tener al menos un dueño activo: nombre otro dueño antes de hacer este cambio.».

Si otra persona cambió el mismo usuario al mismo tiempo, el panel muestra «Otra persona cambió estos datos al mismo tiempo; la lista se actualizó.» y actualiza la lista solo. Revise la lista y repita el cambio si todavía hace falta.

Las llaves de API no pueden administrar usuarios: hágalo desde el panel con su cuenta de dueño o de administrador.

## Respaldos

El dueño puede descargar una copia de los documentos y los datos de la empresa en un archivo ZIP. En la barra lateral, en **Ajustes**, haga clic en «Respaldos». Solo quienes configuran la empresa ven esta sección.

![Página «Respaldos» con la programación semanal y los respaldos listos.](img/29-respaldos-empresa.png)

### Qué incluye un respaldo

- **Documentos emitidos:** una carpeta por documento con su XML firmado, el AttachedDocument, el PDF, la respuesta de la DIAN y la solicitud con que se emitió.
- **Datos en JSON (carpeta `data`):** la empresa y su configuración, los clientes, los productos, las resoluciones, la lista de documentos, los documentos recibidos y los eventos RADIAN.
- **`manifest.json`:** la fecha del respaldo y cuántos registros y archivos trae.

El respaldo nunca incluye secretos: ni el PIN del software, ni el identificador del software o del set de pruebas, ni el certificado digital o su contraseña, ni la clave técnica de las resoluciones, ni el usuario o la contraseña del correo, ni llaves de API.

> **Nota:** el XML firmado y el AttachedDocument se copian tal como se enviaron a la DIAN. Esos archivos fiscales llevan dentro los datos que exige la DIAN, por ejemplo el identificador del software.

### Generar y descargar un respaldo

1. Haga clic en «Generar respaldo». El respaldo aparece en la lista como «Pendiente» y luego «En preparación».
2. Puede seguir trabajando: la lista se actualiza sola y, cuando termina, la campana de avisos muestra «El respaldo está listo».
3. En la fila del respaldo «Listo», haga clic en «Descargar». El archivo se llama, por ejemplo, `respaldo-900123456-20261129.zip`.

Mientras un respaldo está en preparación no se puede pedir otro. Si algo falla, la fila dice «Falló» y puede generar uno nuevo.

### Programar los respaldos

En **Programación**, elija la **Frecuencia**: «Apagado», «Semanal» o «Mensual». El primer respaldo programado se genera en la madrugada del día siguiente (hora de Colombia) y después cada semana o cada mes. Debajo del selector aparece la fecha del próximo respaldo programado.

### Cuánto tiempo se guardan

- Un respaldo **manual** se puede descargar durante 7 días. Después dice «Vencido» y su archivo se borra.
- De los respaldos **programados** se conservan los últimos 4; cuando llega uno nuevo, el más viejo se borra. En la columna **Disponible hasta** dicen «Se conserva».

Descargue y guarde sus respaldos en un lugar seguro: el archivo trae los datos de sus clientes.

## Clientes y productos

Tener sus clientes y productos guardados hace más rápida la emisión: al facturar, los busca por nombre o código en lugar de escribirlos.

### Clientes

1. En la barra lateral, haga clic en «Clientes». Verá la lista con la identificación, el nombre, el correo y el estado de cada cliente. Use **Buscar por nombre o número de identificación** y **Estado** para filtrar.
2. Para crear uno, haga clic en «Nuevo cliente».
3. Elija el **Tipo de identificación** y escriba el **Número de identificación** (sin dígito de verificación; el **Dígito de verificación (DV)** se calcula solo).
4. Si quiere, haga clic en «Buscar en la DIAN»: si la DIAN tiene registrado al cliente, el panel llena el nombre y el correo. Revíselos antes de guardar.
5. Complete los datos tributarios y de ubicación y contacto. El **Correo para recibir facturas** es al que se envían los documentos.
6. Haga clic en «Guardar».

![Lista de clientes.](img/30-clientes.png)

![Formulario «Nuevo cliente» con los datos traídos de la DIAN.](img/31-cliente-nuevo.png)

Para cambiar los datos de un cliente, haga clic en «Editar» en su fila. «Desactivar» lo oculta al emitir, pero no lo borra: los documentos emitidos lo conservan y puede reactivarlo después con «Reactivar».

### Productos y servicios

1. En la barra lateral, haga clic en «Productos». Verá la lista **Productos y servicios** con el código, el nombre, el precio unitario y el estado.
2. Para crear uno, haga clic en «Nuevo producto».
3. Escriba el **Código**, el **Nombre** y, si quiere, la **Descripción**.
4. Elija la **Unidad de medida**: abra la lista, escriba en el buscador el nombre o el código (por ejemplo KGM) y elíjala en los resultados.
5. Escriba el **Precio unitario sin impuestos**, con punto para los decimales (por ejemplo 12500.50).
6. Elija el **Impuesto** y su tarifa, o «Sin impuesto».
7. Haga clic en «Guardar».

![Lista de productos y servicios.](img/32-productos.png)

![Formulario «Nuevo producto».](img/33-producto-nuevo.png)

## Emitir documentos

### Emitir una factura

1. En la barra lateral, haga clic en «Nueva factura» (o en «Emitir factura» en la lista de documentos).
2. En **Tipo de factura**, deje «Factura estándar» para una venta nacional o elija otro tipo (vea «Tipos de factura» más abajo). El panel muestra solo los datos que pide el tipo elegido.
3. En **Cliente**, escriba la identificación o el nombre en **Buscar cliente** y haga clic en «Elegir» junto al cliente. Si no existe, use «Crear un cliente nuevo».
4. En **Pago**, elija la **Forma de pago** («Contado» o «Crédito») y el **Medio de pago**. A crédito, escriba también la **Fecha de vencimiento** y el **Plazo en días**.
5. En **Líneas**, busque cada producto en **Agregar un producto** y haga clic en «Agregar». Ajuste la **Cantidad**, el precio o el IVA de cada línea si hace falta. Para algo que no está en sus productos, use «Agregar línea libre».
6. Si quiere, escriba **Notas**; aparecen en el PDF de la factura.
7. Revise el recuadro **Totales calculados por el servidor**: subtotal, impuestos y **Total a pagar** los calcula ImpiFact con las reglas de la DIAN.
8. Haga clic en «Emitir factura».

![Pantalla «Emitir factura» con el cliente elegido y los totales.](img/40-factura-nueva.png)

![Líneas de la factura, notas y envío por correo.](img/41-factura-totales.png)

> **Nota:** el botón «Emitir factura» se habilita cuando hay cliente, las líneas están completas y llegaron los totales. Si falta algo, el panel lo indica: «Para emitir elija el cliente, complete las líneas y espere los totales del servidor.».

**Vista previa.** Antes de emitir, «Vista previa» muestra el PDF de la factura en un diálogo, sin enviarla a la DIAN. Desde ahí puede descargarlo con «Descargar PDF». Por ahora la vista previa está disponible para la factura estándar y la del sector salud.

**Envío por correo.** La casilla «Enviar la factura por correo al cliente cuando la DIAN la acepte» viene marcada si el cliente tiene correo. Se le envía, con el PDF y el XML, cuando la DIAN acepta la factura. Si el cliente no tiene correo, agréguelo en su ficha.

Después de emitir, el panel abre el detalle de la factura y muestra «Consultando el estado en la DIAN…» mientras espera la respuesta. No necesita recargar la página: el estado se actualiza solo.

![Detalle de la factura recién emitida, enviada a la DIAN.](img/43-factura-emitida.png)

#### Tipos de factura

Todos los tipos usan el mismo cliente, el mismo pago y las mismas líneas; los totales también los calcula el servidor. Cada tipo agrega sus propios datos, y los campos con el ícono de información explican qué escribir.

![Lista «Tipo de factura» abierta. «Factura del sector salud» no aparece porque el plan de esta empresa no incluye ese paquete.](img/42-factura-tipos.png)

- **Factura AIU.** Para contratos de obra o de servicios que cobran administración, imprevistos y utilidad. Escriba el **Objeto del contrato**. La administración, los imprevistos y la utilidad son líneas de la factura: el botón «Agregar las líneas de administración, imprevistos y utilidad» las crea para que complete el código, el precio y el IVA. La línea que se llama exactamente «Administración» lleva la nota del contrato; si ninguna se llama así, el panel lo advierte.
- **Factura de mandato.** Para vender a nombre de otra persona o empresa. En cada línea vendida por cuenta de un tercero, escriba el **NIT del mandante**; el panel calcula el dígito de verificación. Deje vacías las líneas que son venta propia.
- **Factura de transporte de carga.** Para el servicio de transporte de carga. En cada línea que corresponde a una remesa del RNDC (Registro Nacional de Despachos de Carga), marque «Esta línea es una remesa del RNDC» y escriba el número de la remesa en el RNDC, el número interno, el valor, la unidad y la cantidad transportada.
- **Factura de exportación.** Para ventas al exterior. Usa la resolución y el consecutivo de exportación, que se registran aparte en **Resoluciones de numeración**. Elija el **Incoterm** y escriba las condiciones del transporte y quién responde por el riesgo. Si la factura va en otra moneda, elíjala y escriba la tasa de cambio y su fecha (ImpiFact no la consulta en línea); los precios de las líneas van entonces en esa moneda. Si el comprador está fuera de Colombia, elija su país y escriba la ciudad y el estado o provincia. La marca y el modelo de cada línea son opcionales.
- **Factura del sector salud.** Solo aparece si el plan de la empresa incluye el paquete de factura del sector salud. Para prestadores de servicios de salud: pide el periodo facturado, el tipo de operación del sector salud, los datos del prestador y la cobertura y, si los hay, los usuarios atendidos y el aporte del usuario (copago o cuota moderadora), que se descuenta del valor a pagar.

Si la DIAN o ImpiFact rechazan un dato, el mensaje aparece debajo del campo correspondiente.

### Emitir una nota crédito

La nota crédito anula o rebaja una factura aceptada por la DIAN.

1. Abra el detalle de la factura (desde «Documentos») y haga clic en «Emitir nota crédito». También puede hacer clic en «Nota crédito» en la barra lateral y buscar la factura en **Buscar factura**.
2. Revise la **Factura que se corrige**.
3. Elija el **Concepto de la corrección**, por ejemplo «Anulación de factura electrónica» o «Devolución parcial de los bienes y/o no aceptación parcial del servicio».
4. Revise las **Líneas**: al partir de una factura, el panel copia sus líneas. Ajuste cantidades o quite líneas para una devolución parcial. «Copiar las líneas de la factura» las vuelve a copiar.
5. Haga clic en «Emitir nota crédito».

![Pantalla «Emitir nota crédito».](img/44-nota-credito.png)

### Emitir una nota débito

La nota débito suma cargos (intereses, gastos) a una factura aceptada por la DIAN.

1. En la barra lateral, haga clic en «Nota débito».
2. En **Buscar factura**, escriba el número (con o sin prefijo) o el nombre del cliente y elija la factura. Solo aparecen las facturas aceptadas por la DIAN.
3. Elija el **Concepto de la corrección**, por ejemplo «Intereses» o «Gastos por cobrar».
4. Agregue las líneas con «Agregar línea libre»: **Código**, **Descripción**, **Cantidad** y **Precio unitario**.
5. Haga clic en «Emitir nota débito».

![Pantalla «Emitir nota débito».](img/45-nota-debito.png)

> **Nota:** las notas solo se emiten sobre facturas aceptadas por la DIAN. Si la factura todavía no está aceptada, el panel lo advierte y la nota se rechaza hasta que la DIAN la acepte.

### Emitir un documento soporte

El documento soporte respalda una compra a una persona o empresa que no está obligada a expedir factura, por ejemplo un caficultor que le vende su cosecha. ImpiFact lo envía a la DIAN, que lo valida como cualquier otro documento.

«Documento soporte» aparece en la barra lateral solo si el plan de la empresa incluye el paquete de documento soporte, y solo para el dueño, el administrador y el vendedor. El auxiliar de facturación y el contador no lo ven.

1. En la barra lateral, en **Emisión**, haga clic en «Documento soporte».
2. En **Proveedor (sujeto no obligado)**, escriba los datos de quien le vendió:
   - **Tipo de identificación** y **Número de identificación**. La DIAN no acepta cédula de ciudadanía en el documento soporte: si el proveedor es una persona natural colombiana, elija «NIT» y escriba su número de cédula. Con NIT, el **Dígito de verificación** se calcula solo; revíselo contra el RUT del proveedor, porque la DIAN rechaza el documento si no corresponde.
   - **Nombre o razón social**, **Dirección**, **Teléfono**, **Matrícula mercantil** y **Código postal** (en Colombia, 6 dígitos). El **Correo** es opcional.
3. En **Operación**, elija la **Operación** («Residente» o «No residente»), la **Forma de generación** («Por operación» o «Acumulado semanal»; se aplica a todas las líneas) y la **Fecha de la compra** (en el acumulado semanal, el primer día de la semana). Para un proveedor residente, elija el **Departamento** y después la **Ciudad** de su dirección; para uno no residente, el **País del proveedor** y, si quiere, el **Departamento o estado** y la **Ciudad**.
4. En **Pago**, elija la **Forma de pago** y el **Medio de pago**, como en la factura.
5. En **Líneas**, describa lo que compró: **Descripción**, **Código**, **Cantidad**, **Precio unitario (sin impuestos)** e **IVA** (viene en «0 % (exento)»). Para otra línea, haga clic en «Agregar línea».
6. Si quiere, escriba **Notas**; aparecen en el PDF del documento soporte. Si escribió el correo del proveedor, la casilla «Enviar el documento por correo al proveedor cuando la DIAN lo acepte» se lo envía.
7. Revise **Totales calculados por el servidor** y haga clic en «Emitir documento soporte».

![Pantalla «Emitir documento soporte» con los datos del proveedor.](img/46-documento-soporte.png)

![Pago y líneas del documento soporte, con los totales.](img/46-documento-soporte-lineas.png)

> **Nota:** el botón «Emitir documento soporte» se habilita cuando están los datos del proveedor y las líneas y llegaron los totales. Si falta algo, el panel lo indica: «Para emitir complete los datos del proveedor y las líneas y espere los totales del servidor.».

Después de emitir, el panel abre el detalle del documento soporte, como el de una factura: el **Estado en la DIAN**, el **Correo al proveedor**, los **Archivos**, las **Líneas**, los datos del **Proveedor** y la **Respuesta de la DIAN**, con el CUDS (código único del documento soporte). Lo encuentra después en «Documentos», con el **Tipo de documento** «Documento soporte». Cada documento soporte aceptado cuenta en el paquete de documento soporte del plan.

![Detalle de un documento soporte aceptado, con el botón «Emitir nota de ajuste».](img/47-documento-soporte-detalle.png)

### Emitir una nota de ajuste al documento soporte

La nota de ajuste corrige o anula un documento soporte aceptado por la DIAN, como la nota crédito con una factura. Se emite desde el detalle del documento soporte.

1. En «Documentos», elija el **Tipo de documento** «Documento soporte», aplique los filtros y abra el documento que quiere ajustar.
2. Haga clic en «Emitir nota de ajuste». El botón aparece cuando la DIAN ya aceptó el documento soporte.
3. Revise el **Documento soporte que se ajusta**: número, fecha de emisión, proveedor, total y **Código postal del proveedor**. Si el documento guardado no trae el código postal, escríbalo como en el documento soporte. Para ajustar otro, haga clic en «Cambiar de documento soporte» y búsquelo en **Buscar documento soporte** por número o por el nombre del proveedor.
4. Elija el **Concepto de la corrección**: «Devolución parcial de los bienes y/o no aceptación parcial del servicio», «Anulación del documento soporte en adquisiciones efectuadas a sujetos no obligados a expedir factura de venta o documento equivalente», «Rebaja o descuento parcial o total», «Ajuste de precio» u «Otros».
5. Revise las **Líneas**: el panel copia las del documento soporte. Ajuste cantidades o precios, o quite líneas; «Copiar las líneas del documento soporte» las vuelve a copiar.
6. Si quiere, escriba **Notas** y deje marcada la casilla «Enviar la nota por correo al proveedor cuando la DIAN la acepte».
7. Haga clic en «Emitir nota de ajuste».

![Pantalla «Emitir nota de ajuste» con el documento soporte elegido y el concepto «Ajuste de precio».](img/48-nota-ajuste.png)

En la lista de documentos, la nota aparece con el tipo «Nota de ajuste DS». Las notas de ajuste también cuentan en el paquete de documento soporte.

## Consultar documentos

### Lista de documentos y filtros

En la barra lateral, haga clic en «Documentos». La lista muestra las facturas y notas de la empresa activa, de la más reciente a la más antigua, con su número, tipo, fecha, cliente, total y **Estado DIAN**. Use las flechas al pie de la lista para ver la página anterior o la siguiente.

Para filtrar:

1. Use **Desde** y **Hasta** (fechas), **Tipo de documento**, **Cliente** (identificación o nombre) y **Número** (con prefijo o solo los dígitos).
2. Para filtrar por estado, haga clic en «Más filtros» y marque uno o varios estados en **Estado DIAN**. Para ocultarlos de nuevo, haga clic en «Menos filtros».
3. Si quiere saber cuántos documentos cumplen los filtros, marque «Mostrar cuántos documentos hay».
4. Haga clic en «Aplicar filtros». «Limpiar filtros» los quita.

![Lista de documentos.](img/50-documentos-lista.png)

![Filtros de la lista con «Más filtros» abierto.](img/51-documentos-filtros.png)

> **Consejo:** los filtros quedan en la dirección de la página. Puede guardarla en favoritos o compartirla para volver a la misma consulta.

### Exportar los documentos

1. En «Documentos», aplique los filtros de los documentos que necesita (por ejemplo, un rango de fechas).
2. Haga clic en «Exportar».
3. Elija el formato. El archivo trae los documentos que cumplen los filtros actuales:
   - «Excel (.xlsx)»: para trabajar con las cifras en una hoja de cálculo (sumar, filtrar, hacer tablas).
   - «CSV»: para importar los documentos en otros sistemas, como su programa contable.
   - «PDF»: un informe para imprimir o compartir. No trae la columna CUFE/CUDE y admite hasta 5.000 documentos.

![Menú «Exportar» abierto en la lista de documentos.](img/56-documentos-exportar.png)

El panel confirma la descarga con un mensaje, por ejemplo «Se descargó el archivo de Excel.». Si la consulta tiene más documentos de los que admite el formato, el panel muestra «La exportación tiene demasiadas filas. Acote el rango de fechas e intente de nuevo.». Con más de 5.000 documentos, exporte a «Excel (.xlsx)» o use un rango de fechas más corto.

### Estados de la DIAN

| Estado                    | Qué significa                                                                                                         |
| ------------------------- | --------------------------------------------------------------------------------------------------------------------- |
| Recibido                  | ImpiFact recibió el documento y lo está preparando.                                                                   |
| En cola                   | El documento está firmado y espera su turno para enviarse a la DIAN. El XML firmado ya se puede descargar.            |
| Enviado a la DIAN         | El documento se envió y se espera la respuesta de la DIAN.                                                            |
| Aceptado                  | La DIAN validó el documento. Ya se pueden descargar su PDF, su AttachedDocument y el ZIP del correo.                  |
| Aceptado con advertencias | La DIAN lo aceptó, con observaciones que no impiden su validez. Revíselas en el detalle.                              |
| Rechazado                 | La DIAN no aceptó el documento. Revise el motivo en el detalle, corrija y emita un documento nuevo.                   |
| Sin confirmar             | La DIAN todavía no confirma el resultado. El panel sigue consultando.                                                 |
| Con error                 | El envío a la DIAN falló.                                                                                             |
| Contingencia pendiente    | El documento está en contingencia, pendiente de completar su envío a la DIAN.                                         |

El detalle muestra además el **Correo al cliente**: «Sin enviar», «Enviado» o «Con error».

### Detalle de un documento

Haga clic en el número del documento (o en «Ver») para abrir su detalle. Ahí encuentra:

- El **Estado en la DIAN**, el **Total a pagar** y el estado del **Correo al cliente**.
- **Archivos**: el «XML firmado» (desde que el documento quedó en cola) y, cuando la DIAN lo acepta, el «PDF», el «AttachedDocument» y el «ZIP del correo».
- Las **Líneas**, los **Totales** y los datos del **Cliente**.
- La **Respuesta de la DIAN**: código, mensaje y CUFE (código único de la factura).
- En una factura aceptada, los botones «Emitir nota crédito» y «Emitir nota débito», y la tarjeta **Eventos RADIAN** (vea «Eventos RADIAN de sus facturas emitidas»).
- En un documento soporte aceptado, el botón «Emitir nota de ajuste» (vea «Emitir una nota de ajuste al documento soporte»).

![Detalle de una factura aceptada.](img/53-documento-detalle.png)

### Descargas y reenvío del correo

- Para descargar un archivo, haga clic en su botón en **Archivos** del detalle, o en «XML» o «PDF» en la fila de la lista.
- En **Acciones** del detalle de un documento aceptado:
  - «Reenviar correo al cliente»: vuelve a enviar el documento al correo del cliente. El panel confirma «El correo quedó en cola para enviarse.».
  - «Regenerar PDF» y «Regenerar AttachedDocument»: vuelven a generar esos archivos.
- En la lista, «Más» en la fila de un documento ofrece «Reenviar correo» y «Regenerar PDF».

![Acciones del detalle de un documento aceptado.](img/54-documento-acciones.png)

![Menú «Más» en la fila de un documento.](img/52-documentos-mas-acciones.png)

En el celular, el detalle muestra lo mismo en una sola columna, con los botones de descarga a mano.

![Detalle de un documento en un celular.](img/55-celular-documento.png)

## Documentos recibidos y eventos RADIAN

RADIAN es el registro de la DIAN donde se anotan los eventos de una factura electrónica después de emitida: que el comprador la recibió, que recibió la mercancía o el servicio, y que la aceptó o la reclamó. En «Documentos recibidos» usted carga las facturas que le enviaron sus proveedores y registra ante la DIAN sus eventos como comprador.

Esta sección aparece solo si el plan de la empresa incluye el paquete de eventos RADIAN. La ven el dueño, el administrador, el vendedor, el auxiliar de facturación y el contador, pero solo el dueño, el administrador y el vendedor cargan facturas y registran eventos; el auxiliar de facturación y el contador solo las consultan.

### Lista de documentos recibidos

En la barra lateral, en **Consulta**, haga clic en «Documentos recibidos». La lista **Facturas recibidas** muestra, de la más reciente a la más antigua, el número de cada factura, el proveedor y su NIT, la fecha, el total y la etapa de sus **Eventos RADIAN**: «Sin eventos», «Acuse de recibo», «Bien recibido», «Aceptada», «Aceptada tácitamente» o «Reclamada». En **Acciones**, «Ver» abre el detalle y «XML» descarga la factura.

Para filtrar, escriba el **NIT del proveedor** (sin dígito de verificación) o haga clic en «Más filtros» y elija las fechas **Desde** y **Hasta** (fecha de emisión de la factura). Haga clic en «Aplicar filtros»; «Limpiar filtros» los quita. Los filtros quedan en la dirección de la página.

![Página «Documentos recibidos» con la etapa RADIAN de cada factura.](img/57-recibidos-lista.png)

### Cargar una factura por su CUFE

1. En «Documentos recibidos», haga clic en «Cargar por CUFE».
2. En el diálogo **Cargar factura por CUFE**, pegue en **CUFE** el código único de la factura (hasta 96 caracteres, con números y letras de la a a la f). Aparece en el PDF y en el código QR que le entregó el proveedor.
3. Haga clic en «Cargar factura».

![Diálogo «Cargar factura por CUFE».](img/58-recibidos-cargar-cufe.png)

ImpiFact descarga la factura de la DIAN y abre su detalle. La factura debe estar dirigida a la empresa activa como adquiriente. Si ya estaba cargada, el panel lo avisa y abre la misma factura.

El detalle, **Factura recibida …**, muestra la etapa de sus **Eventos RADIAN**, el **Total a pagar**, la **Fecha de emisión** y el CUFE («Copiar CUFE» lo copia). Debajo están el historial de eventos, **Registrar un evento**, **Lo que reporta la DIAN** y los datos del **Proveedor**, los **Totales** y la **Factura**. «Descargar XML» descarga la factura.

### Registrar un evento de una factura recibida

Los eventos van en orden y cada uno se registra una sola vez:

| Código | Evento                                    | Botón                        | Cuándo se registra                                                                                          |
| ------ | ----------------------------------------- | ---------------------------- | ----------------------------------------------------------------------------------------------------------- |
| 030    | Acuse de recibo de la factura             | «Acuse de recibo»            | Cuando la empresa recibe la factura. Es el primero.                                                         |
| 032    | Recibo del bien o prestación del servicio | «Recibo del bien o servicio» | Cuando la empresa recibe la mercancía o el servicio facturado. Requiere el acuse de recibo.                 |
| 033    | Aceptación expresa                        | «Aceptar»                    | Cuando la empresa acepta la factura. Requiere el acuse y el recibo del bien; después no podrá reclamarla.   |
| 031    | Reclamo de la factura                     | «Reclamar»                   | Cuando la empresa no acepta la factura. Requiere el acuse y el recibo del bien; después no podrá aceptarla. |

1. Abra el detalle de la factura recibida. En **Registrar un evento**, el botón del paso siguiente aparece resaltado. Debajo de un botón deshabilitado, el panel dice por qué, por ejemplo «Requiere antes: Acuse de recibo de la factura.» o «Ya está registrado.».
2. Haga clic en el botón del evento. El diálogo explica qué informa ese evento a la DIAN y al proveedor.
3. Si quiere que el evento lleve el nombre de quien recibe o decide, marque «Indicar la persona que recibe o decide» y escriba su **Número de documento**, **Nombres**, **Apellidos**, **Cargo** y **Área o dependencia**. Si no la indica, el evento va a nombre de la empresa.
4. Haga clic en «Continuar».
5. El panel pregunta si quiere registrar el evento ante la DIAN. Haga clic en «Registrar en la DIAN» para enviarlo, o en «Volver» para revisarlo.

![Pregunta antes de registrar el acuse de recibo ante la DIAN.](img/59-recibida-confirmar.png)

> **Importante:** un evento registrado no se puede deshacer ni anular. Por eso el panel siempre pregunta antes de enviarlo.

Cuando la DIAN registra el evento, el panel lo confirma y el evento aparece en **Eventos RADIAN**, con su fecha, su número y la respuesta de la DIAN; el botón del paso siguiente se habilita. Si la DIAN lo rechaza, el historial muestra las reglas que no se cumplieron: revíselas y vuelva a enviarlo si corresponde. Si la DIAN no lo confirma, vuelva a enviarlo; ImpiFact reenvía el mismo XML firmado.

![Factura recibida con el acuse de recibo registrado y el siguiente paso habilitado.](img/59-recibida-detalle.png)

Para reclamar una factura, elija además el **Motivo del reclamo**: «01 · Documento con inconsistencias», «02 · Mercancía no entregada totalmente», «03 · Mercancía no entregada parcialmente» o «04 · Servicio no prestado».

![Diálogo «Reclamar la factura» con el motivo del reclamo.](img/59-recibida-reclamo.png)

En **Lo que reporta la DIAN**, «Consultar en la DIAN» muestra los eventos que la DIAN tiene registrados para la factura, de todos los participantes: también los del proveedor y los de terceros.

### Facturas de contado

La DIAN solo admite eventos RADIAN sobre facturas a crédito (regla LGC62): rechaza los eventos de una factura de contado. Por eso, si la factura es de contado, el panel avisa en **Registrar un evento** «Los eventos RADIAN solo aplican a facturas a crédito. Esta factura es de contado, así que la DIAN los rechazaría.» y deshabilita todos los botones de eventos.

![Factura recibida de contado: el aviso y los botones de eventos deshabilitados.](img/59-recibida-contado.png)

### Eventos RADIAN de sus facturas emitidas

El detalle de una factura que usted emitió y que la DIAN aceptó tiene la tarjeta **Eventos RADIAN**. En sus facturas, quien registra el acuse, el recibo del bien y la aceptación o el reclamo es su cliente, el adquiriente:

1. Abra el detalle de la factura desde «Documentos».
2. En **Lo que reporta la DIAN**, haga clic en «Consultar en la DIAN» para ver los eventos que su cliente y otros participantes registraron.
3. Si pasaron 3 días hábiles desde el recibo del bien o servicio y el cliente no aceptó ni reclamó la factura, haga clic en «Aceptación tácita». El panel pregunta antes de enviarla; haga clic en «Registrar en la DIAN». Con este evento la empresa declara bajo juramento que el adquiriente no aceptó ni reclamó la factura en ese plazo.

![Tarjeta «Eventos RADIAN» de una factura emitida, con los eventos que reporta la DIAN.](img/60-factura-eventos-radian.png)

El botón «Aceptación tácita» lo ven el dueño, el administrador y el vendedor. Como en las facturas recibidas, en una factura de contado el botón queda deshabilitado con el mismo aviso.

## Tablero, avisos, llaves de API y plan

### Tablero

Al ingresar, el dueño y el vendedor ven el **Tablero** de la empresa activa (la pantalla «Inicio»):

- **Documentos del mes**, **Aceptados por la DIAN**, **Rechazados o con error** y **Vigencia del certificado**.
- **Últimos 12 meses**: documentos por mes. «Ver los datos en una tabla» muestra las mismas cifras en una tabla.
- **Documentos** del mes por estado.
- **Plan**: el consumo del periodo.
- **Certificado de firma**: cuándo vence. Si vence pronto, el panel lo resalta y dice «Renuévelo pronto.».
- **Resoluciones por agotarse**: resoluciones con pocos números o por vencer.

![Tablero: plan, certificado y resoluciones por agotarse.](img/61-tablero-plan-certificado.png)

### Avisos

La campana de la barra superior muestra cuántos avisos sin leer tiene. ImpiFact avisa, entre otras cosas, cuando la DIAN rechaza un documento, cuando el certificado está por vencer y cuando una resolución se está quedando sin números o por vencer.

1. Haga clic en la campana para ver los últimos avisos.
2. «Marcar como leído» marca un aviso; «Marcar todos como leídos», todos.
3. «Ver todos los avisos» abre la página **Avisos** (también en la barra lateral), donde **Mostrar** filtra «Todos» o «Sin leer».

![Avisos desde la campana.](img/62-avisos-campana.png)

![Página «Avisos».](img/63-avisos.png)

### Llaves de API

Las llaves de API permiten que sus otros sistemas (tienda en línea, ERP) emitan y consulten documentos de esta empresa sin usar el panel. Las usa quien hace la integración.

1. En la barra lateral, haga clic en «Llaves de API».
2. En **Nueva llave**, escriba el **Nombre de la llave** (para reconocerla después, por ejemplo «Tienda en línea»).
3. Marque los **Permisos**: «Consultar documentos y descargar sus archivos», «Emitir documentos (facturas y notas)», «Emitir solo facturas y sus notas crédito y débito (sin documento soporte ni eventos RADIAN)» o «Cambiar la configuración de la empresa». Solo puede dar los permisos que usted tiene; quien emite documentos también puede dar el de emitir solo facturas.
4. Si quiere que venza, escriba o elija en el calendario la fecha en **Vence el (opcional)**.
5. Haga clic en «Crear llave».
6. En el diálogo **Copie su llave ahora**, haga clic en «Copiar llave», guárdela en un lugar seguro y haga clic en «Ya la copié».

![Pantalla «Llaves de API» con el formulario de una llave nueva.](img/64-llaves-api.png)

![Diálogo «Copie su llave ahora».](img/65-llave-creada.png)

> **Importante:** por seguridad, esta es la única vez que la llave se muestra completa. Si la pierde, revóquela y cree otra.

La tabla **Llaves de la empresa** muestra cómo comienza cada llave, sus permisos, su vencimiento, su último uso y su estado. Con «Revocar», la llave deja de funcionar en máximo un minuto y los sistemas que la usen ya no podrán conectarse.

> **Advertencia:** revocar una llave no se puede deshacer.

### Mi plan

En la barra lateral, haga clic en «Mi plan» para ver el plan contratado por la empresa, su periodo y estado, los **Paquetes incluidos** y los **Documentos del periodo**: cuántos ha usado y cuántos le quedan de cada familia. El consumo sube cuando la DIAN acepta un documento. Una factura del sector salud cuenta en su propio paquete; sus notas cuentan en facturas y notas.

![Pantalla «Mi plan».](img/66-mi-plan.png)

Si la empresa no tiene un plan contratado, comuníquese con su proveedor de ImpiFact.

## Preguntas frecuentes y solución de problemas

### La DIAN rechazó un documento

Recibirá el aviso «La DIAN rechazó un documento» y el documento quedará en estado «Rechazado».

1. Abra el detalle del documento.
2. Lea el código y el mensaje en **Respuesta de la DIAN**: indican la regla que no se cumplió.
3. Corrija el dato (por ejemplo, el correo del cliente en su ficha o los datos de la empresa).
4. Emita un documento nuevo.

![Detalle de una factura rechazada con la respuesta de la DIAN.](img/70-documento-rechazado.png)

### El certificado está por vencer

El tablero muestra los días que le quedan al certificado y ImpiFact le envía un aviso antes de que venza. Pida el certificado nuevo a su entidad de certificación y cárguelo en «Empresa» > «Certificado». Después de la fecha de vencimiento no se pueden firmar ni enviar documentos a la DIAN.

### La resolución se está agotando o va a vencer

El tablero la muestra en **Resoluciones por agotarse** y ImpiFact le envía un aviso. Solicite a la DIAN una nueva resolución de numeración y regístrela en «Empresa» > «Resoluciones» antes de que se agoten los números o termine la vigencia.

### Se acabaron los documentos del plan

Cuando la empresa usa todos los documentos de su plan, la emisión se rechaza. Revise el consumo en «Mi plan» y comuníquese con su proveedor de ImpiFact para renovarlo o cambiarlo. Si el mensaje dice que el plan no incluye un paquete (por ejemplo, la factura del sector salud), pida a su proveedor que agregue ese paquete al plan.

### Mi sesión se cerró sola

Para proteger su información, si pasa un tiempo sin actividad el panel muestra el aviso **Su sesión se cerrará por inactividad**. Haga clic en «Seguir conectado» para continuar.

![Aviso de cierre de sesión por inactividad.](img/71-aviso-inactividad.png)

Si no responde, la sesión se cierra y el panel muestra «Su sesión se cerró por inactividad. Inicie sesión de nuevo para continuar.». Ingrese otra vez con su correo y su contraseña.

![Inicio de sesión después del cierre por inactividad.](img/72-sesion-cerrada.png)

### No veo una sección del menú

La barra lateral solo muestra las secciones que su rol permite (vea «Quién hace qué»). Si necesita otra, pida al dueño de la empresa que revise su usuario. «Documento soporte» y «Documentos recibidos» aparecen además solo si el plan de la empresa incluye el paquete de documento soporte o el de eventos RADIAN; si falta, pida a su proveedor de ImpiFact que lo agregue al plan.

# Manual de Usuario - Auditores Médicos

Bienvenido al **SistemaJARB - Monitor IA de Glosas**. Esta herramienta automatiza la lectura de los correos masivos de las aseguradoras, extrae los valores objetados mediante Inteligencia Artificial y te los presenta para una validación rápida a un clic.

## 1. Ingreso al Sistema
1. Abre tu navegador web (Google Chrome o Edge).
2. Ingresa a la dirección web provista por tu departamento de sistemas (Ej: `http://servidor:5117`).
3. Ingresa la contraseña administrativa de la aplicación cuando la pantalla segura lo solicite.

## 2. Navegando el Panel (Dashboard)
El sistema está dividido en pestañas en el lado izquierdo:
- **Dashboard:** Resumen global, facturas recientes extraídas por la IA.
- **Facturas:** Histórico y buscador total de facturas.
- **Remitentes:** Gestión de EPS autorizadas.
- **Rendimiento e IA:** Consumo del dinero en OpenAI y estado de la RAM/Red.

## 3. ¿Cómo Auditar una Factura? (El Flujo Diario)

Tu trabajo diario consiste en revisar lo que la IA detectó y validarlo o rechazarlo para que viaje al sistema contable.

1. En el **Dashboard**, revisa la lista de facturas pendientes. Si una factura tiene glosa detectada, el valor "Glosado" aparecerá en naranja y un ícono de alerta ⚠️.
2. Haz clic en el botón **"Soportes"** de esa fila. Se abrirá el documento original de la EPS para que puedas verificar visualmente.
3. Haz clic en el botón de **"Detalles"** (La lupa 🔍).
4. Verás el motivo textual exacto que la IA extrajo del PDF.
5. En la parte inferior de la ventana, toma tu decisión de auditoría:
   - **Validar Factura (Limpia) [Botón Verde]:** Usa este botón si el valor descontado NO es una glosa real (Ej. retención en la fuente). La factura se marca terminada pero NO ingresa a contabilidad como glosa.
   - **Crear Glosa (GL) [Botón Azul]:** Usa este si el soporte confirma una glosa. El sistema te pedirá digitar el valor exacto para insertarlo de forma permanente en el ERP de la clínica.
   - **Devolver Total (DV) [Botón Rojo]:** Usa este botón si la factura completa fue devuelta.

## 4. Gestión de Remitentes Autorizados
El robot IA **solo lee correos** que provengan de EPS confiables. Si SURA comienza a usar un nuevo correo para enviar comprobantes, debes enseñárselo al robot.

1. Ve a la pestaña **Remitentes**.
2. Haz clic en **"+ Nuevo Remitente"**.
3. Escribe la dirección del correo (ej. `notificaciones@sura.com`) y el nombre (`SURA`).
4. Da clic en "Registrar". El robot empezará a leer correos de ese origen inmediatamente.

## 5. Preguntas Frecuentes (FAQ)

**¿Qué pasa si el saldo de OpenAI se agota?**
El sistema se detendrá automáticamente por seguridad. Los correos que la IA intente procesar y fallen por falta de saldo, serán **devueltos al estado de "No Leído"** en la bandeja de entrada de Gmail. Así, cuando el equipo de gerencia recargue la tarjeta, el sistema los retomará donde los dejó sin perder ningún PDF.

**El panel muestra una advertencia de costo elevado, ¿debo asustarme?**
En la pestaña "Rendimiento e IA" verás un estimado de gasto. Si la barra llega a rojo (Cerca de tus USD $5 recargados), notifica a Gerencia/Sistemas para que realicen un pago en la plataforma de OpenAI, o de lo contrario el robot parará.

**Aprobé una glosa por error, ¿puedo deshacerlo aquí?**
No. Por diseño, este sistema inyecta datos al ERP, no los administra. Si cometes un error grave y le das "Aprobar", debes entrar a tu ERP habitual (o contactar a Sistemas) para solicitar la eliminación de ese número de factura en las objeciones.

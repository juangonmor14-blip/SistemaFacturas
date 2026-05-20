# Manual de Usuario — Auditores Médicos

El **Sistema JARB (Monitor de Glosas IA)** automatiza la lectura y clasificación de las objeciones enviadas por las aseguradoras médicas (EPS), permitiendo revisarlas, validarlas y enviarlas al sistema contable con pocos clics.

---

## 1. Ingreso a la Plataforma
1. Inicia tu navegador de preferencia (Edge, Google Chrome).
2. Escribe la URL de acceso local (ejemplo: `http://192.168.0.90:5117`).
3. Ingresa con tu usuario y contraseña institucional autorizada.

---

## 2. Navegación Interactiva (El Panel)
El panel se organiza a través de un menú lateral izquierdo. La navegación ha sido optimizada con las siguientes funciones táctiles e interactivas:
- **Dashboard**: Vista principal con gráficas dinámicas de volumen y distribución por EPS.
- **Acceso Rápido desde las Tarjetas de Métricas**: En el Dashboard, puedes hacer clic sobre cualquier tarjeta de indicador para dirigirte directamente a su pestaña correspondiente:
  - Al hacer clic en **"Correos Procesados"** serás redirigido a **Remitentes**.
  - Al hacer clic en **"Facturas con Glosa"**, **"Ítems Glosados"**, **"Total Glosado"** o **"Total Facturado"** viajarás a **Facturas**.
  - Al hacer clic en **"Extracción Texto"** o **"Extracción Escáner"** irás al panel de **Rendimiento e IA**.
- **Facturas**: Histórico general con un motor de búsqueda instantáneo (empieza a buscar mientras escribes sin necesidad de presionar enter).
- **Remitentes**: Listas blancas de los buzones de correo autorizados para lectura del robot.
- **Rendimiento e IA**: Detalle del rendimiento del hardware, velocidad media de la IA y el control persistente del saldo en dólares de la API de OpenAI.

---

## 3. Flujo Diario de Auditoría (Paso a Paso)

1.  **Revisión del Listado**: Observa las facturas en estado **Pendiente**. Las facturas que la IA detecte con cobros objetados mostrarán el valor total de la glosa en color naranja.
2.  **Consulta de Soporte PDF**: Haz clic en el botón de página (ejemplo: `Pág 2`) para visualizar el archivo de soporte PDF directamente en la hoja donde la IA localizó la glosa.
    - *Nota*: Si deseas ajustar o cambiar el rango de páginas, digítalo en las casillas correspondientes y haz clic en el botón guardar (ícono de disquete verde).
3.  **Auditoría Humana (Toma de Decisiones)**: Haz clic en **"Detalles"** (ícono de lupa) en la fila de la factura para desplegar el modal. Podrás ver los códigos médicos específicos, los valores objetados de manera individual y la explicación de la IA. Elige una de las acciones:
    - **Validar Factura (Limpia)**: Registra la factura como finalizada y correcta. No genera glosas en contabilidad.
    - **Crear Glosa (GL)**: Confirma la objeción en el ERP. El sistema requerirá el monto a glosar para insertarlo permanentemente.
    - **Devolver (Total) (DV)**: Inyecta una devolución de valor total en el ERP contable.
    - **Marcar Pendiente**: Mantiene la factura en la lista para un análisis posterior.

---

## 4. Derechos de Autor e Información Legal
Este sistema es un software de propiedad exclusiva de **Juan Pablo González Moreno (C.C 1.141.114.396)**, desarrollado para el uso autorizado de **JARBSALUD IPS S.A.S.**.

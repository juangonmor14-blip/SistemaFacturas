# Contrato de Licencia de Software y Propiedad Intelectual

**Producto:** Sistema JARB (Monitor de Glosas IA y Procesamiento Automático de Facturas)  
**Versión:** 2.5.1  
**Fecha de Vigencia:** 20 de Mayo, 2026  

---

## 1. Declaración de Propiedad Intelectual y Derechos de Autor

Este software, incluyendo pero no limitado a su código fuente, ejecutables, interfaces gráficas (UI/UX), algoritmos de Inteligencia Artificial (Prompting y Flujo de Procesamiento), bases de datos de cuarentena y toda la documentación técnica adjunta, es de **propiedad intelectual y autoría exclusiva** de:

*   **Licenciante/Desarrollador:** Juan Pablo González Moreno  
*   **Identificación:** Cédula de Ciudadanía N° 1.141.114.396  

El Desarrollador retiene de manera ilimitada y exclusiva todos los derechos morales, patrimoniales, de copia (Copyright), marcas y patentes sobre el Software a nivel global.

---

## 2. Concesión de Licencia de Uso a Terceros

El Desarrollador otorga una licencia de uso de software bajo las siguientes condiciones específicas:

*   **Licenciatario Autorizado:** GRUPO EMPRESARIAL JARBSALUD IPS S.A.S.  
*   **Carácter de la Licencia:** Comercial, No Exclusiva, Intransferible y de Ámbito de Operación Limitado a las sedes internas de JARBSALUD.  
*   **Permiso de Uso:** JARBSALUD IPS S.A.S. está autorizada para ejecutar, operar y mantener el sistema instalado en sus servidores de producción local (`.90`) para optimizar el flujo de auditoría de sus cuentas médicas y ERP contable.
*   **Prohibición de Transferencia:** Queda estrictamente prohibido al Licenciatario vender, sublicenciar, alquilar, arrendar, ceder o transferir de forma total o parcial el software, su código fuente o su derecho de uso a cualquier persona natural o jurídica ajena a GRUPO EMPRESARIAL JARBSALUD IPS S.A.S.

---

## 3. Reservas y Derechos de Comercialización Libre

El Desarrollador (Juan Pablo González Moreno) se reserva expresamente todos los derechos de explotación económica comercial del producto, estando plenamente facultado para:

1.  Vender, comercializar, transferir o arrendar licencias de este software a cualquier otra clínica, hospital, IPS, EPS, o entidad de salud a nivel nacional o internacional.
2.  Desarrollar versiones derivadas, módulos adicionales, marcas blancas o redistribuciones basadas en este sistema.
3.  Modificar la arquitectura, licenciamiento y precios para clientes externos sin requerir autorización previa de JARBSALUD IPS S.A.S.

---

## 4. Componentes de Terceros (Licencias Open Source)

El sistema utiliza las siguientes librerías de código abierto para su funcionamiento, las cuales se rigen por sus propios términos de licencia:

| Componente | Licencia | Uso en el Sistema |
| :--- | :--- | :--- |
| .NET 8 Runtime (Microsoft) | MIT License | Motor de ejecución del Backend |
| Entity Framework Core | MIT License | ORM para Base de Datos (PostgreSQL & SQL Server) |
| MailKit / MimeKit | MIT License | Conexión e integración IMAP con Gmail |
| PdfPig | Apache 2.0 | Extracción nativa de texto en PDFs legibles |
| PdfSharpCore | MIT License | Fusión y procesamiento visual de documentos PDF |
| PDFtoImage | MIT License | Conversión de páginas PDF a imágenes JPG para visión |
| Serilog | Apache 2.0 | Motor de logs estructurados persistentes |
| Lucide Icons | ISC License | Biblioteca de iconos de la interfaz de usuario |
| OpenAI API | Términos OpenAI | Clasificación mediante Modelos GPT-4 Turbo y Vision |

---

## 5. Exclusión de Garantías y Responsabilidad

*   El software se entrega "tal cual" (as is), habiéndose validado y personalizado para los procesos de JARBSALUD IPS S.A.S.
*   El Desarrollador no se hace responsable por pérdidas financieras resultantes de fallos en proveedores externos (como caídas en el servicio de OpenAI o Gmail).
*   El Licenciatario es responsable exclusivo del resguardo y uso confidencial de las API Keys, credenciales de correo e inyecciones de datos en el ERP.

---

**© 2026, Juan Pablo González Moreno.** Todos los derechos reservados.

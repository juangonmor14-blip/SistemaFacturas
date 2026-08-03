using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Facturas.Core.Data;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MimeKit;
using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.IO;

namespace ApiFacturas.Services;

public class GmailTriggerService : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IConfiguration _configuration;
    private readonly ILogger<GmailTriggerService> _logger;

    // Control flag: allows pausing/resuming from API
    public static volatile bool IsEnabled = false;
    public static DateTime? LastRunTime { get; private set; }
    public static string? LastRunStatus { get; private set; }
    public static int TotalProcessed { get; private set; }

    public GmailTriggerService(IServiceProvider serviceProvider, IConfiguration configuration, ILogger<GmailTriggerService> logger)
    {
        _serviceProvider = serviceProvider;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Iniciando servicio de lectura de correos...");

        while (!stoppingToken.IsCancellationRequested)
        {
            if (IsEnabled)
            {
                var ciclo = new Facturas.Core.Models.AuditRendimientoWorker
                {
                    FechaInicio    = DateTime.UtcNow,
                    MemoriaMbInicio = (decimal)(GC.GetTotalMemory(false) / 1024.0 / 1024.0)
                };

                try
                {
                    await ProcessEmailsAsync(stoppingToken, auditCiclo: ciclo);
                    LastRunStatus = "OK";
                }
                catch (Exception ex)
                {
                    LastRunStatus = $"Error: {ex.Message}";
                    _logger.LogError(ex, "Excepción durante la iteración del ciclo IMAP");
                    SystemHealthMonitor.LogAlert("Error Worker IMAP", ex.Message, "GMail_Sync");
                }
                finally
                {
                    ciclo.FechaFin       = DateTime.UtcNow;
                    ciclo.DuracionTotalMs = (int)(ciclo.FechaFin.Value - ciclo.FechaInicio).TotalMilliseconds;
                    ciclo.MemoriaMbFin   = (decimal)(GC.GetTotalMemory(false) / 1024.0 / 1024.0);

                    using var scope = _serviceProvider.CreateScope();
                    var svc = scope.ServiceProvider.GetRequiredService<FacturaPostgresService>();
                    await svc.GuardarAuditCicloWorkerAsync(ciclo);
                }

                LastRunTime = DateTime.Now;
            }

            int intervalSecs = _configuration.GetValue<int>("EmailSettings:IntervalSeconds", 60);
            if (intervalSecs < 5) intervalSecs = 5;
            await Task.Delay(TimeSpan.FromSeconds(intervalSecs), stoppingToken);
        }
    }

    public async Task<int> RunHistoricScanAsync(DateTime start, DateTime end)
    {
        _logger.LogInformation("Iniciando escaneo histórico de correos desde {Start:yyyy-MM-dd} hasta {End:yyyy-MM-dd} (Modo: Forzar Reprocesamiento)", start, end);
        var tempCount = TotalProcessed;
        var query = SearchQuery.DeliveredAfter(start).And(SearchQuery.DeliveredBefore(end.AddDays(1)));
        await ProcessEmailsAsync(CancellationToken.None, query, markAsRead: false, auditCiclo: null, forceReprocess: true);
        _logger.LogInformation("Escaneo histórico finalizado. Se procesaron/actualizaron {Count} correos.", TotalProcessed - tempCount);
        return TotalProcessed - tempCount;
    }

    private async Task ProcessEmailsAsync(CancellationToken stoppingToken, SearchQuery? customQuery = null, bool markAsRead = true, Facturas.Core.Models.AuditRendimientoWorker? auditCiclo = null, bool forceReprocess = false)
    {
        var username = _configuration["EmailSettings:Username"];
        var password = _configuration["EmailSettings:AppPassword"];
        var host = _configuration["EmailSettings:ImapServer"] ?? "imap.gmail.com";
        var port = int.Parse(_configuration["EmailSettings:ImapPort"] ?? "993");

        var basePath = _configuration["FileSettings:AttachmentsPath"] ?? @"C:\SistemaFacturas\Adjuntos";
        var subPath = _configuration["FileSettings:FacturasSubPath"] ?? "facturas";

        if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
        {
            _logger.LogWarning("EmailSettings incompletos en appsettings.json, cancelando ciclo.");
            return;
        }

        using var client = new ImapClient();
        client.ServerCertificateValidationCallback = (s, c, h, e) => true;

        await client.ConnectAsync(host, port, true, stoppingToken);
        await client.AuthenticateAsync(username, password, stoppingToken);

        var inbox = client.Inbox;
        await inbox.OpenAsync(FolderAccess.ReadWrite, stoppingToken);

        var query = customQuery ?? SearchQuery.NotSeen;
        var uids = await inbox.SearchAsync(query, stoppingToken);

        if (uids.Any())
        {
            // Limitar cantidad de correos por ciclo (para pruebas controladas)
            int maxPorCiclo = _configuration.GetValue<int>("EmailSettings:MaxEmailsPerCiclo", 0);
            var uidsAProcesar = maxPorCiclo > 0 ? uids.Take(maxPorCiclo).ToList() : uids.ToList();

            _logger.LogInformation("Se encontraron {Total} correos. Procesando {AProcesar} en este ciclo.", uids.Count, uidsAProcesar.Count);
            if (auditCiclo != null) auditCiclo.CorreosEncontrados = uidsAProcesar.Count;

            using var scope = _serviceProvider.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<PostgresDbContext>();
            var pdfProcessor = scope.ServiceProvider.GetRequiredService<PdfProcessorService>();

            foreach (var uid in uidsAProcesar)
            {
                // Si el usuario detuvo el worker en medio del ciclo, paramos de inmediato
                if (!IsEnabled && customQuery == null)
                {
                    _logger.LogWarning("Worker detenido por el usuario en medio del ciclo. Se procesaron {N} de {Total} correos.", 
                        uidsAProcesar.IndexOf(uid), uidsAProcesar.Count);
                    break;
                }

                var message = await inbox.GetMessageAsync(uid, stoppingToken);
                var idCorreo = message.MessageId ?? uid.ToString();

                // OPTIMIZACIÓN: Evitar reprocesar correos que ya están registrados en Postgres a menos que sea forzado
                var yaExiste = await dbContext.FacturasGlosa
                    .AnyAsync(fg => fg.IdCorreo == idCorreo, stoppingToken);

                if (yaExiste)
                {
                    if (!forceReprocess)
                    {
                        _logger.LogInformation("El correo con MessageId {IdCorreo} ya fue procesado anteriormente. Se omite.", idCorreo);
                        if (markAsRead)
                        {
                            await inbox.AddFlagsAsync(uid, MessageFlags.Seen, true, stoppingToken);
                        }
                        continue;
                    }
                    else
                    {
                        _logger.LogInformation("El correo con MessageId {IdCorreo} ya existe pero se forzó el reprocesamiento. Eliminando registros antiguos de Postgres...", idCorreo);
                        
                        var facturasAEliminar = await dbContext.FacturasGlosa
                            .Where(fg => fg.IdCorreo == idCorreo)
                            .ToListAsync(stoppingToken);

                        foreach (var fac in facturasAEliminar)
                        {
                            var motivos = await dbContext.MotivosGlosa
                                .Where(m => m.CodigoFactura == fac.CodigoFactura)
                                .ToListAsync(stoppingToken);
                            dbContext.MotivosGlosa.RemoveRange(motivos);
                        }

                        dbContext.FacturasGlosa.RemoveRange(facturasAEliminar);
                        await dbContext.SaveChangesAsync(stoppingToken);
                    }
                }

                var senderEmail = message.From.Mailboxes.FirstOrDefault()?.Address;

                if (string.IsNullOrEmpty(senderEmail)) continue;

                var isAuthorized = await dbContext.CorreosGlosas
                    .AnyAsync(c => c.Correo.ToLower() == senderEmail.ToLower() && c.Estado == "Habilitado", stoppingToken);

                if (!isAuthorized)
                {
                    _logger.LogInformation("Remitente no habilitado, se omite sin marcar como leído: {Sender}", senderEmail);
                    if (auditCiclo != null) auditCiclo.CorreosOmitidos++;
                    continue;
                }

                _logger.LogInformation("Procesando correo autorizado del remitente '{Sender}'", senderEmail);

                var pdfAttachments = message.Attachments.OfType<MimePart>()
                    .Where(a => a.ContentType.MimeType.Equals("application/pdf", StringComparison.OrdinalIgnoreCase) ||
                                (a.FileName != null && a.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)))
                    .ToList();

                if (!pdfAttachments.Any())
                {
                    _logger.LogInformation("Correo de '{Sender}' sin adjunto PDF, se omite sin marcar como leído.", senderEmail);
                    if (auditCiclo != null) auditCiclo.CorreosOmitidos++;
                    continue;
                }

                // Fecha REAL de llegada del correo al buzón (no la hora en que el bot lo procesa)
                var fechaCorreo = message.Date.ToLocalTime().DateTime;
                var ano = fechaCorreo.ToString("yyyy");
                var mes = fechaCorreo.ToString("MM");

                var targetDir = Path.Combine(basePath, subPath, ano, mes);
                if (!Directory.Exists(targetDir))
                    Directory.CreateDirectory(targetDir);

                var finalPdfPath = Path.Combine(targetDir, $"{idCorreo}.pdf");
                bool procesadoCorrectamente = false;

                try
                {
                    if (pdfAttachments.Count == 1)
                    {
                        using var ms = new MemoryStream();
                        await pdfAttachments[0].Content.DecodeToAsync(ms, stoppingToken);
                        await File.WriteAllBytesAsync(finalPdfPath, ms.ToArray());
                    }
                    else
                    {
                        var outPdf = new PdfDocument();
                        foreach (var attachment in pdfAttachments)
                        {
                            using var ms = new MemoryStream();
                            await attachment.Content.DecodeToAsync(ms, stoppingToken);
                            var inPdf = PdfReader.Open(ms, PdfDocumentOpenMode.Import);
                            for (int i = 0; i < inPdf.PageCount; i++)
                            {
                                outPdf.AddPage(inPdf.Pages[i]);
                            }
                        }
                        outPdf.Save(finalPdfPath);
                        _logger.LogInformation("Se unieron {Count} PDFs en {Path}", pdfAttachments.Count, finalPdfPath);
                    }

                    await pdfProcessor.ProcessPdfAttachmentAsync(idCorreo, finalPdfPath, senderEmail, fechaCorreo);
                    procesadoCorrectamente = true;
                    TotalProcessed++;
                    if (auditCiclo != null) auditCiclo.CorreosProcesados++;
                }
                catch (Exception ex)
                {
                    if (auditCiclo != null) auditCiclo.CorreosFallidos++;
                    _logger.LogError(ex, "Error procesando el PDF con IdCorreo {IdCorreo}", idCorreo);
                }

                var keepUnread = _configuration.GetValue<bool>("EmailSettings:KeepUnread", false);

                if (!procesadoCorrectamente || keepUnread)
                {
                    // Si falló por OpenAI o el usuario forzó mantenerlo No Leído, quitamos la bandera Seen activamente
                    await inbox.RemoveFlagsAsync(uid, MessageFlags.Seen, true, stoppingToken);
                }
                else if (markAsRead) 
                {
                    await inbox.AddFlagsAsync(uid, MessageFlags.Seen, true, stoppingToken);
                }

                if (client.Capabilities.HasFlag(ImapCapabilities.CondStore))
                {
                    try
                    {
                        if (procesadoCorrectamente)
                        {
                            await inbox.AddLabelsAsync(uid, new[] { "IA/Revisado/Aprobado" }, true, stoppingToken);
                        }
                        else
                        {
                            // Asegurar que quede SIN LEER antes de etiquetar como fallo
                            await inbox.RemoveFlagsAsync(uid, MessageFlags.Seen, true, stoppingToken);
                            await inbox.AddLabelsAsync(uid, new[] { "IA/Revisado/Fallo" }, true, stoppingToken);
                            _logger.LogInformation("Correo {Uid} marcado como No Leído y etiquetado como Fallo.", uid);
                        }
                    }
                    catch (Exception exLabels)
                    {
                        _logger.LogWarning(exLabels, "No se pudieron añadir las etiquetas de Gmail (Rutas IA/Revisado)");
                    }
                }
            }
        }

        await client.DisconnectAsync(true, stoppingToken);
    }
}

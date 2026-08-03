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

namespace ProcesadorCorreos.Services;

public class GmailTriggerService : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IConfiguration _configuration;
    private readonly ILogger<GmailTriggerService> _logger;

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
            try
            {
                await ProcessEmailsAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Excepción durante la iteración del ciclo IMAP");
            }

            // Esperar 60 segundos antes de la siguiente revisión
            await Task.Delay(TimeSpan.FromSeconds(60), stoppingToken);
        }
    }

    private async Task ProcessEmailsAsync(CancellationToken stoppingToken)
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

        var query = SearchQuery.NotSeen;
        var uids = await inbox.SearchAsync(query, stoppingToken);

        if (uids.Any())
        {
            _logger.LogInformation("Se encontraron {Count} correos no leídos.", uids.Count);

            using var scope = _serviceProvider.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<PostgresDbContext>();
            var pdfProcessor = scope.ServiceProvider.GetRequiredService<PdfProcessorService>();

            foreach (var uid in uids)
            {
                var message = await inbox.GetMessageAsync(uid, stoppingToken);
                var idCorreo = message.MessageId ?? uid.ToString();

                // OPTIMIZACIÓN: Evitar reprocesar correos que ya están registrados en Postgres
                var yaExiste = await dbContext.FacturasGlosa
                    .AnyAsync(fg => fg.IdCorreo == idCorreo, stoppingToken);

                if (yaExiste)
                {
                    _logger.LogInformation("El correo con MessageId {IdCorreo} ya fue procesado anteriormente. Se omite.", idCorreo);
                    await inbox.AddFlagsAsync(uid, MessageFlags.Seen, true, stoppingToken);
                    continue;
                }

                var senderEmail = message.From.Mailboxes.FirstOrDefault()?.Address;

                if (string.IsNullOrEmpty(senderEmail)) continue;

                var isAuthorized = await dbContext.CorreosGlosas
                    .AnyAsync(c => c.Correo.ToLower() == senderEmail.ToLower() && c.Estado == "Habilitado", stoppingToken);

                if (!isAuthorized)
                {
                    _logger.LogInformation("Remitente no habilitado en DB: {Sender}", senderEmail);
                    await inbox.AddFlagsAsync(uid, MessageFlags.Seen, true, stoppingToken);
                    continue;
                }

                _logger.LogInformation("Procesando correo autorizado del remitente '{Sender}'", senderEmail);

                var pdfAttachments = message.Attachments.OfType<MimePart>()
                    .Where(a => a.ContentType.MimeType.Equals("application/pdf", StringComparison.OrdinalIgnoreCase) ||
                                (a.FileName != null && a.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)))
                    .ToList();

                if (!pdfAttachments.Any())
                {
                    await inbox.AddFlagsAsync(uid, MessageFlags.Seen, true, stoppingToken);
                    continue; // Nada que procesar
                }

                var timestamp = DateTime.Now;
                var ano = timestamp.ToString("yyyy");
                var mes = timestamp.ToString("MM");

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
                            
                            // Asegurarnos de que el texto binario/stream pueda ser leído repetidamente por PdfSharpCore
                            var inPdf = PdfReader.Open(ms, PdfDocumentOpenMode.Import);
                            for (int i = 0; i < inPdf.PageCount; i++)
                            {
                                outPdf.AddPage(inPdf.Pages[i]);
                            }
                        }
                        outPdf.Save(finalPdfPath);
                        _logger.LogInformation("Se unieron {Count} PDFs en {Path}", pdfAttachments.Count, finalPdfPath);
                    }

                    // Enviar al servicio orquestador! Variables finas equivalentes a n8n
                    await pdfProcessor.ProcessPdfAttachmentAsync(idCorreo, finalPdfPath, senderEmail);
                    procesadoCorrectamente = true;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error procesando el PDF con IdCorreo {IdCorreo}", idCorreo);
                }

                // Cierre y marcado
                await inbox.AddFlagsAsync(uid, MessageFlags.Seen, true, stoppingToken);

                // Aplicar etiqueta GMail
                var labelName = procesadoCorrectamente ? "procesado" : "error";
                if (client.Capabilities.HasFlag(ImapCapabilities.CondStore))
                {
                    try
                    {
                        await inbox.AddLabelsAsync(uid, new[] { labelName }, true, stoppingToken);
                    }
                    catch (Exception exLabels)
                    {
                        _logger.LogWarning(exLabels, "No se pudo añadir el label Gmail '{Label}'", labelName);
                    }
                }
            }
        }

        await client.DisconnectAsync(true, stoppingToken);
    }
}

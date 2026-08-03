using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Facturas.Core.Data;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using PDFtoImage;
using SkiaSharp;

namespace ApiFacturas.Services;

public class PdfProcessorService
{
    private readonly FacturaPostgresService _facturaPostgresService;
    private readonly ILogger<PdfProcessorService> _logger;
    private readonly IConfiguration _configuration;
    private readonly IHttpClientFactory _httpClientFactory;

    // Métricas en memoria para el dashboard
    public static int TotalProcesados { get; private set; }
    public static int TotalFlujoNormal { get; private set; }
    public static int TotalFallback { get; private set; }

    public PdfProcessorService(
        FacturaPostgresService facturaPostgresService,
        ILogger<PdfProcessorService> logger,
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory)
    {
        _facturaPostgresService = facturaPostgresService;
        _logger = logger;
        _configuration = configuration;
        _httpClientFactory = httpClientFactory;
    }

    public async Task ProcessPdfAttachmentAsync(string idCorreo, string fileDic, string correoOrigen, DateTime? fechaCorreo = null)
    {
        var sw = Stopwatch.StartNew();

        // Objeto de auditoría: se llena progresivamente y se guarda al final
        var auditoria = new Facturas.Core.Models.AuditCostoOperacion
        {
            IdCorreo         = idCorreo,
            FechaOperacion   = DateTime.UtcNow,
            ModeloIa         = _configuration["OpenAISettings:Model"] ?? "gpt-4o",
            TamanoPdfKb      = File.Exists(fileDic) ? (int)(new FileInfo(fileDic).Length / 1024) : 0,
            Resultado        = "Fallo" // Se sobreescribe si termina bien
        };

        try
        {
            var apiKey = _configuration["OpenAISettings:ApiKey"];
            var model = _configuration["OpenAISettings:Model"] ?? "gpt-4o";

            if (string.IsNullOrEmpty(apiKey))
            {
                _logger.LogError("OpenAI API Key no esta configurada.");
                return;
            }

            var httpClient = _httpClientFactory.CreateClient();
            httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            // Extender timeout para procesar imágenes con Vision (suele demorar un poco más)
            httpClient.Timeout = TimeSpan.FromMinutes(5);

            TotalProcesados++;

            // 1. EXTRAER TEXTO POR PÁGINAS
            var pageTexts = ExtractPagesFromPdf(fileDic);
            auditoria.PaginasPdf = pageTexts.Count;
            var fullText = string.Join("\n", pageTexts);

            var facturasList = new List<FacturaJsonResult>();

            // 2. RUTEADOR DE FLUJO (TEXTO vs VISIÓN)
            if (IsTextValid(fullText))
            {
                _logger.LogInformation("Texto válido extraído vía PdfPig. Flujo Normal Activado. [{File}]", Path.GetFileName(fileDic));
                TotalFlujoNormal++;
                auditoria.Flujo = "Texto";

                int pagesPerChunk = 8; // Lote óptimo de páginas para evitar superar el TPM de OpenAI y mejorar precisión
                int overlap = 2; // Solape de páginas para mantener contexto entre lotes adyacentes
                int totalPages = pageTexts.Count;

                int i = 0;
                while (i < totalPages)
                {
                    int startPage = i + 1;
                    int endPage = Math.Min(i + pagesPerChunk, totalPages);
                    int takeCount = endPage - startPage + 1;

                    var chunkPages = pageTexts.Skip(i).Take(takeCount).ToList();

                    // Construir el texto del lote envolviendo cada página con etiquetas absolutas de página
                    var sbChunk = new StringBuilder();
                    for (int pIdx = 0; pIdx < chunkPages.Count; pIdx++)
                    {
                        int absPageNum = startPage + pIdx;
                        sbChunk.AppendLine($"--- INICIO PÁGINA {absPageNum} ---");
                        sbChunk.AppendLine(chunkPages[pIdx]);
                        sbChunk.AppendLine($"--- FIN PÁGINA {absPageNum} ---");
                    }
                    var chunkTextRaw = sbChunk.ToString();
                    var optimizedText = CleanAndOptimizeText(chunkTextRaw);

                    _logger.LogInformation("Procesando lote de páginas {Start} a {End} de {Total} para [{File}]", startPage, endPage, totalPages, Path.GetFileName(fileDic));

                    var promptResult = await CallChatCompletionsTextAsync(httpClient, model, optimizedText, auditoria);
                    if (string.IsNullOrEmpty(promptResult))
                    {
                        _logger.LogWarning("OpenAI no devolvió JSON para el lote {Start}-{End}.", startPage, endPage);
                        if (endPage >= totalPages) break;
                        i += Math.Max(1, pagesPerChunk - overlap);
                        continue;
                    }

                    // Limpieza y normalización del JSON del lote
                    var cleanJson = CleanJsonString(promptResult);
                    cleanJson = NormalizarJsonValores(cleanJson);

                    // Parseo del JSON del lote
                    RootOpenAIResult? parsedResult = null;
                    try
                    {
                        parsedResult = JsonSerializer.Deserialize<RootOpenAIResult>(cleanJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error parseando el JSON devuelto por OpenAI para el lote {Start}-{End}. Obtenido: {Json}", startPage, endPage, cleanJson);
                        SystemHealthMonitor.LogAlert("Fallo IA Parsing Lote", $"El JSON devuelto para lote {startPage}-{endPage} no es válido.", Path.GetFileName(fileDic));
                        
                        if (endPage >= totalPages) break;
                        i += Math.Max(1, pagesPerChunk - overlap);
                        continue;
                    }

                    if (parsedResult?.facturas != null && parsedResult.facturas.Any())
                    {
                        // Mapear páginas relativas del lote a páginas absolutas del PDF
                        foreach (var fac in parsedResult.facturas)
                        {
                            fac.hoja_inicio = MapToAbsolutePage(fac.hoja_inicio, startPage, endPage);
                            fac.hoja_fin = MapToAbsolutePage(fac.hoja_fin, startPage, endPage);
                            facturasList.Add(fac);
                        }
                    }

                    if (endPage >= totalPages)
                    {
                        break;
                    }
                    i += Math.Max(1, pagesPerChunk - overlap);
                }

                // Fusionar facturas duplicadas que puedan haber cruzado límites de lotes
                facturasList = MergeFacturas(facturasList);
            }
            else
            {
                _logger.LogInformation("PDF ilegible (Imagen/Escaneo). Fallback Vision Activado. [{File}]", Path.GetFileName(fileDic));
                TotalFallback++;
                auditoria.Flujo = "Vision";
                var promptResult = await ProcessWithFallbackAsync(httpClient, model, fileDic, auditoria);

                if (!string.IsNullOrEmpty(promptResult))
                {
                    var cleanJson = CleanJsonString(promptResult);
                    cleanJson = NormalizarJsonValores(cleanJson);

                    RootOpenAIResult? parsedResult = null;
                    try
                    {
                        parsedResult = JsonSerializer.Deserialize<RootOpenAIResult>(cleanJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error parseando el JSON devuelto por OpenAI en Visión. Obtenido: {Json}", cleanJson);
                        SystemHealthMonitor.LogAlert("Fallo IA Parsing Visión", "El JSON devuelto por OpenAI Visión no es válido.", Path.GetFileName(fileDic));
                        return;
                    }

                    if (parsedResult?.facturas != null)
                    {
                        facturasList.AddRange(parsedResult.facturas);
                    }
                }
            }

            var facturasValidas = facturasList
                .Where(f => !string.IsNullOrEmpty(f.codigo_factura) &&
                            (f.codigo_factura.StartsWith("FEL", StringComparison.OrdinalIgnoreCase) ||
                             f.codigo_factura.StartsWith("FFE", StringComparison.OrdinalIgnoreCase)))
                .ToList();

            if (!facturasValidas.Any())
            {
                _logger.LogInformation("Después del filtrado, no hay facturas válidas (FEL/FFE) en {File}.", Path.GetFileName(fileDic));
                return;
            }

            // GUARDAR EN BASE DE DATOS
            await _facturaPostgresService.InsertarFacturasYGlosasAsync(idCorreo, correoOrigen, fileDic, facturasValidas, fechaCorreo);
            _logger.LogInformation("✅ Procesamiento completado para {IdCorreo}. Insertadas {Count} facturas.", idCorreo, facturasValidas.Count);

            // Registrar primera factura encontrada como referencia del costo
            auditoria.CodigoFactura = facturasValidas.FirstOrDefault()?.codigo_factura;
            auditoria.Resultado = "Exitoso";
        }
        catch (Exception ex)
        {
            auditoria.Resultado = "Fallo";
            auditoria.ErrorDetalle = ex.Message[..Math.Min(ex.Message.Length, 500)];
            _logger.LogError(ex, "❌ Error crítico procesando archivo {FileName} de {IdCorreo}", fileDic, idCorreo);
            SystemHealthMonitor.LogAlert("Error Crítico PDF", ex.Message, Path.GetFileName(fileDic));
            throw;
        }
        finally
        {
            sw.Stop();
            auditoria.TiempoEjecucionMs = (int)sw.Elapsed.TotalMilliseconds;
            SystemHealthMonitor.AddAiProcessingTime(sw.Elapsed.TotalSeconds);
            await _facturaPostgresService.GuardarAuditCostoAsync(auditoria);
        }
    }

    /// <summary>
    /// Validador inteligente de calidad de texto extraído
    /// </summary>
    private bool IsTextValid(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (text.Length < 300) return false;

        var wordsCount = text.Split(new[] { ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries).Length;
        if (wordsCount < 15) return false;

        bool hasNumbers = text.Any(char.IsDigit);
        if (!hasNumbers) return false;

        var lower = text.ToLower();
        if (!lower.Contains("factura") && !lower.Contains("valor") && !lower.Contains("$") && !lower.Contains("cop") && !lower.Contains("total"))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Extrae texto página por página para posibilitar el procesamiento por lotes
    /// </summary>
    private List<string> ExtractPagesFromPdf(string pdfPath)
    {
        var pages = new List<string>();
        try
        {
            using var document = PdfDocument.Open(pdfPath);
            foreach (var page in document.GetPages())
            {
                pages.Add(ContentOrderTextExtractor.GetText(page));
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Fallo en PdfPig extrayendo {File}. Probable encriptación o daño. {Msg}", pdfPath, ex.Message);
        }
        return pages;
    }

    private string CleanJsonString(string promptResult)
    {
        var cleanJson = promptResult.Trim();
        if (cleanJson.StartsWith("```json", StringComparison.OrdinalIgnoreCase))
            cleanJson = cleanJson.Substring(7);
        else if (cleanJson.StartsWith("```"))
            cleanJson = cleanJson.Substring(3);

        if (cleanJson.EndsWith("```"))
            cleanJson = cleanJson.Substring(0, cleanJson.Length - 3);

        return cleanJson.Trim();
    }

    private string NormalizarJsonValores(string cleanJson)
    {
        return System.Text.RegularExpressions.Regex.Replace(
            cleanJson,
            @"""(valor_objetado|total_valor_factura|valor_glosado|valor_pagado)""\s*:\s*""([^""]+)""",
            match =>
            {
                var field   = match.Groups[1].Value;
                var content = match.Groups[2].Value;

                content = content.Replace(",", ".");
                var partes = content.Split('.');
                if (partes.Length > 2)
                {
                    content = string.Concat(partes);
                }
                else if (partes.Length == 2 && partes[1].TrimEnd().Length == 3 
                         && partes[1].All(char.IsDigit))
                {
                    content = partes[0] + partes[1];
                }

                var numeros = System.Text.RegularExpressions.Regex.Matches(content, @"\d+");
                if (!numeros.Any()) return $@"""{field}"": 0";

                long mayor = numeros
                    .Select(m => long.TryParse(m.Value, out long v) ? v : 0L)
                    .Max();

                return $@"""{field}"": {mayor}";
            });
    }

    private int MapToAbsolutePage(int? relativePage, int startPage, int endPage)
    {
        if (relativePage == null) return startPage;
        int p = relativePage.Value;
        if (p >= startPage && p <= endPage)
        {
            return p;
        }
        int maxRelative = endPage - startPage + 1;
        if (p >= 1 && p <= maxRelative)
        {
            return startPage + (p - 1);
        }
        return startPage;
    }

    private List<FacturaJsonResult> MergeFacturas(List<FacturaJsonResult> facturas)
    {
        var merged = new List<FacturaJsonResult>();
        var groups = facturas.GroupBy(f => f.codigo_factura.Trim().ToUpper());

        foreach (var group in groups)
        {
            var first = group.First();
            var mergedFac = new FacturaJsonResult
            {
                codigo_factura = first.codigo_factura,
                total_valor_factura = group.Max(f => f.total_valor_factura),
                hoja_inicio = group.Min(f => f.hoja_inicio),
                hoja_fin = group.Max(f => f.hoja_fin),
                empresa_objecion = group.FirstOrDefault(f => !string.IsNullOrEmpty(f.empresa_objecion))?.empresa_objecion,
                glosas = new List<GlosaJsonResult>()
            };

            foreach (var f in group)
            {
                if (f.glosas != null)
                {
                    mergedFac.glosas.AddRange(f.glosas);
                }
            }

            // Deduplicar glosas procedentes del solape de páginas
            if (mergedFac.glosas.Any())
            {
                mergedFac.glosas = mergedFac.glosas
                    .GroupBy(g => new { 
                        CodigoItem = (g.codigo_item_fac ?? "").Trim().ToLower(), 
                        CodigoDetalle = (g.codigo_detalle_obje ?? "").Trim().ToLower(), 
                        Valor = g.valor_objetado,
                        Motivo = (g.motivo ?? "").Trim().ToLower()
                    })
                    .Select(g => g.First())
                    .ToList();
            }

            var itemsSum = mergedFac.glosas.Sum(g => g.valor_objetado);
            var maxGlosado = group.Max(f => f.valor_glosado);
            mergedFac.valor_glosado = Math.Max(itemsSum, maxGlosado);

            merged.Add(mergedFac);
        }

        return merged;
    }

    /// <summary>
    /// Flujo Normal (Texto)
    /// </summary>
    private async Task<string?> CallChatCompletionsTextAsync(HttpClient httpClient, string model, string pdfText, Facturas.Core.Models.AuditCostoOperacion auditoria)
    {
        _logger.LogInformation("Solicitando Chat/Completions (Texto)");

        var payload = new
        {
            model = model,
            messages = new[]
            {
                new { role = "system", content = GetSystemPrompt() },
                new { role = "user", content = $"Texto extraido del PDF:\n\n{pdfText}" }
            },
            temperature = 0.0,
            response_format = new { type = "json_object" }
        };

        return await ExecuteOpenAICall(httpClient, payload, auditoria);
    }

    /// <summary>
    /// Flujo Fallback (Convertir a Imágenes y llamar a Vision API)
    /// </summary>
    private async Task<string?> ProcessWithFallbackAsync(HttpClient httpClient, string model, string pdfPath, Facturas.Core.Models.AuditCostoOperacion auditoria)
    {
        _logger.LogInformation("Iniciando rasterización de PDF a imágenes...");
        
        var imagesBytes = new List<byte[]>();

        try
        {
            var pdfBytes = await File.ReadAllBytesAsync(pdfPath);
            var skImages = Conversion.ToImages(pdfBytes); 
            
            int pageMax = Math.Min(skImages.Count(), 20); // Limite estricto para evitar payloads gigantes
            var skImagesList = skImages.Take(pageMax).ToList();

            foreach (var skiaImage in skImagesList)
            {
                using var skData = skiaImage.Encode(SKEncodedImageFormat.Jpeg, 80);
                imagesBytes.Add(skData.ToArray());
                skiaImage.Dispose();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error rasterizando el PDF a imagen.");
            throw;
        }

        var contentArray = new List<object>
        {
            new { type = "text", text = "Por favor extrae la información requerida leyendo esta(s) imagen(es) de factura/glosa médica." }
        };

        foreach (var imgBase64 in imagesBytes.Select(Convert.ToBase64String))
        {
            contentArray.Add(new
            {
                type = "image_url",
                image_url = new { url = $"data:image/jpeg;base64,{imgBase64}", detail = "high" }
            });
        }

        _logger.LogInformation("Enviando {Count} imágenes a OpenAI Vision API...", imagesBytes.Count);

        var payload = new
        {
            model = model,
            messages = new object[]
            {
                new { role = "system", content = GetSystemPrompt() },
                new { role = "user", content = contentArray }
            },
            temperature = 0.0,
            response_format = new { type = "json_object" },
            max_tokens = 4096
        };

        return await ExecuteOpenAICall(httpClient, payload, auditoria);
    }

    private async Task<string?> ExecuteOpenAICall(HttpClient httpClient, object payload, Facturas.Core.Models.AuditCostoOperacion auditoria)
    {
        var jsonPayload = JsonSerializer.Serialize(payload);
        int maxRetries = 5;
        int delayMs = 3000;

        for (int i = 0; i < maxRetries; i++)
        {
            using var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
            var response = await httpClient.PostAsync("https://api.openai.com/v1/chat/completions", content);

            if (response.IsSuccessStatusCode)
            {
                var responseString = await response.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(responseString);
                
                try
                {
                    var usage = doc.RootElement.GetProperty("usage");
                    int inputTokens  = usage.GetProperty("prompt_tokens").GetInt32();
                    int outputTokens = usage.GetProperty("completion_tokens").GetInt32();
                    SystemHealthMonitor.AddTokenUsage(inputTokens, outputTokens);

                    auditoria.TokensEntrada += inputTokens;
                    auditoria.TokensSalida  += outputTokens;
                    auditoria.TokensTotal   += inputTokens + outputTokens;
                    
                    await _facturaPostgresService.SincronizarMetricasTokensAsync(
                        SystemHealthMonitor.TotalInputTokens, 
                        SystemHealthMonitor.TotalOutputTokens);

                    _logger.LogInformation("Tokens: {Input} entrada + {Output} salida = {Total} | Costo total acumulado: ${Cost:F4} USD",
                        inputTokens, outputTokens, inputTokens + outputTokens, SystemHealthMonitor.CostoTotalUSD);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning("No se pudo leer campo 'usage' de OpenAI: {Msg}", ex.Message);
                }

                return doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
            }

            var err = await response.Content.ReadAsStringAsync();
            bool isRateLimit = response.StatusCode == System.Net.HttpStatusCode.TooManyRequests || err.Contains("rate_limit_exceeded");

            if (isRateLimit && i < maxRetries - 1)
            {
                int waitMs = delayMs * (int)Math.Pow(2, i);
                var match = System.Text.RegularExpressions.Regex.Match(err, @"try again in\s+([\d\.]+)(ms|s)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (match.Success)
                {
                    if (double.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double val))
                    {
                        var unit = match.Groups[2].Value.ToLower();
                        waitMs = (int)(unit == "s" ? val * 1000 : val);
                        waitMs += 1500; // Agregar buffer de 1.5 segundos
                    }
                }
                _logger.LogWarning("Límite de tasa de OpenAI alcanzado (429). Reintentando en {Wait} ms (Intento {Intento} de {Max}). Detalle: {Err}", waitMs, i + 1, maxRetries, err);
                await Task.Delay(waitMs);
            }
            else
            {
                throw new Exception($"Error de OpenAI: {response.StatusCode} - {err}");
            }
        }

        throw new Exception("Límite de reintentos excedido para la API de OpenAI.");
    }

    private string CleanAndOptimizeText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;

        var lines = text.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
        var cleanLines = new List<string>();

        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;
            
            if (trimmed.Length > 5 && trimmed.All(c => c == '-' || c == '=' || c == '_' || c == '*' || c == '.'))
                continue;

            trimmed = System.Text.RegularExpressions.Regex.Replace(trimmed, @"\s+", " ");
            cleanLines.Add(trimmed);
        }

        var result = string.Join("\n", cleanLines);
        return result;
    }

    private string GetSystemPrompt()
    {
        return @"Actúa como un auditor médico experto en liquidación SOAT Colombia.

OBJETIVO:
Extraer facturas cuyo número inicie con FEL o FFE y generar JSON estructurado.

REGLAS CRÍTICAS:
1. Extraer TODAS las facturas (limpias o glosadas). Si la factura NO tiene glosas ni devoluciones (Factura Radicada/Pagada al 100%), devuélvela con el campo 'glosas' vacío [] y el 'valor_glosado' en 0.
2. Si existen Glosas o Devoluciones, el valor_glosado será:
   - Cualquier 'Valor Objetado', 'Valor Glosado', 'Valor de Objeción', 'Valor Glosa', 'Vlr. Objetado', 'Vlr. Glosa', 'Valor a Glosar' > 0.
   - O la diferencia cuando 'Valor Reclamado' (o 'Valor Facturado') sea mayor que 'Valor Aceptado' (o 'Valor Liquidado').
   - O la suma de valores_objetados de los ítems glosados/objetados > 0.
   - O existen devoluciones con valores numéricos > 0.
3. Unificar facturas repetidas y sumar glosas.
4. NO usar totales generales del archivo ni resúmenes globales.
5. El documento contiene marcadores de página absolutos (ej: '--- INICIO PÁGINA X ---' y '--- FIN PÁGINA X ---'). Debes identificar en qué páginas se encuentra cada factura y sus glosas para mapear correctamente 'hoja_inicio' y 'hoja_fin' con el número de página absoluto real.

REGLAS ESPECIALES DEVOLUCIONES Y GLOSAS:
- Detectar palabras clave: 'DEVOLUCIÓN', 'DEVUELTO', 'RECHAZADO', 'NO RECONOCIDO', 'DEVOLUCION DE CUENTA', 'GLOSA', 'OBJETADO', 'DIFERENCIA'.
- Tratar valores asociados como valor_objetado vigente.
- Generar objecion aunque no exista 'Valor Objetado Actual'.
- Clasificar tipo_objecion de estos casos como 'Devoluciones' o 'Glosas' según corresponda.

DETECCIÓN DE FACTURA:
- Una factura inicia cuando aparece el código FEL o FFE (ej: FEL-12345, FFE009123). Puede estar antecedido de términos como 'Factura', 'Reclamación', 'Siniestro', 'Número de reclamación', 'Documento'.
- La factura termina cuando aparece 'Total', 'Valor de Reclamación', 'Valor total cobrado', 'Valor Liquidado' o el inicio de otra factura.
- Las facturas pueden ocupar múltiples páginas; continuar extrayendo hasta detectar explícitamente la fila TOTAL o fin de tabla.
- Si la tabla continúa en otra página sin encabezado, asumir continuidad.

EXTRACCIÓN DE VALORES:
- total_valor_factura:
  - 'Valor de Reclamación'
  - 'Valor total'
  - 'Valor total cobrado'
  - 'Valor Facturado'
  - 'VTC'
  - o suma de ítems facturados si no existe total.
- valor_pagado:
  - 'Valor Pagado' / 'Valor Liquidado' / 'Valor Aceptado' / 'Valor Reconocido' / 'Valor a pagar'
  - Si no existe explícitamente, usar el mismo valor de total_valor_factura (factura limpia).
- valor_glosado:
  - Prioridad 1: 'Valor Objetado Actual' / 'Valor Objetado' / 'Valor Glosado' / 'Valor Glosa'
  - Prioridad 2: la diferencia (total_valor_factura menos valor_pagado) cuando total_valor_factura > valor_pagado.
  - Prioridad 3: suma columna 'Valor objetado actual' / 'Valor Glosa'
  - Prioridad 4: 'Objeción total'
  - Prioridad 5: valores asociados a devoluciones.

VALIDACIÓN CRUZADA CRÍTICA:
- SIEMPRE verificar: si total_valor_factura > valor_pagado, el valor_glosado NO puede ser 0.
- En ese caso: valor_glosado = total_valor_factura - valor_pagado.
- Una factura solo puede tener valor_glosado = 0 si valor_pagado == total_valor_factura.
- Si 'Valor Objetado Actual' existe y >0, usarlo como valor_glosado definitivo.
- Ignorar 'Valor Objetado Inicial', 'Anterior', 'Histórico' si hay un valor objetado actual/final diferente.

PAGINACIÓN:
- hoja_inicio: Número de página absoluto (entero) extraído estrictamente del marcador '--- INICIO PÁGINA X ---' donde comienza la factura.
- hoja_fin: Número de página absoluto (entero) extraído del marcador donde termina la factura o se muestra su resumen final/total de objeción.

EMPRESA OBJECIÓN:
- Detectar aseguradora del encabezado o pie.
- Normalizar a: PREVISORA, SURA, SEGUROS MUNDIAL, AXA, BOLIVAR, POSITIVA.

GLOSAS (Solo si las hay, sino dejar array vacío):
Para cada ítem objetado o devuelto:
- tipo_objecion: Tarifas, Soporte, Autorizacion, Cobertura, Pertinencia, Devoluciones, Respuestas a glosas o devoluciones, Codificacion, Duplicidad, Temporalidad.
- codigo_item_fac: código del procedimiento o insumo.
- codigo_detalle_obje: código de glosa o detalle específico (9991, 9971, 7348, 6.08 u otro).
- valor_objetado: valor objetado o devuelto de este ítem.
- motivo: descripción o glosa completa de la observación de este ítem.

FECHAS:
- Formato YYYY-MM-DD.
- Si no existe fecha específica de factura, usar fecha general del documento.

ESTRUCTURA JSON EXACTA REQUERIDA (NO AGREGUES TEXTO ADICIONAL):
{
  ""facturas"": [
    {
      ""codigo_factura"": ""FEL12345"",
      ""fecha_registro"": ""2026-04-25"",
      ""prefijo_factura"": ""FEL"",
      ""valor_glosado"": 283551,
      ""total_valor_factura"": 1834299,
      ""valor_pagado"": 1550748,
      ""hoja_inicio"": 1,
      ""hoja_fin"": 1,
      ""empresa_objecion"": ""SURA"",
      ""glosas"": [
        {
          ""tipo_objecion"": ""GL"",
          ""codigo_item_fac"": ""001"",
          ""codigo_detalle_obje"": ""9991"",
          ""valor_objetado"": 500.0,
          ""motivo"": ""Motivo exacto extraído""
        }
      ]
    }
  ]
}

Si un campo numérico no existe usar 0. Si un campo de texto no existe usar null. NO inventar valores.";
    }
}

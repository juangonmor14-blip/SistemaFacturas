using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace ApiFacturas.Services;

public class SystemAlert
{
    public DateTime Fecha { get; set; }
    public string Nivel { get; set; } = "Error"; // Info, Error, Warning
    public string ArchivoCorreo { get; set; } = "";
    public string Mensaje { get; set; } = "";
}

public static class SystemHealthMonitor
{
    public static DateTime StartTime { get; } = DateTime.Now;
    
    // Almacena solo las ultimas 30 alertas para no desbordar RAM
    private static readonly ConcurrentQueue<SystemAlert> _alertQueue = new();
    
    // Metricas AI - Tiempo
    public static double TotalAiProcessingSeconds { get; private set; } = 0;
    public static int AiProcessingCount { get; private set; } = 0;

    // Metricas de Tokens OpenAI (en tiempo real, acumulados en sesion)
    private static long _totalInputTokens = 0;
    private static long _totalOutputTokens = 0;
    private static decimal _saldoInicialUSD = 0;

    // Precios GPT-4 Turbo (USD por 1K tokens)
    private const decimal PrecioInputPorMilTokens  = 0.01m;
    private const decimal PrecioOutputPorMilTokens = 0.03m;

    // Propiedades publicas de solo lectura
    public static long TotalInputTokens  => _totalInputTokens;
    public static long TotalOutputTokens => _totalOutputTokens;
    public static long TotalTokens       => _totalInputTokens + _totalOutputTokens;

    public static decimal CostoInputUSD  => (_totalInputTokens  / 1000m) * PrecioInputPorMilTokens;
    public static decimal CostoOutputUSD => (_totalOutputTokens / 1000m) * PrecioOutputPorMilTokens;
    public static decimal CostoTotalUSD  => CostoInputUSD + CostoOutputUSD;

    public static decimal SaldoInicialUSD  => _saldoInicialUSD;
    public static decimal SaldoRestanteUSD => Math.Max(0, _saldoInicialUSD - CostoTotalUSD);
    public static double  PorcentajeUsado  => _saldoInicialUSD <= 0 ? 0
        : (double)(CostoTotalUSD / _saldoInicialUSD * 100);

    /// <summary>
    /// Llamar al iniciar la app con el saldo configurado en appsettings.json
    /// </summary>
    public static void SetSaldoInicial(decimal saldo)
    {
        _saldoInicialUSD = saldo;
    }

    /// <summary>
    /// Establece los valores acumulados históricos (al arrancar la app)
    /// </summary>
    public static void SetInitialTokens(long input, long output)
    {
        _totalInputTokens = input;
        _totalOutputTokens = output;
    }

    /// <summary>
    /// Registra el uso de tokens de una llamada a OpenAI (thread-safe)
    /// </summary>
    public static void AddTokenUsage(int inputTokens, int outputTokens)
    {
        System.Threading.Interlocked.Add(ref _totalInputTokens, inputTokens);
        System.Threading.Interlocked.Add(ref _totalOutputTokens, outputTokens);
    }

    public static void LogAlert(string nivel, string mensaje, string archivoCorreo = "")
    {
        var alert = new SystemAlert
        {
            Fecha = DateTime.Now,
            Nivel = nivel,
            Mensaje = mensaje,
            ArchivoCorreo = archivoCorreo
        };

        _alertQueue.Enqueue(alert);
        
        while (_alertQueue.Count > 30)
            _alertQueue.TryDequeue(out _);
    }

    public static void AddAiProcessingTime(double seconds)
    {
        TotalAiProcessingSeconds += seconds;
        AiProcessingCount++;
    }

    public static double AverageAiProcessingSeconds => AiProcessingCount == 0 ? 0 : TotalAiProcessingSeconds / AiProcessingCount;

    public static List<SystemAlert> GetRecentAlerts()
    {
        return _alertQueue.OrderByDescending(x => x.Fecha).ToList();
    }
}

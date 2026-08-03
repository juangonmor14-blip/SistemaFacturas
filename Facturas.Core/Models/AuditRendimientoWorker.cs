using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Facturas.Core.Models;

/// <summary>
/// Registra métricas de cada ciclo completo del worker de correos (IMAP loop).
/// Permite monitorear rendimiento y costo agregado por ciclo.
/// </summary>
[Table("audit_rendimiento_worker")]
public class AuditRendimientoWorker
{
    [Key]
    [Column("id")]
    public int Id { get; set; }

    [Column("fecha_inicio")]
    public DateTime FechaInicio { get; set; }

    [Column("fecha_fin")]
    public DateTime? FechaFin { get; set; }

    [Column("duracion_total_ms")]
    public int DuracionTotalMs { get; set; }

    [Column("correos_encontrados")]
    public int CorreosEncontrados { get; set; }

    [Column("correos_procesados")]
    public int CorreosProcesados { get; set; }

    [Column("correos_fallidos")]
    public int CorreosFallidos { get; set; }

    [Column("correos_omitidos")]
    public int CorreosOmitidos { get; set; }

    [Column("tokens_ciclo")]
    public int TokensCiclo { get; set; }

    [Column("costo_ciclo_usd", TypeName = "decimal(10,6)")]
    public decimal CostoCicloUsd { get; set; }

    [Column("memoria_mb_inicio", TypeName = "decimal(8,2)")]
    public decimal MemoriaMbInicio { get; set; }

    [Column("memoria_mb_fin", TypeName = "decimal(8,2)")]
    public decimal MemoriaMbFin { get; set; }
}

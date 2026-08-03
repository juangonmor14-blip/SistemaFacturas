using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Facturas.Core.Models;

/// <summary>
/// Registra el costo y métricas de cada llamada a OpenAI por PDF procesado.
/// Permite auditoría financiera de consumo de IA por factura.
/// </summary>
[Table("audit_costos_operacion")]
public class AuditCostoOperacion
{
    [Key]
    [Column("id")]
    public int Id { get; set; }

    [Column("id_correo")]
    public string? IdCorreo { get; set; }

    [Column("codigo_factura")]
    public string? CodigoFactura { get; set; }

    [Column("fecha_operacion")]
    public DateTime FechaOperacion { get; set; } = DateTime.UtcNow;

    [Column("tokens_entrada")]
    public int TokensEntrada { get; set; }

    [Column("tokens_salida")]
    public int TokensSalida { get; set; }

    [Column("tokens_total")]
    public int TokensTotal { get; set; }

    [Column("costo_usd", TypeName = "decimal(10,6)")]
    public decimal CostoUsd { get; set; }

    [Column("modelo_ia")]
    [MaxLength(50)]
    public string ModeloIa { get; set; } = "gpt-4o";

    [Column("tiempo_ejecucion_ms")]
    public int TiempoEjecucionMs { get; set; }

    [Column("tamano_pdf_kb")]
    public int TamanoPdfKb { get; set; }

    [Column("paginas_pdf")]
    public int PaginasPdf { get; set; }

    [Column("flujo")]
    [MaxLength(20)]
    public string Flujo { get; set; } = "Texto"; // "Texto" o "Vision"

    [Column("resultado")]
    [MaxLength(20)]
    public string Resultado { get; set; } = "Exitoso"; // "Exitoso", "Fallo", "SinFacturas"

    [Column("error_detalle")]
    public string? ErrorDetalle { get; set; }
}

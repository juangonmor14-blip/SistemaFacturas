using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Facturas.Core.Models;

[Table("facturas_glosa")]
public class FacturaGlosa
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    [Column("id")]
    public int Id { get; set; }

    [Column("codigo_factura")]
    [StringLength(50)]
    public string CodigoFactura { get; set; } = null!;

    [Column("prefijo_factura")]
    [StringLength(10)]
    public string PrefijoFactura { get; set; } = null!;

    [Column("valor_total_glosado")]
    public decimal ValorTotalGlosado { get; set; }

    [Column("total_valor_factura")]
    public decimal TotalValorFactura { get; set; }

    [Column("hoja_inicio")]
    public int? HojaInicio { get; set; }

    [Column("hoja_fin")]
    public int? HojaFin { get; set; }

    [Column("empresa_objecion")]
    [StringLength(100)]
    public string? EmpresaObjecion { get; set; }

    [Column("correo_origen")]
    [StringLength(150)]
    public string? CorreoOrigen { get; set; }

    [Column("ruta_pdf")]
    [StringLength(500)]
    public string? RutaPdf { get; set; }

    [Column("id_correo")]
    [StringLength(200)]
    public string? IdCorreo { get; set; }

    [Column("fecha_creacion")]
    public DateTime FechaCreacion { get; set; } = DateTime.UtcNow;

    [Column("estado_auditoria")]
    [StringLength(50)]
    public string EstadoAuditoria { get; set; } = "Pendiente";
}

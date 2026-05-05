using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Facturas.Core.Models;

[Table("motivos_glosa")]
public class MotivoGlosa
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    [Column("id")]
    public int Id { get; set; }

    [Column("codigo_factura")]
    [StringLength(50)]
    public string CodigoFactura { get; set; } = null!;

    [Column("tipo_objecion")]
    [StringLength(50)]
    public string TipoObjecion { get; set; } = null!;

    [Column("valor_objetado")]
    public decimal ValorObjetado { get; set; }

    [Column("motivo")]
    [StringLength(500)]
    public string? Motivo { get; set; }

    [Column("motivos")]
    public string? Motivos { get; set; } // Opcionalmente JSON o text largo

    [Column("codigo_item_fac")]
    [StringLength(100)]
    public string? CodigoItemFac { get; set; }

    [Column("codigo_detalle_obje")]
    [StringLength(100)]
    public string? CodigoDetalleObje { get; set; }

    [Column("fecha_creacion")]
    public DateTime FechaCreacion { get; set; } = DateTime.UtcNow;
}

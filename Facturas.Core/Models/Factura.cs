using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Facturas.Core.Models;

[Table("T_Factura_EF")]
public class T_Factura_EF
{
    [Key]
    [Column("Id", TypeName = "numeric")]
    public int Id { get; set; }

    [Column("Factura")]
    [StringLength(15)]
    public string? NumeroFactura { get; set; }

    [Column("IdSucursal")]
    public int? IdSucursal { get; set; }

    [Column("IdApb", TypeName = "numeric")]
    public int IdApb { get; set; }

    [Column("No_Admision", TypeName = "numeric")]
    public int No_Admision { get; set; }

    [Column("ValorFactura", TypeName = "numeric")]
    public decimal? ValorFactura { get; set; }

    [Column("IdEstado", TypeName = "numeric")]
    public int IdEstado { get; set; }

    [Column("FechaFac")]
    public DateTime? FechaFac { get; set; }
}

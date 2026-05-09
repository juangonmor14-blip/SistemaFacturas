using Facturas.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Facturas.Core.Data;

public class SqlServerDbContext : DbContext
{
    public SqlServerDbContext(DbContextOptions<SqlServerDbContext> options) : base(options)
    {
    }

    public DbSet<T_Factura_EF> Facturas { get; set; } = null!;
    public DbSet<T_Objeciones_EF> Objeciones { get; set; } = null!;
    public DbSet<T_Objeciones_Detalle_EF> ObjecionesDetalle { get; set; } = null!;
    public DbSet<T_Funcionario> Funcionarios { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        
        // No additional configuration needed as we are using Data Annotations
    }
}

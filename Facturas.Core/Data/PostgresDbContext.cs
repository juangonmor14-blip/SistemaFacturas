using Facturas.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Facturas.Core.Data;

public class PostgresDbContext : DbContext
{
    public PostgresDbContext(DbContextOptions<PostgresDbContext> options) : base(options)
    {
    }

    public DbSet<CorreoGlosa> CorreosGlosas { get; set; } = null!;
    public DbSet<FacturaGlosa> FacturasGlosa { get; set; } = null!;
    public DbSet<MotivoGlosa> MotivosGlosa { get; set; } = null!;
    public DbSet<SistemaMetrica> SistemaMetricas { get; set; } = null!;
    public DbSet<AuditCostoOperacion> AuditCostos { get; set; } = null!;
    public DbSet<AuditRendimientoWorker> AuditRendimientoWorker { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<CorreoGlosa>()
            .HasIndex(c => c.Correo)
            .IsUnique();
    }
}

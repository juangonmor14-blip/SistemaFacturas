using System;
using System.IO;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using Facturas.Core.Data;
using Microsoft.Extensions.Configuration;

namespace ApiFacturasTest
{
    class ProgramTest
    {
        static void MainTest(string[] args)
        {
            var config = new ConfigurationBuilder()
                .SetBasePath(Directory.GetCurrentDirectory())
                .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
                .Build();

            var optionsBuilder = new DbContextOptionsBuilder<PostgresDbContext>();
            optionsBuilder.UseNpgsql(config.GetConnectionString("DefaultConnection"));

            using var pg = new PostgresDbContext(optionsBuilder.Options);

            // Obtener las facturas pendientes con glosa de $0 (que son las confirmadas limpias)
            var limpias = pg.FacturasGlosa
                .Where(f => f.EstadoAuditoria == "Pendiente" && f.ValorTotalGlosado == 0)
                .OrderByDescending(f => f.FechaCreacion)
                .Select(f => new { f.CodigoFactura, f.FechaCreacion })
                .ToList();

            Console.WriteLine($"TOTAL_LIMPIAS: {limpias.Count}");
            foreach (var f in limpias)
            {
                Console.WriteLine($"{f.CodigoFactura}\t{f.FechaCreacion:yyyy-MM-dd HH:mm}");
            }
        }
    }
}

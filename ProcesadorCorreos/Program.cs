using Facturas.Core.Data;
using Facturas.Core.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ProcesadorCorreos.Services;
using Serilog;

namespace ProcesadorCorreos;

public class Program
{
    public static void Main(string[] args)
    {
        Log.Logger = new LoggerConfiguration()
            .WriteTo.Console()
            .WriteTo.File("Logs/procesador-.txt", rollingInterval: RollingInterval.Day)
            .CreateLogger();

        try
        {
            Log.Information("Iniciando Procesador de Correos...");
            CreateHostBuilder(args).Build().Run();
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }

    public static IHostBuilder CreateHostBuilder(string[] args) =>
        Host.CreateDefaultBuilder(args)
            .UseSerilog()
            .ConfigureServices((hostContext, services) =>
            {
                services.AddDbContext<PostgresDbContext>(options =>
                    options.UseNpgsql(hostContext.Configuration.GetConnectionString("DefaultConnection")));
                    
                services.AddDbContext<SqlServerDbContext>(options =>
                    options.UseSqlServer(hostContext.Configuration.GetConnectionString("SqlServerConnection")));

                services.AddHttpClient();
                
                services.AddScoped<IPdfParser, PdfParserService>();
                services.AddScoped<FacturaService>();
                services.AddScoped<FacturaPostgresService>();
                services.AddScoped<PdfProcessorService>();

                services.AddHostedService<GmailTriggerService>();
            });
}

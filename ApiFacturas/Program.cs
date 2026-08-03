using ApiFacturas.Services;
using Facturas.Core.Data;
using Microsoft.EntityFrameworkCore;
using Serilog;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace ApiFacturas;

public class Program
{
    public static void Main(string[] args)
    {
        Log.Logger = new LoggerConfiguration()
            .WriteTo.Console()
            .WriteTo.File("Logs/sistema-.txt", rollingInterval: RollingInterval.Day)
            .CreateLogger();

        try
        {
            Log.Information("═══════════════════════════════════════════");
            Log.Information("   Sistema JARB — Iniciando...");
            Log.Information("═══════════════════════════════════════════");

            var builder = WebApplication.CreateBuilder(args);

            builder.Host.UseSerilog();

            // ── CONTROLLERS ──
            builder.Services.AddControllers().AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
            });

            builder.Services.AddEndpointsApiExplorer();
            builder.Services.AddSwaggerGen();

            // ── AUTHENTICATION ──
            builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
                .AddCookie(options =>
                {
                    options.Events.OnRedirectToLogin = context =>
                    {
                        context.Response.StatusCode = 401; // Return 401 instead of redirecting
                        return Task.CompletedTask;
                    };
                });

            // ── DATABASE CONTEXTS ──
            builder.Services.AddDbContext<PostgresDbContext>(options =>
                options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

            builder.Services.AddDbContext<SqlServerDbContext>(options =>
                options.UseSqlServer(builder.Configuration.GetConnectionString("SqlServerConnection"),
                    sqlOpts => sqlOpts.UseCompatibilityLevel(110)));

            // ── WORKER SERVICES ──
            builder.Services.AddHttpClient();
            builder.Services.AddScoped<FacturaPostgresService>();
            builder.Services.AddScoped<PdfProcessorService>();

            // Registrar el Worker de correos como Singleton y HostedService
            builder.Services.AddSingleton<GmailTriggerService>();
            builder.Services.AddHostedService(p => p.GetRequiredService<GmailTriggerService>());

            var app = builder.Build();

            // ── SWAGGER ──
            app.UseSwagger();
            app.UseSwaggerUI();

            // ── CORS ──
            app.UseCors(policy => policy.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader());

            // ── STATIC FILES (AppFront) ──
            app.UseDefaultFiles(); // Sirve index.html por defecto
            app.UseStaticFiles();  // Sirve desde wwwroot/

            var adjuntosPath = builder.Configuration["FileSettings:AttachmentsPath"] ?? @"C:\SistemaFacturas\Adjuntos";
            if (!Directory.Exists(adjuntosPath)) Directory.CreateDirectory(adjuntosPath);

            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(adjuntosPath),
                RequestPath = "/archivos_pdf",
                ServeUnknownFileTypes = true
            });

            app.UseAuthentication();
            app.UseAuthorization();
            app.MapControllers();

            // Detectar si corremos bajo IIS (la URL la controla el servidor web externo)
            var bajóIIS = app.Environment.IsProduction() &&
                          !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASPNETCORE_IIS_HTTPAUTH"));

            var url = bajóIIS ? null : "http://localhost:5117";

            Log.Information("API + Worker escuchando en {Url}", url ?? "(gestionado por IIS)");
            Log.Information("Dashboard disponible en {Url}", url ?? "(gestionado por IIS)");

            // Abrir el navegador solo en desarrollo, no en el servidor
            if (url != null && app.Environment.IsDevelopment())
            {
                try
                {
                    if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                }
                catch { /* No es crítico */ }
            }

            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<PostgresDbContext>();
                try {
                    db.Database.ExecuteSqlRaw("ALTER TABLE facturas_glosa ADD COLUMN IF NOT EXISTS estado_auditoria character varying(50) DEFAULT 'Pendiente';");
                    db.Database.ExecuteSqlRaw("CREATE TABLE IF NOT EXISTS sistema_metricas (clave varchar(100) primary key, valor bigint, ultima_actualizacion timestamp);");

                    // Tablas de auditoría del módulo Admin
                    db.Database.ExecuteSqlRaw(@"
                        CREATE TABLE IF NOT EXISTS audit_costos_operacion (
                            id                  SERIAL PRIMARY KEY,
                            id_correo           VARCHAR(255),
                            codigo_factura      VARCHAR(50),
                            fecha_operacion     TIMESTAMPTZ NOT NULL DEFAULT NOW(),
                            tokens_entrada      INTEGER NOT NULL DEFAULT 0,
                            tokens_salida       INTEGER NOT NULL DEFAULT 0,
                            tokens_total        INTEGER NOT NULL DEFAULT 0,
                            costo_usd           DECIMAL(10,6) NOT NULL DEFAULT 0,
                            modelo_ia           VARCHAR(50) NOT NULL DEFAULT 'gpt-4o',
                            tiempo_ejecucion_ms INTEGER NOT NULL DEFAULT 0,
                            tamano_pdf_kb       INTEGER NOT NULL DEFAULT 0,
                            paginas_pdf         INTEGER NOT NULL DEFAULT 0,
                            flujo               VARCHAR(20) NOT NULL DEFAULT 'Texto',
                            resultado           VARCHAR(20) NOT NULL DEFAULT 'Exitoso',
                            error_detalle       TEXT
                        );
                        CREATE INDEX IF NOT EXISTS idx_audit_costos_fecha ON audit_costos_operacion (fecha_operacion DESC);
                        CREATE INDEX IF NOT EXISTS idx_audit_costos_resultado ON audit_costos_operacion (resultado);
                    ");

                    db.Database.ExecuteSqlRaw(@"
                        CREATE TABLE IF NOT EXISTS audit_rendimiento_worker (
                            id                  SERIAL PRIMARY KEY,
                            fecha_inicio        TIMESTAMPTZ NOT NULL,
                            fecha_fin           TIMESTAMPTZ,
                            duracion_total_ms   INTEGER NOT NULL DEFAULT 0,
                            correos_encontrados INTEGER NOT NULL DEFAULT 0,
                            correos_procesados  INTEGER NOT NULL DEFAULT 0,
                            correos_fallidos    INTEGER NOT NULL DEFAULT 0,
                            correos_omitidos    INTEGER NOT NULL DEFAULT 0,
                            tokens_ciclo        INTEGER NOT NULL DEFAULT 0,
                            costo_ciclo_usd     DECIMAL(10,6) NOT NULL DEFAULT 0,
                            memoria_mb_inicio   DECIMAL(8,2) NOT NULL DEFAULT 0,
                            memoria_mb_fin      DECIMAL(8,2) NOT NULL DEFAULT 0
                        );
                        CREATE INDEX IF NOT EXISTS idx_audit_worker_fecha ON audit_rendimiento_worker (fecha_inicio DESC);
                    ");

                    var inputTokens = db.SistemaMetricas.FirstOrDefault(m => m.Clave == "TotalInputTokens")?.Valor ?? 0;
                    var outputTokens = db.SistemaMetricas.FirstOrDefault(m => m.Clave == "TotalOutputTokens")?.Valor ?? 0;
                    SystemHealthMonitor.SetInitialTokens(inputTokens, outputTokens);

                    Log.Information("✅ Auto-migración completada. Tablas de auditoría listas.");
                } catch (Exception exMig) {
                    Log.Warning("Auto-migración con advertencias: {Msg}", exMig.Message);
                }
            }

            // Inicializar el saldo de OpenAI desde configuracion
            var saldoInicial = app.Configuration.GetValue<decimal>("OpenAISettings:SaldoInicialUSD", 0);
            SystemHealthMonitor.SetSaldoInicial(saldoInicial);
            Log.Information("Saldo inicial OpenAI configurado: ${Saldo} USD", saldoInicial);

            // Si url es null (IIS), app.Run() sin parámetro deja que IIS controle la URL
            if (url != null)
                app.Run(url);
            else
                app.Run();
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "El sistema falló de manera inesperada");
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }
}

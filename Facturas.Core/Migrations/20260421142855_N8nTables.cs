using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Facturas.Core.Migrations
{
    /// <inheritdoc />
    public partial class N8nTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "correosglosas",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    correo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    aseguradora = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    tipocorreo = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    observaciones = table.Column<string>(type: "text", nullable: true),
                    fecharegistro = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    idapb = table.Column<int>(type: "integer", nullable: true),
                    etiqueta_correo = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_correosglosas", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "facturas_glosa",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    codigo_factura = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    prefijo_factura = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    valor_total_glosado = table.Column<decimal>(type: "numeric", nullable: false),
                    total_valor_factura = table.Column<decimal>(type: "numeric", nullable: false),
                    hoja_inicio = table.Column<int>(type: "integer", nullable: true),
                    hoja_fin = table.Column<int>(type: "integer", nullable: true),
                    empresa_objecion = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    correo_origen = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    ruta_pdf = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    id_correo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    fecha_creacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_facturas_glosa", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "motivos_glosa",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    codigo_factura = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    tipo_objecion = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    valor_objetado = table.Column<decimal>(type: "numeric", nullable: false),
                    motivo = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    motivos = table.Column<string>(type: "text", nullable: true),
                    codigo_item_fac = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    codigo_detalle_obje = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    fecha_creacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_motivos_glosa", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_correosglosas_correo",
                table: "correosglosas",
                column: "correo",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "correosglosas");

            migrationBuilder.DropTable(
                name: "facturas_glosa");

            migrationBuilder.DropTable(
                name: "motivos_glosa");
        }
    }
}

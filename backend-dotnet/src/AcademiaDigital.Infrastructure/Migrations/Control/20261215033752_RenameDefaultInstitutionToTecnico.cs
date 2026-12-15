using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AcademiaDigital.Infrastructure.Migrations.Control
{
    /// <inheritdoc />
    public partial class RenameDefaultInstitutionToTecnico : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // El nombre correcto es "Instituto Técnico Superior Córdoba". Solo se corrige el nombre
            // por defecto anterior: si una institución lo cambió a mano, no se toca.
            migrationBuilder.Sql(
                "UPDATE \"Tenants\" SET \"Name\" = 'Instituto Técnico Superior Córdoba' " +
                "WHERE \"Name\" = 'Instituto Tecnológico Superior Córdoba';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "UPDATE \"Tenants\" SET \"Name\" = 'Instituto Tecnológico Superior Córdoba' " +
                "WHERE \"Name\" = 'Instituto Técnico Superior Córdoba';");
        }
    }
}

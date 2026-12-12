using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AcademiaDigital.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FixGradebookEqualWeights : Migration
    {
        /// <inheritdoc />
        /// <summary>
        /// Las planillas creadas antes de la 1.18.0 guardaban los pesos que mandaba el navegador,
        /// redondeados hacia arriba (33,34 % × 3 = 100,02 %). Se recalculan en partes iguales exactas
        /// (mismo criterio que GradebookPolicy.DistributeEqualWeights: los centésimos que sobran van a
        /// las primeras instancias). Solo las planillas cuyas instancias regulares no suman 100 %.
        /// </summary>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                WITH regular AS (
                    SELECT id, gradebook_id,
                           row_number() OVER (PARTITION BY gradebook_id ORDER BY display_order) AS rn,
                           count(*) OVER (PARTITION BY gradebook_id) AS n
                    FROM "GradebookEvaluations"
                    WHERE NOT is_recovery
                ),
                wrong AS (
                    SELECT gradebook_id
                    FROM "GradebookEvaluations"
                    WHERE NOT is_recovery
                    GROUP BY gradebook_id
                    HAVING sum(weight_percentage) <> 100
                )
                UPDATE "GradebookEvaluations" e
                SET weight_percentage = ((10000 / r.n) + CASE WHEN r.rn <= 10000 - (10000 / r.n) * r.n THEN 1 ELSE 0 END) / 100.0
                FROM regular r
                WHERE e.id = r.id AND r.gradebook_id IN (SELECT gradebook_id FROM wrong);
                """);
        }

        /// <inheritdoc />
        // Sin vuelta atrás: los pesos anteriores eran un error de redondeo.
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}

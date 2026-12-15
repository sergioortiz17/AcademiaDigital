using AcademiaDigital.Application.Services;
using AcademiaDigital.Domain.Enums;
using Microsoft.AspNetCore.Mvc;

namespace AcademiaDigital.API.Controllers;

/// <summary>Mapa académico para Gestión de Carreras → Flujo de trabajo. Solo personal con acceso a carreras.</summary>
[Route("api/v1/academic-map")]
public class AcademicMapController(IStudentManagementService service) : ApiControllerBase
{
    protected override Permission? Area => Permission.ManageCareers;

    // GET /api/v1/academic-map?academicYear=2026&campusId=3
    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] int? academicYear, [FromQuery] int? campusId, CancellationToken ct)
    {
        if (CurrentUserId is null) return Unauthorized();
        if (!IsStaff) return StatusCode(StatusCodes.Status403Forbidden);
        var year = academicYear ?? DateTime.UtcNow.AddHours(-3).Year;
        return Ok(await service.GetAcademicMapAsync(year, campusId, ct));
    }
}

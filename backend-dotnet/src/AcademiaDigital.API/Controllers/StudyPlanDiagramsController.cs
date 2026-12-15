using AcademiaDigital.Application.UseCases.StudyPlans;
using AcademiaDigital.Domain.Enums;
using AcademiaDigital.Domain.Services;
using Microsoft.AspNetCore.Mvc;

namespace AcademiaDigital.API.Controllers;

/// <summary>
/// Archivo propio del plan de estudios (imagen o PDF). Cualquier usuario con sesión lo consulta;
/// solo quien gestiona carreras (Administración) lo sube, reemplaza o quita.
/// </summary>
[Route("api/v1/careers/{careerId:int}/study-plans/{studyPlanId:int}/diagram")]
public class StudyPlanDiagramsController(
    GetStudyPlanDiagramFileQueryHandler getHandler,
    UploadStudyPlanDiagramCommandHandler uploadHandler,
    RemoveStudyPlanDiagramCommandHandler removeHandler) : ApiControllerBase
{
    // GET /api/v1/careers/{careerId}/study-plans/{studyPlanId}/diagram
    [HttpGet]
    public async Task<IActionResult> Get(int careerId, int studyPlanId, CancellationToken ct)
    {
        if (CurrentUserId is null) return Unauthorized();
        var file = await getHandler.Handle(new GetStudyPlanDiagramFileQuery(careerId, studyPlanId), ct);
        // inline: se muestra en la página (imagen) o en el visor del navegador (PDF).
        Response.Headers.ContentDisposition = $"inline; filename=\"{UploadedDocumentPolicy.SafeFileName(file.FileName)}\"";
        return File(file.Content, file.ContentType);
    }

    // PUT /api/v1/careers/{careerId}/study-plans/{studyPlanId}/diagram (multipart: file)
    [HttpPut]
    [RequestSizeLimit(UploadedDocumentPolicy.MaximumFileSizeBytes + 64 * 1024)]
    public async Task<IActionResult> Upload(int careerId, int studyPlanId, IFormFile? file, CancellationToken ct)
    {
        if (CurrentUserId is null) return Unauthorized();
        if (!Can(Permission.ManageCareers)) return StatusCode(StatusCodes.Status403Forbidden, new { success = false, msg = "Solo Administración puede cambiar el plan de estudios." });
        if (file is null || file.Length == 0)
            return BadRequest(new { success = false, msg = "Seleccione un archivo PDF, JPG o PNG." });
        if (file.Length > UploadedDocumentPolicy.MaximumFileSizeBytes)
            return BadRequest(new { success = false, msg = "El archivo debe pesar hasta 5 MB." });

        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, ct);
        var plan = await uploadHandler.Handle(new UploadStudyPlanDiagramCommand(
            careerId, studyPlanId, file.FileName, buffer.ToArray(), CurrentUserId.Value), ct);
        return Ok(plan);
    }

    // DELETE /api/v1/careers/{careerId}/study-plans/{studyPlanId}/diagram
    [HttpDelete]
    public async Task<IActionResult> Remove(int careerId, int studyPlanId, CancellationToken ct)
    {
        if (CurrentUserId is null) return Unauthorized();
        if (!Can(Permission.ManageCareers)) return StatusCode(StatusCodes.Status403Forbidden, new { success = false, msg = "Solo Administración puede cambiar el plan de estudios." });
        return Ok(await removeHandler.Handle(new RemoveStudyPlanDiagramCommand(careerId, studyPlanId, CurrentUserId.Value), ct));
    }
}

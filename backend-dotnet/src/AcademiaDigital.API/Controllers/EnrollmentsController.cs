using AcademiaDigital.Application.UseCases.Enrollments;
using AcademiaDigital.Domain.Enums;
using AcademiaDigital.Domain.Interfaces.Repositories;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;

namespace AcademiaDigital.API.Controllers;

[Route("api/v1/enrollments")]
public class EnrollmentsController(
    EnrollmentPeriodFacade periods,
    EnrollmentPeriodAdminFacade admin,
    CreateEnrollmentCommandHandler createEnrollmentHandler,
    AdminApproveEnrollmentCommandHandler adminApproveHandler,
    GetMyEnrollmentsQueryHandler getMyEnrollmentsHandler,
    IStudentRepository studentRepository) : ApiControllerBase
{
    protected override Permission? Area => Permission.ManageEnrollments;

    // GET /api/v1/enrollments/periods
    [HttpGet("periods")]
    public async Task<IActionResult> GetAllPeriods(CancellationToken ct)
    {
        var denial = RequireAdmin();
        if (denial is not null) return denial;
        var result = await periods.GetAllAsync(ct);
        return Ok(new { success = true, data = result });
    }

    // GET /api/v1/enrollments/periods/active?careerId=1
    [HttpGet("periods/active")]
    public async Task<IActionResult> GetActivePeriod([FromQuery] int careerId, CancellationToken ct)
    {
        if (CurrentUserId is null) return Unauthorized();
        var result = await periods.GetActiveAsync(careerId, ct);
        return Ok(new { success = true, data = result });
    }

    // GET /api/v1/enrollments/periods/{id}/students
    [HttpGet("periods/{id:int}/students")]
    public async Task<IActionResult> GetEnrolledStudents(int id, CancellationToken ct)
    {
        var denial = RequireAdmin();
        if (denial is not null) return denial;
        var (total, students) = await periods.GetStudentsAsync(id, ct);
        return Ok(new { success = true, total, data = students });
    }

    // POST /api/v1/enrollments/periods
    [HttpPost("periods")]
    public async Task<IActionResult> OpenPeriod([FromBody] OpenPeriodRequest request, CancellationToken ct)
    {
        var denial = RequireAdmin();
        if (denial is not null) return denial;
        var command = new OpenEnrollmentPeriodCommand(
            request.CareerId,
            request.StudyPlanId,
            request.AcademicYear,
            request.Semester,
            request.QuotasMorning,
            request.QuotasAfternoon,
            request.QuotasEvening);
        var result = await periods.OpenAsync(command, ct);
        return StatusCode(StatusCodes.Status201Created, new { success = true, data = result });
    }

    // PUT /api/v1/enrollments/periods/{id}/quotas
    [HttpPut("periods/{id:int}/quotas")]
    public async Task<IActionResult> UpdateQuotas(int id, [FromBody] UpdateQuotasRequest request, CancellationToken ct)
    {
        var denial = RequireAdmin();
        if (denial is not null) return denial;
        var command = new UpdatePeriodQuotasCommand(id, request.QuotasMorning, request.QuotasAfternoon, request.QuotasEvening);
        var result = await periods.UpdateQuotasAsync(command, ct);
        return Ok(new { success = true, data = result });
    }

    // PUT /api/v1/enrollments/periods/{id}/close
    [HttpPut("periods/{id:int}/close")]
    public async Task<IActionResult> ClosePeriod(int id, CancellationToken ct)
    {
        var denial = RequireAdmin();
        if (denial is not null) return denial;
        await periods.CloseAsync(id, ct);
        return Ok(new { success = true, msg = "Período de inscripción cerrado." });
    }

    // PUT /api/v1/enrollments/periods/{id}/activate
    [HttpPut("periods/{id:int}/activate")]
    public async Task<IActionResult> ActivatePeriod(int id, CancellationToken ct)
    {
        var denial = RequireAdmin();
        if (denial is not null) return denial;
        await admin.ActivateAsync(id, ct);
        return Ok(new { success = true, msg = "Período de inscripción activado." });
    }

    // DELETE /api/v1/enrollments/periods/{id}
    [HttpDelete("periods/{id:int}")]
    public async Task<IActionResult> DeletePeriod(int id, CancellationToken ct)
    {
        var denial = RequireAdmin();
        if (denial is not null) return denial;
        await admin.DeleteAsync(id, ct);
        return Ok(new { success = true, msg = "Período eliminado correctamente." });
    }

    // GET /api/v1/enrollments/periods/{id}/report
    [HttpGet("periods/{id:int}/report")]
    public async Task<IActionResult> GetPeriodReport(int id, CancellationToken ct)
    {
        var denial = RequireAdmin();
        if (denial is not null) return denial;
        var report = await admin.GetReportAsync(id, ct);
        return Ok(new { success = true, data = report });
    }

    // GET /api/v1/enrollments/periods/{id}/commission-coverage
    // Diagnóstico read-only (Parte 11): qué (año del plan, turno con cupo) no tiene comisión activa
    // que matchee. No bloquea la activación; sirve para avisarle al admin.
    [HttpGet("periods/{id:int}/commission-coverage")]
    public async Task<IActionResult> GetDivisionCoverage(int id, CancellationToken ct)
    {
        var denial = RequireAdmin();
        if (denial is not null) return denial;
        var coverage = await admin.GetDivisionCoverageAsync(id, ct);
        return Ok(new { success = true, data = coverage });
    }

    // DELETE /api/v1/enrollments/periods/{id}/students/{studentId}
    [HttpDelete("periods/{id:int}/students/{studentId:long}")]
    public async Task<IActionResult> RemoveStudent(int id, long studentId, CancellationToken ct)
    {
        var denial = RequireAdmin();
        if (denial is not null) return denial;
        await periods.RemoveStudentAsync(id, studentId, ct);
        return Ok(new { success = true, msg = "Inscripción eliminada correctamente." });
    }

    // DELETE /api/v1/enrollments/my/{periodId}  — alumno se da de baja de un período
    [HttpDelete("my/{periodId:int}")]
    public async Task<IActionResult> CancelMyEnrollment(int periodId, CancellationToken ct)
    {
        if (CurrentUserId is null) return Unauthorized();
        var student = await studentRepository.FindByUserIdAsync(CurrentUserId.Value, ct)
            ?? throw new KeyNotFoundException("Student profile not found.");
        await periods.RemoveStudentAsync(periodId, student.Id, ct);
        return Ok(new { success = true, msg = "Inscripción cancelada correctamente." });
    }

    // GET /api/v1/enrollments/my
    [HttpGet("my")]
    public async Task<IActionResult> GetMyEnrollments(CancellationToken ct)
    {
        if (CurrentUserId is null) return Unauthorized();
        var student = await studentRepository.FindByUserIdAsync(CurrentUserId.Value, ct)
            ?? throw new KeyNotFoundException("Student profile not found.");
        var result = await getMyEnrollmentsHandler.Handle(new GetMyEnrollmentsQuery(student.Id), ct);
        return Ok(new { success = true, data = result });
    }

    // POST /api/v1/enrollments
    [HttpPost]
    public async Task<IActionResult> Enroll([FromBody] EnrollRequest request, CancellationToken ct)
    {
        if (CurrentUserId is null) return Unauthorized();
        // Solo un alumno se inscribe a materias: el Admin y los demás roles gestionan, no cursan.
        if (CurrentUserRole != UserRole.Alumno)
            return StatusCode(StatusCodes.Status403Forbidden,
                new { success = false, msg = "Solo los alumnos pueden inscribirse a materias." });

        var student = await studentRepository.FindByUserIdAsync(CurrentUserId.Value, ct)
            ?? throw new KeyNotFoundException("Student profile not found for current user.");

        var command = new CreateEnrollmentCommand(
            student.Id,
            request.EnrollmentPeriodId,
            request.Shift,
            request.StudyPlanCourseIds,
            CurrentUserId.Value);

        await createEnrollmentHandler.Handle(command, ct);
        return StatusCode(StatusCodes.Status201Created, new { success = true, msg = "Inscripción realizada correctamente." });
    }

    // POST /api/v1/enrollments/{enrollmentId}/admin-approve
    // Atajo administrativo: marca una materia como aprobada por fuera del circuito formal
    // (planilla + mesa), fijando estado y nota final, y registrando auditoría. Sólo Admin.
    [HttpPost("{enrollmentId:long}/admin-approve")]
    public async Task<IActionResult> AdminApprove(long enrollmentId, [FromBody] AdminApproveRequest request, CancellationToken ct)
    {
        var denial = RequireAdmin();
        if (denial is not null) return denial;

        var command = new AdminApproveEnrollmentCommand(
            enrollmentId,
            request.FinalGrade,
            request.Reason,
            CurrentUserId!.Value,
            request.Promote);

        var result = await adminApproveHandler.Handle(command, ct);
        return Ok(new { success = true, msg = "Materia marcada como aprobada.", data = result });
    }

    private IActionResult? RequireAdmin()
    {
        if (CurrentUserId is null) return Unauthorized();
        return IsStaff
            ? null
            : StatusCode(StatusCodes.Status403Forbidden);
    }
}

public record OpenPeriodRequest(
    [Required] int CareerId,
    [Required] int StudyPlanId,
    [Required] int AcademicYear,
    [Required] int Semester,
    [Required][Range(0, 9999)] int QuotasMorning,
    [Required][Range(0, 9999)] int QuotasAfternoon,
    [Required][Range(0, 9999)] int QuotasEvening);

public record UpdateQuotasRequest(
    [Required][Range(0, 9999)] int QuotasMorning,
    [Required][Range(0, 9999)] int QuotasAfternoon,
    [Required][Range(0, 9999)] int QuotasEvening);

public record EnrollRequest(
    [Required] int EnrollmentPeriodId,
    [Required] string Shift,
    [Required] IReadOnlyList<int> StudyPlanCourseIds);

public record AdminApproveRequest(
    [Required][Range(1, 10)] decimal FinalGrade,
    string? Reason,
    bool Promote = false);

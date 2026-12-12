using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AcademiaDigital.Application.Services;
using AcademiaDigital.Domain.Enums;
using AcademiaDigital.Domain.Interfaces.Repositories;
using Microsoft.AspNetCore.Mvc;

namespace AcademiaDigital.API.Controllers;

/// <summary>
/// Tesorería: puerta de entrada al servicio de Finanzas. Finanzas no autentica (confía en los
/// encabezados X-User-Id / X-User-Role) y no se publica hacia afuera; este controlador autentica
/// con la sesión, controla el permiso y reenvía por la red interna.
/// - Administración y Cooperadora (permiso Tesorería): /api/v1/treasury/admin/{ruta de Finanzas},
///   solo para las rutas permitidas.
/// - Alumno: /api/v1/treasury/me/... con su propio studentId, que fija el servidor (nunca el navegador).
/// </summary>
[Route("api/v1/treasury")]
public sealed class TreasuryController(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    IStudentRepository students,
    IStudentManagementService studentManagement) : ApiControllerBase
{
    protected override Permission? Area => Permission.ManageTreasury;

    private static readonly string[] StaffPrefixes =
    [
        "finance/concepts", "finance/rates", "finance/benefits", "finance/plans",
        "finance/students/", "finance/payment-methods", "payments", "receipts"
    ];

    [AcceptVerbs("GET", "POST", "PUT", Route = "admin/{**path}")]
    public async Task<IActionResult> Staff(string path, CancellationToken ct)
    {
        if (CurrentUserId is null) return Unauthorized();
        if (!IsStaff) return StatusCode(StatusCodes.Status403Forbidden);
        var clean = (path ?? string.Empty).Trim('/');
        if (!StaffPrefixes.Any(prefix => clean.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) || clean.Contains(".."))
            return NotFound();
        return await Forward(clean + Request.QueryString.Value, "Admin", ct);
    }

    // GET /api/v1/treasury/students?search= — búsqueda de alumnos para Tesorería (sin exigir el permiso de alumnos)
    [HttpGet("students")]
    public async Task<IActionResult> SearchStudents([FromQuery] string? search, CancellationToken ct)
    {
        if (!IsStaff) return StatusCode(StatusCodes.Status403Forbidden);
        if (string.IsNullOrWhiteSpace(search) || search.Trim().Length < 2) return Ok(Array.Empty<object>());
        var page = await studentManagement.SearchStudentsAsync(search, null, null, null, null, 1, 20, ct);
        return Ok(page.Items.Select(x => new { x.Id, x.FullName, x.Dni, x.LegajoNumber, Status = x.Status.ToString(), x.CareerName }));
    }

    // GET /api/v1/treasury/students/{id}/careers — carreras del alumno (para elegir el plan de cobro)
    [HttpGet("students/{studentId:long}/careers")]
    public async Task<IActionResult> StudentCareers(long studentId, CancellationToken ct)
    {
        if (!IsStaff) return StatusCode(StatusCodes.Status403Forbidden);
        var careers = await studentManagement.GetStudentCareersAsync(studentId, ct);
        return Ok(careers.Select(x => new { StudentCareerId = x.Id, x.CareerId, x.CareerName, x.IsActive }));
    }

    // POST /api/v1/treasury/debts/generate — genera las cuotas de un plan para un alumno.
    // La carrera y la condición las resuelve el servidor a partir de la ficha; no se confía en el navegador.
    [HttpPost("debts/generate")]
    public async Task<IActionResult> GenerateDebts([FromBody] TreasuryGenerateDebtsRequest request, CancellationToken ct)
    {
        if (CurrentUserId is null) return Unauthorized();
        if (!IsStaff) return StatusCode(StatusCodes.Status403Forbidden);
        var student = await students.FindByIdAsync(request.StudentId, ct);
        if (student is null) return NotFound(new { success = false, msg = "No se encontró el alumno." });
        var career = (await studentManagement.GetStudentCareersAsync(request.StudentId, ct))
            .FirstOrDefault(x => x.Id == request.StudentCareerId);
        if (career is null) return BadRequest(new { success = false, msg = "La carrera elegida no corresponde a este alumno." });
        var body = JsonSerializer.Serialize(new
        {
            studentId = student.Id,
            careerId = career.CareerId,
            studentCareerId = career.Id,
            billingPlanId = request.BillingPlanId,
            academicYear = request.AcademicYear,
            condition = student.Status.ToString()
        });
        return await Forward("finance/debts/generate", "Admin", ct, new StringContent(body, Encoding.UTF8, "application/json"));
    }

    // GET /api/v1/treasury/me/debts — cuotas y saldo del alumno
    [HttpGet("me/debts")]
    public async Task<IActionResult> MyDebts(CancellationToken ct)
        => await ForStudent(id => $"finance/debts/me?studentId={id}", "Alumno", ct);

    // GET /api/v1/treasury/me/payments — pagos del alumno
    [HttpGet("me/payments")]
    public async Task<IActionResult> MyPayments(CancellationToken ct)
        => await ForStudent(id => $"payments?studentId={id}", "Admin", ct); // el studentId lo fija el servidor

    // GET /api/v1/treasury/me/receipts — comprobantes del alumno
    [HttpGet("me/receipts")]
    public async Task<IActionResult> MyReceipts(CancellationToken ct)
        => await ForStudent(id => $"receipts?studentId={id}", "Admin", ct); // ídem

    // GET /api/v1/treasury/me/receipts/{publicId}/download — Finanzas verifica que sea del alumno
    [HttpGet("me/receipts/{publicId:guid}/download")]
    public async Task<IActionResult> DownloadMyReceipt(Guid publicId, CancellationToken ct)
        => await ForStudent(id => $"receipts/{publicId}/download?studentId={id}", "Alumno", ct);

    private async Task<IActionResult> ForStudent(Func<long, string> path, string role, CancellationToken ct)
    {
        if (CurrentUserId is null) return Unauthorized();
        if (CurrentUserRole != UserRole.Alumno) return StatusCode(StatusCodes.Status403Forbidden);
        var student = await students.FindByUserIdAsync(CurrentUserId.Value, ct);
        if (student is null) return NotFound(new { success = false, msg = "No se encontró su ficha de alumno." });
        return await Forward(path(student.Id), role, ct);
    }

    private async Task<IActionResult> Forward(string pathAndQuery, string role, CancellationToken ct, HttpContent? content = null)
    {
        var baseUrl = configuration["Finance:BaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl))
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { success = false, msg = "Tesorería no está disponible en este momento." });

        using var message = new HttpRequestMessage(new HttpMethod(Request.Method), $"{baseUrl.TrimEnd('/')}/api/v1/{pathAndQuery}");
        message.Headers.Add("X-User-Id", CurrentUserId!.Value.ToString());
        message.Headers.Add("X-User-Role", role);
        if (Request.Headers.TryGetValue("Idempotency-Key", out var key)) message.Headers.Add("Idempotency-Key", key.ToString());
        if (content is not null) message.Content = content;
        else if (Request.ContentLength > 0 || Request.Headers.ContainsKey("Transfer-Encoding"))
        {
            var body = new MemoryStream();
            await Request.Body.CopyToAsync(body, ct);
            body.Position = 0;
            message.Content = new StreamContent(body);
            if (Request.ContentType is { } contentType) message.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        }

        try
        {
            using var response = await httpClientFactory.CreateClient("finance-gateway").SendAsync(message, ct);
            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            var type = response.Content.Headers.ContentType?.ToString() ?? "application/json";
            // Archivos (comprobantes en PDF): se devuelven tal cual, con su nombre.
            if (response.IsSuccessStatusCode && !type.StartsWith("application/json", StringComparison.OrdinalIgnoreCase))
            {
                if (response.Content.Headers.ContentDisposition is { } disposition) Response.Headers.ContentDisposition = disposition.ToString();
                return File(bytes, type);
            }
            // JSON (datos o errores): mismo código de estado y mismo contenido que devolvió Finanzas.
            return new ContentResult { StatusCode = (int)response.StatusCode, Content = System.Text.Encoding.UTF8.GetString(bytes), ContentType = type };
        }
        catch (HttpRequestException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { success = false, msg = "Tesorería no está disponible en este momento. Intente más tarde." });
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return StatusCode(StatusCodes.Status504GatewayTimeout, new { success = false, msg = "Tesorería tardó demasiado en responder. Intente de nuevo." });
        }
    }
}

public sealed record TreasuryGenerateDebtsRequest(long StudentId, long StudentCareerId, long BillingPlanId, int AcademicYear);

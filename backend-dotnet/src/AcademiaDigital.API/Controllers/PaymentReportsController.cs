using System.ComponentModel.DataAnnotations;
using AcademiaDigital.API.Models;
using AcademiaDigital.Application.UseCases.PaymentReports;
using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Enums;
using AcademiaDigital.Domain.Services;
using Microsoft.AspNetCore.Mvc;

namespace AcademiaDigital.API.Controllers;

/// <summary>
/// Pagos informados por el alumno y el histórico de Tesorería.
/// - Alumno: informa sus pagos y adjunta comprobantes (la identidad sale de la sesión).
/// - Tesorería (permiso ManageTreasury): ve el histórico, los comprobantes y marca "Verificado".
/// </summary>
[Route("api/v1/payment-reports")]
public sealed class PaymentReportsController(
    ReportStudentPaymentCommandHandler reportHandler,
    AttachPaymentReportReceiptCommandHandler attachReceiptHandler,
    GetMyPaymentReportsQueryHandler myReportsHandler,
    GetPaymentReportReceiptQueryHandler receiptHandler,
    GetPaymentHistoryQueryHandler historyHandler,
    SetPaymentVerificationCommandHandler verificationHandler,
    RecordTreasuryPaymentCommandHandler recordHandler,
    GetInstitutionPaymentAccountsQueryHandler accountsHandler,
    SaveInstitutionPaymentAccountCommandHandler saveAccountHandler) : ApiControllerBase
{
    protected override Permission? Area => Permission.ManageTreasury;

    // POST /api/v1/payment-reports (multipart: conceptType, detail, amount, paidOn, file opcional)
    [HttpPost]
    [RequestSizeLimit(UploadedDocumentPolicy.MaximumFileSizeBytes + 64 * 1024)]
    public async Task<IActionResult> Report([FromForm] ReportPaymentForm form, IFormFile? file, CancellationToken ct)
    {
        var guard = RequireStudent();
        if (guard is not null) return guard;
        byte[]? content = null;
        if (file is { Length: > 0 })
        {
            if (file.Length > UploadedDocumentPolicy.MaximumFileSizeBytes)
                return BadRequest(ApiResponse.Fail("El archivo debe pesar hasta 5 MB."));
            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, ct);
            content = buffer.ToArray();
        }
        var report = await reportHandler.Handle(new ReportStudentPaymentCommand(
            CurrentUserId!.Value, form.ConceptType, form.Detail, form.Amount, form.PaidOn, file?.FileName, content,
            form.Channel ?? PaymentChannel.Transfer), ct);
        return StatusCode(StatusCodes.Status201Created, new { success = true, report });
    }

    // GET /api/v1/payment-reports/me — pagos informados por el alumno
    [HttpGet("me")]
    public async Task<IActionResult> Mine(CancellationToken ct)
    {
        var guard = RequireStudent();
        if (guard is not null) return guard;
        return Ok(await myReportsHandler.Handle(new GetMyPaymentReportsQuery(CurrentUserId!.Value), ct));
    }

    // POST /api/v1/payment-reports/{id}/receipt (multipart: file) — adjunta o reemplaza el comprobante
    [HttpPost("{id:long}/receipt")]
    [RequestSizeLimit(UploadedDocumentPolicy.MaximumFileSizeBytes + 64 * 1024)]
    public async Task<IActionResult> AttachReceipt(long id, IFormFile? file, CancellationToken ct)
    {
        var guard = RequireStudent();
        if (guard is not null) return guard;
        if (file is null || file.Length == 0) return BadRequest(ApiResponse.Fail("Seleccione un archivo PDF, JPG o PNG."));
        if (file.Length > UploadedDocumentPolicy.MaximumFileSizeBytes) return BadRequest(ApiResponse.Fail("El archivo debe pesar hasta 5 MB."));
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, ct);
        var report = await attachReceiptHandler.Handle(
            new AttachPaymentReportReceiptCommand(id, CurrentUserId!.Value, file.FileName, buffer.ToArray()), ct);
        return Ok(new { success = true, report });
    }

    // GET /api/v1/payment-reports/{id}/receipt — el alumno dueño o Tesorería
    [HttpGet("{id:long}/receipt")]
    public async Task<IActionResult> GetReceipt(long id, CancellationToken ct)
    {
        if (CurrentUserId is null) return Unauthorized(ApiResponse.Fail("Not authenticated."));
        var file = await receiptHandler.Handle(new GetPaymentReportReceiptQuery(id, CurrentUserId.Value, IsStaff), ct);
        Response.Headers.ContentDisposition = $"inline; filename=\"{UploadedDocumentPolicy.SafeFileName(file.FileName)}\"";
        return File(file.Content, file.ContentType);
    }

    // GET /api/v1/payment-reports/history?search= — histórico de Tesorería, del último evento al primero
    [HttpGet("history")]
    public async Task<IActionResult> History([FromQuery] string? search, CancellationToken ct)
    {
        var guard = RequireTreasury();
        if (guard is not null) return guard;
        return Ok(await historyHandler.Handle(new GetPaymentHistoryQuery(search), ct));
    }

    // PUT /api/v1/payment-reports/history/{source}/{id}/verification — marca o desmarca "Verificado"
    [HttpPut("history/{source}/{id:long}/verification")]
    public async Task<IActionResult> SetVerification(string source, long id, [FromBody] SetVerificationRequest request, CancellationToken ct)
    {
        var guard = RequireTreasury();
        if (guard is not null) return guard;
        return Ok(await verificationHandler.Handle(
            new SetPaymentVerificationCommand(source, id, request.Verified, CurrentUserId!.Value), ct));
    }

    // POST /api/v1/payment-reports/treasury — Tesorería registra un cobro (efectivo) a nombre del alumno
    [HttpPost("treasury")]
    public async Task<IActionResult> RecordByTreasury([FromBody] RecordTreasuryPaymentRequest request, CancellationToken ct)
    {
        var guard = RequireTreasury();
        if (guard is not null) return guard;
        var item = await recordHandler.Handle(new RecordTreasuryPaymentCommand(
            CurrentUserId!.Value, request.StudentId, request.ConceptType, request.Detail, request.Amount, request.PaidOn,
            request.Channel ?? PaymentChannel.Cash), ct);
        return StatusCode(StatusCodes.Status201Created, item);
    }

    // GET /api/v1/payment-reports/accounts — cuentas de la institución para transferir.
    // El alumno ve las activas; Tesorería ve también las desactivadas.
    [HttpGet("accounts")]
    public async Task<IActionResult> Accounts(CancellationToken ct)
    {
        if (CurrentUserId is null) return Unauthorized(ApiResponse.Fail("Not authenticated."));
        return Ok(await accountsHandler.Handle(new GetInstitutionPaymentAccountsQuery(IsStaff), ct));
    }

    // POST /api/v1/payment-reports/accounts — alta de una cuenta (Tesorería)
    [HttpPost("accounts")]
    public async Task<IActionResult> CreateAccount([FromBody] SaveAccountRequest request, CancellationToken ct)
    {
        var guard = RequireTreasury();
        if (guard is not null) return guard;
        var account = await saveAccountHandler.Handle(request.ToCommand(null), ct);
        return StatusCode(StatusCodes.Status201Created, account);
    }

    // PUT /api/v1/payment-reports/accounts/{id} — edición o baja (isActive=false) de una cuenta (Tesorería)
    [HttpPut("accounts/{id:long}")]
    public async Task<IActionResult> UpdateAccount(long id, [FromBody] SaveAccountRequest request, CancellationToken ct)
    {
        var guard = RequireTreasury();
        if (guard is not null) return guard;
        return Ok(await saveAccountHandler.Handle(request.ToCommand(id), ct));
    }

    private IActionResult? RequireStudent()
    {
        if (CurrentUserId is null) return Unauthorized(ApiResponse.Fail("Not authenticated."));
        return CurrentUserRole == UserRole.Alumno
            ? null
            : StatusCode(StatusCodes.Status403Forbidden, ApiResponse.Fail("Solo el alumno puede informar sus pagos."));
    }

    private IActionResult? RequireTreasury()
    {
        if (CurrentUserId is null) return Unauthorized(ApiResponse.Fail("Not authenticated."));
        return IsStaff ? null : StatusCode(StatusCodes.Status403Forbidden, ApiResponse.Fail("No tiene permiso para Tesorería."));
    }
}

public sealed class ReportPaymentForm
{
    [Required] public PaymentConceptType ConceptType { get; set; }
    [StringLength(StudentPaymentReport.MaximumDetailLength)] public string? Detail { get; set; }
    [Required] public decimal Amount { get; set; }
    [Required] public DateOnly PaidOn { get; set; }
    public PaymentChannel? Channel { get; set; }
}

public sealed record RecordTreasuryPaymentRequest(
    [Range(1, long.MaxValue)] long StudentId,
    PaymentConceptType ConceptType,
    [StringLength(StudentPaymentReport.MaximumDetailLength)] string? Detail,
    decimal Amount,
    DateOnly PaidOn,
    PaymentChannel? Channel);

public sealed record SaveAccountRequest(
    [Required, StringLength(InstitutionPaymentAccount.MaximumLabelLength)] string Label,
    [Required, StringLength(InstitutionPaymentAccount.MaximumHolderLength)] string Holder,
    [StringLength(InstitutionPaymentAccount.MaximumBankLength)] string? Bank,
    [StringLength(InstitutionPaymentAccount.MaximumAliasLength)] string? Alias,
    [StringLength(30)] string? Cbu,
    [StringLength(InstitutionPaymentAccount.MaximumNotesLength)] string? Notes,
    bool IsActive = true)
{
    public SaveInstitutionPaymentAccountCommand ToCommand(long? id) => new(id, Label, Holder, Bank, Alias, Cbu, Notes, IsActive);
}

public sealed record SetVerificationRequest(bool Verified);

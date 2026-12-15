using AcademiaDigital.Application.Interfaces;
using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Interfaces.Repositories;
using AcademiaDigital.Domain.Services;

namespace AcademiaDigital.Application.UseCases.PaymentReports;

// Pagos que informa el alumno y el histórico de Tesorería. El histórico junta esos informes con los
// aranceles de certificados (que ya traían su comprobante) y los ordena por el último evento.
// "Verificado" es una marca de Tesorería: no impacta cuotas ni emite comprobantes de Finanzas.

public sealed record StudentPaymentReportDto(
    long Id, PaymentConceptType ConceptType, string ConceptLabel, string? Detail, decimal Amount, DateOnly PaidOn,
    DateTime CreatedAt, bool HasReceipt, string? ReceiptFileName, DateTime? ReceiptUploadedAt,
    bool IsVerified, DateTime? VerifiedAt, PaymentChannel Channel, string ChannelLabel, bool RecordedByTreasury);

public sealed record PaymentHistoryEventDto(DateTime At, string Label);

/// <summary>Una fila del histórico. Source: "Report" (informado por el alumno) o "Certificate" (arancel).</summary>
public sealed record PaymentHistoryItemDto(
    string Source, long Id, string StudentName, string? Dni, string ConceptLabel, string? Detail,
    decimal? Amount, DateOnly? PaidOn, string? ChannelLabel, bool HasReceipt, string? ReceiptFileName,
    string State, bool IsVerified, DateTime? VerifiedAt, string? VerifiedByName,
    DateTime LastEventAt, IReadOnlyList<PaymentHistoryEventDto> Events);

public static class PaymentHistorySources
{
    public const string Report = "Report";
    public const string Certificate = "Certificate";
}

/// <summary>Estado para la pantalla: verificado, pendiente de verificar o sin comprobante (en rojo).</summary>
public static class PaymentHistoryStates
{
    public const string Verified = "Verified";
    public const string Pending = "Pending";
    public const string MissingReceipt = "MissingReceipt";

    public static string Of(bool verified, bool hasReceipt) =>
        verified ? Verified : hasReceipt ? Pending : MissingReceipt;
}

public sealed record ReportStudentPaymentCommand(
    long ActorUserId, PaymentConceptType ConceptType, string? Detail, decimal Amount, DateOnly PaidOn,
    string? FileName, byte[]? Content, PaymentChannel Channel = PaymentChannel.Transfer);

public sealed record AttachPaymentReportReceiptCommand(long ReportId, long ActorUserId, string FileName, byte[] Content);

public sealed record GetMyPaymentReportsQuery(long ActorUserId);

public sealed record GetPaymentReportReceiptQuery(long ReportId, long ActorUserId, bool IsStaff);

public sealed record GetPaymentHistoryQuery(string? Search);

public sealed record SetPaymentVerificationCommand(string Source, long Id, bool Verified, long ActorUserId);

/// <summary>Tesorería registra un cobro (por ejemplo, efectivo en ventanilla) a nombre del alumno.</summary>
public sealed record RecordTreasuryPaymentCommand(
    long ActorUserId, long StudentId, PaymentConceptType ConceptType, string? Detail, decimal Amount, DateOnly PaidOn,
    PaymentChannel Channel);

public sealed record InstitutionPaymentAccountDto(
    long Id, string Label, string Holder, string? Bank, string? Alias, string? Cbu, string? Notes, bool IsActive);

public sealed record GetInstitutionPaymentAccountsQuery(bool IncludeInactive);

/// <summary>Alta (Id null) o edición de una cuenta de la institución.</summary>
public sealed record SaveInstitutionPaymentAccountCommand(
    long? Id, string Label, string Holder, string? Bank, string? Alias, string? Cbu, string? Notes, bool IsActive);

public static class PaymentReportMapping
{
    public static string ConceptLabel(PaymentConceptType type) => type switch
    {
        PaymentConceptType.Cooperadora => "Cooperadora",
        PaymentConceptType.Installment => "Cuota",
        PaymentConceptType.Certificate => "Certificado",
        PaymentConceptType.Enrollment => "Inscripción",
        _ => "Otro"
    };

    public static string ChannelLabel(PaymentChannel channel) => channel == PaymentChannel.Cash ? "Efectivo" : "Transferencia";

    public static StudentPaymentReportDto ToDto(StudentPaymentReport r) => new(
        r.Id, r.ConceptType, ConceptLabel(r.ConceptType), r.Detail, r.Amount, r.PaidOn, r.CreatedAt,
        r.HasReceipt, r.ReceiptFileName, r.ReceiptUploadedAt, r.IsVerified, r.VerifiedAt,
        r.Channel, ChannelLabel(r.Channel), r.RecordedByTreasury);

    public static InstitutionPaymentAccountDto ToDto(InstitutionPaymentAccount a) => new(
        a.Id, a.Label, a.Holder, a.Bank, a.Alias, a.Cbu, a.Notes, a.IsActive);

    /// <summary>Estado del informe: un cobro de Tesorería nace verificado; si no, rojo cuando falta el comprobante.</summary>
    public static string StateOf(StudentPaymentReport r) =>
        r.IsVerified ? PaymentHistoryStates.Verified : PaymentHistoryStates.Of(false, r.HasReceipt);

    public static PaymentHistoryItemDto ToHistory(StudentPaymentReport r)
    {
        var events = new List<PaymentHistoryEventDto>
        {
            new(r.CreatedAt, r.RecordedByTreasury
                ? $"{FullName(r.CreatedByUser)} registró el cobro en {ChannelLabel(r.Channel).ToLowerInvariant()}"
                : $"Informó el pago ({ChannelLabel(r.Channel).ToLowerInvariant()})")
        };
        if (r.ReceiptUploadedAt is { } uploaded && uploaded != r.CreatedAt) events.Add(new(uploaded, "Cargó el comprobante"));
        if (r.VerifiedAt is { } verified && !(r.RecordedByTreasury && verified == r.CreatedAt))
            events.Add(new(verified, $"Verificado por {FullName(r.VerifiedByUser)}"));
        var user = r.Student.User;
        return new PaymentHistoryItemDto(
            PaymentHistorySources.Report, r.Id, FullName(user), user.Dni, ConceptLabel(r.ConceptType), r.Detail,
            r.Amount, r.PaidOn, ChannelLabel(r.Channel), r.HasReceipt, r.ReceiptFileName, StateOf(r),
            r.IsVerified, r.VerifiedAt, r.VerifiedByUser is null ? null : FullName(r.VerifiedByUser),
            events.Max(e => e.At), events.OrderBy(e => e.At).ToList());
    }

    public static PaymentHistoryItemDto ToHistory(CertificateRequest c)
    {
        var events = new List<PaymentHistoryEventDto> { new(c.CreatedAt, "Pidió el certificado") };
        if (c.PaymentReceiptUploadedAt is { } uploaded) events.Add(new(uploaded, "Cargó el comprobante"));
        if (c.PaymentVerifiedAt is { } verified) events.Add(new(verified, $"Verificado por {FullName(c.PaymentVerifiedByUser)}"));
        var verifiedFlag = c.PaymentVerifiedAt is not null;
        return new PaymentHistoryItemDto(
            PaymentHistorySources.Certificate, c.Id, FullName(c.User), c.User?.Dni, "Certificado",
            $"Alumno regular · {CertificateStatusLabel(c.Status)}", null, null, null, c.HasPaymentReceipt, c.PaymentReceiptFileName,
            PaymentHistoryStates.Of(verifiedFlag, c.HasPaymentReceipt), verifiedFlag, c.PaymentVerifiedAt,
            c.PaymentVerifiedByUser is null ? null : FullName(c.PaymentVerifiedByUser),
            events.Max(e => e.At), events.OrderBy(e => e.At).ToList());
    }

    private static string CertificateStatusLabel(CertificateStatus status) => status switch
    {
        CertificateStatus.Pending => "solicitud pendiente",
        CertificateStatus.Rejected => "solicitud rechazada",
        _ => "solicitud aprobada"
    };

    private static string FullName(Domain.Entities.User? user) =>
        user is null ? "—" : $"{user.Username} {user.LastName}".Trim();
}

public sealed class ReportStudentPaymentCommandHandler(
    IStudentRepository students,
    IStudentPaymentReportRepository reports,
    IFileStorage storage,
    TimeProvider timeProvider)
{
    public async Task<StudentPaymentReportDto> Handle(ReportStudentPaymentCommand command, CancellationToken ct = default)
    {
        var student = await students.FindByUserIdAsync(command.ActorUserId, ct)
            ?? throw new KeyNotFoundException("No se encontró su ficha de alumno.");
        var now = timeProvider.GetUtcNow();
        // Primero las reglas del pago, para no guardar archivos de informes que no se van a crear.
        var report = StudentPaymentReport.Create(
            student.Id, command.ConceptType, command.Detail, command.Amount, command.PaidOn,
            GradebookPolicy.InstitutionToday(now), now.UtcDateTime, command.Channel);

        if (command.Content is { Length: > 0 } content)
        {
            var fileName = command.FileName ?? "comprobante";
            var contentType = UploadedDocumentPolicy.Validate(fileName, content);
            var safeName = UploadedDocumentPolicy.SafeFileName(fileName);
            var key = await storage.SaveAsync(
                $"payment-reports/{student.Id}/{Guid.NewGuid():N}-{safeName}", content, contentType, safeName, ct);
            report.AttachReceipt(key, contentType, safeName, now.UtcDateTime);
        }

        var saved = await reports.AddAsync(report, ct);
        return PaymentReportMapping.ToDto(saved);
    }
}

public sealed class AttachPaymentReportReceiptCommandHandler(
    IStudentRepository students,
    IStudentPaymentReportRepository reports,
    IFileStorage storage,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task<StudentPaymentReportDto> Handle(AttachPaymentReportReceiptCommand command, CancellationToken ct = default)
    {
        var contentType = UploadedDocumentPolicy.Validate(command.FileName, command.Content);
        var safeName = UploadedDocumentPolicy.SafeFileName(command.FileName);
        var student = await students.FindByUserIdAsync(command.ActorUserId, ct);
        var current = await reports.FindByIdAsync(command.ReportId, ct);
        // Un informe ajeno "no existe" para el alumno.
        if (student is null || current is null || current.StudentId != student.Id)
            throw new KeyNotFoundException("Pago informado no encontrado.");
        if (current.IsVerified)
            throw new InvalidOperationException("El pago ya fue verificado por Tesorería: no se puede cambiar el comprobante.");

        var key = await storage.SaveAsync(
            $"payment-reports/{student.Id}/{Guid.NewGuid():N}-{safeName}", command.Content, contentType, safeName, ct);

        await unitOfWork.ExecuteInTransactionAsync(async transactionCt =>
        {
            var report = await reports.FindForUpdateAsync(command.ReportId, transactionCt)
                ?? throw new KeyNotFoundException("Pago informado no encontrado.");
            report.AttachReceipt(key, contentType, safeName, timeProvider.GetUtcNow().UtcDateTime);
            await unitOfWork.SaveChangesAsync(transactionCt);
            return true;
        }, ct);

        var saved = await reports.FindByIdAsync(command.ReportId, ct)
            ?? throw new KeyNotFoundException("Pago informado no encontrado.");
        return PaymentReportMapping.ToDto(saved);
    }
}

public sealed class GetMyPaymentReportsQueryHandler(IStudentRepository students, IStudentPaymentReportRepository reports)
{
    public async Task<IReadOnlyList<StudentPaymentReportDto>> Handle(GetMyPaymentReportsQuery query, CancellationToken ct = default)
    {
        var student = await students.FindByUserIdAsync(query.ActorUserId, ct);
        if (student is null) return [];
        return (await reports.GetByStudentAsync(student.Id, ct))
            .OrderByDescending(r => r.CreatedAt)
            .Select(PaymentReportMapping.ToDto)
            .ToList();
    }
}

public sealed class GetPaymentReportReceiptQueryHandler(
    IStudentRepository students,
    IStudentPaymentReportRepository reports,
    IFileStorage storage)
{
    public async Task<StoredFile> Handle(GetPaymentReportReceiptQuery query, CancellationToken ct = default)
    {
        var report = await reports.FindByIdAsync(query.ReportId, ct)
            ?? throw new KeyNotFoundException("Pago informado no encontrado.");
        if (!query.IsStaff)
        {
            var student = await students.FindByUserIdAsync(query.ActorUserId, ct);
            if (student is null || report.StudentId != student.Id)
                throw new KeyNotFoundException("Pago informado no encontrado.");
        }
        if (!report.HasReceipt)
            throw new KeyNotFoundException("El pago no tiene comprobante.");
        return await storage.ReadAsync(report.ReceiptStorageKey!, report.ReceiptContentType!, report.ReceiptFileName!, ct)
            ?? throw new KeyNotFoundException("No se encontró el comprobante.");
    }
}

public sealed class GetPaymentHistoryQueryHandler(
    IStudentPaymentReportRepository reports,
    ICertificateRequestRepository certificates)
{
    public async Task<IReadOnlyList<PaymentHistoryItemDto>> Handle(GetPaymentHistoryQuery query, CancellationToken ct = default)
    {
        var items = (await reports.GetAllAsync(ct)).Select(PaymentReportMapping.ToHistory)
            .Concat((await certificates.GetFeeRequestsAsync(ct)).Select(PaymentReportMapping.ToHistory));

        var terms = (query.Search ?? string.Empty)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Normalize).ToArray();
        if (terms.Length > 0)
            items = items.Where(item =>
            {
                var text = Normalize($"{item.StudentName} {item.Dni} {item.ConceptLabel} {item.Detail}");
                return terms.All(text.Contains);
            });

        return items.OrderByDescending(item => item.LastEventAt).ToList();
    }

    /// <summary>Minúsculas y sin tildes, para que "inscripcion" encuentre "Inscripción".</summary>
    private static string Normalize(string text)
    {
        var decomposed = text.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        return new string(decomposed.Where(ch =>
            System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
    }
}

public sealed class SetPaymentVerificationCommandHandler(
    IStudentPaymentReportRepository reports,
    ICertificateRequestRepository certificates,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task<PaymentHistoryItemDto> Handle(SetPaymentVerificationCommand command, CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        switch (command.Source)
        {
            case PaymentHistorySources.Report:
                await unitOfWork.ExecuteInTransactionAsync(async transactionCt =>
                {
                    var report = await reports.FindForUpdateAsync(command.Id, transactionCt)
                        ?? throw new KeyNotFoundException("Pago informado no encontrado.");
                    report.SetVerified(command.Verified, command.ActorUserId, now);
                    await unitOfWork.SaveChangesAsync(transactionCt);
                    return true;
                }, ct);
                var savedReport = await reports.FindByIdAsync(command.Id, ct)
                    ?? throw new KeyNotFoundException("Pago informado no encontrado.");
                return PaymentReportMapping.ToHistory(savedReport);

            case PaymentHistorySources.Certificate:
                await unitOfWork.ExecuteInTransactionAsync(async transactionCt =>
                {
                    var request = await certificates.FindForUpdateAsync(command.Id, transactionCt)
                        ?? throw new KeyNotFoundException("Solicitud de certificado no encontrada.");
                    request.SetPaymentVerified(command.Verified, command.ActorUserId, now);
                    await unitOfWork.SaveChangesAsync(transactionCt);
                    return true;
                }, ct);
                var savedRequest = (await certificates.GetFeeRequestsAsync(ct)).FirstOrDefault(c => c.Id == command.Id)
                    ?? throw new KeyNotFoundException("Solicitud de certificado no encontrada.");
                return PaymentReportMapping.ToHistory(savedRequest);

            default:
                throw new ArgumentException("Origen de pago desconocido.");
        }
    }
}

public sealed class RecordTreasuryPaymentCommandHandler(
    IStudentRepository students,
    IStudentPaymentReportRepository reports,
    TimeProvider timeProvider)
{
    public async Task<PaymentHistoryItemDto> Handle(RecordTreasuryPaymentCommand command, CancellationToken ct = default)
    {
        var student = await students.FindByIdAsync(command.StudentId, ct)
            ?? throw new KeyNotFoundException("No se encontró el alumno.");
        var now = timeProvider.GetUtcNow();
        var report = StudentPaymentReport.RecordByTreasury(
            student.Id, command.ConceptType, command.Detail, command.Amount, command.PaidOn, command.Channel,
            command.ActorUserId, GradebookPolicy.InstitutionToday(now), now.UtcDateTime);
        var saved = await reports.AddAsync(report, ct);
        var reloaded = await reports.FindByIdAsync(saved.Id, ct)
            ?? throw new KeyNotFoundException("Pago no encontrado.");
        return PaymentReportMapping.ToHistory(reloaded);
    }
}

public sealed class GetInstitutionPaymentAccountsQueryHandler(IInstitutionPaymentAccountRepository accounts)
{
    public async Task<IReadOnlyList<InstitutionPaymentAccountDto>> Handle(GetInstitutionPaymentAccountsQuery query, CancellationToken ct = default)
        => (await accounts.GetAllAsync(!query.IncludeInactive, ct)).Select(PaymentReportMapping.ToDto).ToList();
}

public sealed class SaveInstitutionPaymentAccountCommandHandler(
    IInstitutionPaymentAccountRepository accounts,
    TimeProvider timeProvider)
{
    public async Task<InstitutionPaymentAccountDto> Handle(SaveInstitutionPaymentAccountCommand command, CancellationToken ct = default)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        if (command.Id is null)
        {
            var created = InstitutionPaymentAccount.Create(
                command.Label, command.Holder, command.Bank, command.Alias, command.Cbu, command.Notes, now);
            created.IsActive = command.IsActive;
            return PaymentReportMapping.ToDto(await accounts.AddAsync(created, ct));
        }
        var account = await accounts.FindByIdAsync(command.Id.Value, ct)
            ?? throw new KeyNotFoundException("No se encontró la cuenta.");
        account.Update(command.Label, command.Holder, command.Bank, command.Alias, command.Cbu, command.Notes, command.IsActive, now);
        await accounts.SaveChangesAsync(ct);
        return PaymentReportMapping.ToDto(account);
    }
}

using AcademiaDigital.Application.Interfaces;
using AcademiaDigital.Domain.Interfaces.Repositories;
using AcademiaDigital.Domain.Services;

namespace AcademiaDigital.Application.UseCases.Certificates;

// Comprobante del pago del arancel de un certificado (opcional). Lo adjunta el alumno dueño de la
// solicitud mientras está pendiente; lo descargan él y Administración al revisarla.

public sealed record AttachCertificatePaymentReceiptCommand(long RequestId, long ActorUserId, string FileName, byte[] Content);

public sealed record GetCertificatePaymentReceiptQuery(long RequestId, long ActorUserId, bool IsStaff);

public sealed class AttachCertificatePaymentReceiptCommandHandler(
    ICertificateRequestRepository requests,
    IFileStorage storage,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public async Task<CertificateRequestDto> Handle(AttachCertificatePaymentReceiptCommand command, CancellationToken ct = default)
    {
        // El tipo sale del contenido, no de la extensión: PDF, JPG o PNG de hasta 5 MB.
        var contentType = UploadedDocumentPolicy.Validate(command.FileName, command.Content);
        var safeName = UploadedDocumentPolicy.SafeFileName(command.FileName);

        // Se valida antes de guardar el archivo, para no dejar archivos huérfanos de solicitudes ajenas.
        var current = await requests.FindByIdAsync(command.RequestId, ct);
        if (current is null || current.UserId != command.ActorUserId)
            throw new KeyNotFoundException("Solicitud de certificado no encontrada.");

        var key = await storage.SaveAsync(
            $"certificate-requests/{command.RequestId}/payment-receipt/{Guid.NewGuid():N}-{safeName}",
            command.Content, contentType, safeName, ct);

        await unitOfWork.ExecuteInTransactionAsync(async transactionCt =>
        {
            // Con la fila bloqueada se revalida estado y tipo (la solicitud pudo revisarse mientras tanto).
            var request = await requests.FindForUpdateAsync(command.RequestId, transactionCt)
                ?? throw new KeyNotFoundException("Solicitud de certificado no encontrada.");
            request.AttachPaymentReceipt(key, contentType, command.FileName, timeProvider.GetUtcNow().UtcDateTime);
            await unitOfWork.SaveChangesAsync(transactionCt);
            return true;
        }, ct);

        var saved = await requests.FindByIdAsync(command.RequestId, ct)
            ?? throw new KeyNotFoundException("Solicitud de certificado no encontrada.");
        return GetCertificateRequestsUseCase.Map(saved);
    }
}

public sealed class GetCertificatePaymentReceiptQueryHandler(ICertificateRequestRepository requests, IFileStorage storage)
{
    public async Task<StoredFile> Handle(GetCertificatePaymentReceiptQuery query, CancellationToken ct = default)
    {
        var request = await requests.FindByIdAsync(query.RequestId, ct);
        // Para quien no es dueño ni Administración, la solicitud "no existe" (no se revela).
        if (request is null || (!query.IsStaff && request.UserId != query.ActorUserId))
            throw new KeyNotFoundException("Solicitud de certificado no encontrada.");
        if (!request.HasPaymentReceipt)
            throw new KeyNotFoundException("La solicitud no tiene comprobante de pago.");

        return await storage.ReadAsync(request.PaymentReceiptStorageKey!, request.PaymentReceiptContentType!, request.PaymentReceiptFileName!, ct)
            ?? throw new KeyNotFoundException("No se encontró el comprobante de pago.");
    }
}

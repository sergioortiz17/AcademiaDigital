using System.Text.Json.Serialization;

namespace AcademiaDigital.Domain.Entities;

/// <summary>
/// Pago que informa el alumno (cooperadora, cuota, certificado, etc.), con su comprobante si lo tiene.
/// Tesorería lo ve en el histórico y lo marca como verificado cuando confirma que el dinero llegó.
/// No toca las cuotas de Finanzas: es la constancia de lo que el alumno dice haber pagado.
/// </summary>
public class StudentPaymentReport
{
    public const decimal MaximumAmount = 99_999_999.99m;
    public const int MaximumDetailLength = 200;

    public long Id { get; set; }
    public long StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public PaymentConceptType ConceptType { get; set; }
    /// <summary>Aclaración del alumno (obligatoria si el concepto es «Otro»).</summary>
    public string? Detail { get; set; }
    public decimal Amount { get; set; }
    /// <summary>Día en que el alumno dice haber pagado.</summary>
    public DateOnly PaidOn { get; set; }
    /// <summary>Cómo pagó: transferencia o efectivo.</summary>
    public PaymentChannel Channel { get; set; } = PaymentChannel.Transfer;
    public DateTime CreatedAt { get; set; }
    /// <summary>Si lo registró Tesorería (por ejemplo, un cobro en efectivo), quién fue. Null si lo informó el alumno.</summary>
    public long? CreatedByUserId { get; set; }
    public User? CreatedByUser { get; set; }

    public string? ReceiptStorageKey { get; set; }
    public string? ReceiptContentType { get; set; }
    public string? ReceiptFileName { get; set; }
    public DateTime? ReceiptUploadedAt { get; set; }

    public DateTime? VerifiedAt { get; set; }
    public long? VerifiedByUserId { get; set; }
    public User? VerifiedByUser { get; set; }

    public bool HasReceipt => ReceiptStorageKey is not null;
    public bool IsVerified => VerifiedAt is not null;
    public bool RecordedByTreasury => CreatedByUserId is not null;

    /// <summary>Crea el informe validando importe, fecha y aclaración. «Hoy» es el día de la institución.</summary>
    public static StudentPaymentReport Create(
        long studentId, PaymentConceptType conceptType, string? detail, decimal amount, DateOnly paidOn,
        DateOnly institutionToday, DateTime nowUtc, PaymentChannel channel = PaymentChannel.Transfer)
    {
        if (!Enum.IsDefined(channel))
            throw new ArgumentException("Elija cómo pagó.");
        if (!Enum.IsDefined(conceptType))
            throw new ArgumentException("Elija el concepto del pago.");
        var cleanDetail = string.IsNullOrWhiteSpace(detail) ? null : detail.Trim();
        if (conceptType == PaymentConceptType.Other && cleanDetail is null)
            throw new ArgumentException("Indique qué pagó cuando el concepto es «Otro».");
        if (cleanDetail is { Length: > MaximumDetailLength })
            throw new ArgumentException($"La aclaración admite hasta {MaximumDetailLength} caracteres.");
        if (amount <= 0 || amount > MaximumAmount)
            throw new ArgumentException("El importe tiene que ser mayor que cero.");
        if (decimal.Round(amount, 2) != amount)
            throw new ArgumentException("El importe admite hasta dos decimales.");
        if (paidOn > institutionToday)
            throw new ArgumentException("La fecha del pago no puede ser posterior a hoy.");
        if (paidOn < institutionToday.AddYears(-1))
            throw new ArgumentException("La fecha del pago no puede tener más de un año.");

        return new StudentPaymentReport
        {
            StudentId = studentId,
            ConceptType = conceptType,
            Detail = cleanDetail,
            Amount = amount,
            PaidOn = paidOn,
            Channel = channel,
            CreatedAt = nowUtc
        };
    }

    /// <summary>
    /// Cobro que registra Tesorería (por ejemplo, efectivo en ventanilla): queda verificado en el
    /// momento por quien lo cargó, y el alumno lo ve en Mis pagos.
    /// </summary>
    public static StudentPaymentReport RecordByTreasury(
        long studentId, PaymentConceptType conceptType, string? detail, decimal amount, DateOnly paidOn,
        PaymentChannel channel, long actorUserId, DateOnly institutionToday, DateTime nowUtc)
    {
        var report = Create(studentId, conceptType, detail, amount, paidOn, institutionToday, nowUtc, channel);
        report.CreatedByUserId = actorUserId;
        report.VerifiedAt = nowUtc;
        report.VerifiedByUserId = actorUserId;
        return report;
    }

    /// <summary>Adjunta (o reemplaza) el comprobante. Un pago ya verificado no se modifica.</summary>
    public void AttachReceipt(string storageKey, string contentType, string fileName, DateTime nowUtc)
    {
        if (IsVerified)
            throw new InvalidOperationException("El pago ya fue verificado por Tesorería: no se puede cambiar el comprobante.");
        ReceiptStorageKey = storageKey;
        ReceiptContentType = contentType;
        ReceiptFileName = fileName;
        ReceiptUploadedAt = nowUtc;
    }

    /// <summary>Marca o desmarca la verificación de Tesorería (el dinero y el comprobante llegaron).</summary>
    public void SetVerified(bool verified, long actorUserId, DateTime nowUtc)
    {
        if (verified == IsVerified) return;
        VerifiedAt = verified ? nowUtc : null;
        VerifiedByUserId = verified ? actorUserId : null;
    }
}

/// <summary>Medio con el que se pagó.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PaymentChannel
{
    Transfer = 1,
    Cash = 2
}

/// <summary>Concepto de un pago informado por el alumno.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PaymentConceptType
{
    Cooperadora = 1,
    Installment = 2,
    Certificate = 3,
    Enrollment = 4,
    Other = 5
}

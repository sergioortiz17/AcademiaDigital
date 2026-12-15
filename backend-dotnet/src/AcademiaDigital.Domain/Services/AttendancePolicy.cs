using AcademiaDigital.Domain.Entities;

namespace AcademiaDigital.Domain.Services;

public sealed record AttendanceMeasure(
    decimal EarnedUnits,
    decimal PossibleUnits,
    decimal? Percentage,
    bool IsAtRisk);

public sealed class AttendancePolicy
{
    public static readonly TimeSpan DefaultEditWindow = TimeSpan.FromHours(48);

    /// <summary>Tardanzas que valen una inasistencia si el docente no configuró su regla.</summary>
    public const int DefaultLatesPerAbsence = 2;
    public static readonly IReadOnlyList<int> AllowedLatesPerAbsence = [2, 3];

    public static void EnsureValidLatesPerAbsence(int latesPerAbsence)
    {
        if (!AllowedLatesPerAbsence.Contains(latesPerAbsence))
            throw new ArgumentException("La regla de tardanzas admite 2 o 3 tardanzas por inasistencia.");
    }

    public DateTime EnsureCanCreateSession(
        CourseSection position,
        DateOnly sessionDate,
        TimeOnly? startTime,
        TimeOnly? endTime,
        AttendanceScope scope,
        int units,
        DateTime nowUtc)
    {
        if (!position.IsActive || position.DivisionId is null)
            throw new InvalidOperationException("La asistencia requiere un cargo docente activo con una comisión.");
        if (sessionDate.Year != position.AcademicYear)
            throw new ArgumentException("La fecha de la clase debe pertenecer al año académico del cargo docente.");
        if (sessionDate > DateOnly.FromDateTime(nowUtc))
            throw new ArgumentException("No se pueden crear clases de asistencia en el futuro.");
        if (units is < 1 or > 12)
            throw new ArgumentException("Las unidades de asistencia deben estar entre 1 y 12.");

        if (scope == AttendanceScope.ClassHour)
        {
            if (!startTime.HasValue || !endTime.HasValue || endTime <= startTime)
                throw new ArgumentException("La asistencia por hora de clase requiere una hora de inicio y de fin válidas.");
        }
        else if (startTime.HasValue || endTime.HasValue || units != 1)
        {
            throw new ArgumentException("La asistencia de jornada completa no acepta horarios y siempre usa una unidad.");
        }

        var occurrenceEnd = sessionDate.ToDateTime(
            scope == AttendanceScope.ClassHour ? endTime!.Value : TimeOnly.MaxValue,
            DateTimeKind.Utc);
        return occurrenceEnd.Add(DefaultEditWindow);
    }

    /// <summary>
    /// Un día cerrado no se edita (Administración lo reabre con motivo). La ventana de 48 horas
    /// vale para el docente; Administración puede corregir un día abierto en cualquier momento.
    /// </summary>
    public void EnsureEditable(AttendanceSession session, DateTime nowUtc, bool isAdministration = false)
    {
        if (session.Status != AttendanceSessionStatus.Open)
            throw new InvalidOperationException("La clase de asistencia está cerrada.");
        if (!isAdministration && !session.IsAdministrativelyReopened && nowUtc > session.EditDeadlineUtc)
            throw new InvalidOperationException("La ventana de edición de asistencia de 48 horas ha expirado.");
    }

    public void EnsureCanClose(AttendanceSession session)
    {
        if (session.Status != AttendanceSessionStatus.Open)
            throw new InvalidOperationException("La clase de asistencia ya está cerrada.");
    }

    public void EnsureCanReopen(AttendanceSession session, string reason)
    {
        if (session.Status != AttendanceSessionStatus.Closed)
            throw new InvalidOperationException("Solo una clase de asistencia cerrada puede reabrirse.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3)
            throw new ArgumentException("Se requiere un motivo de reapertura de al menos tres caracteres.");
    }

    public void EnsureRecordStatusCanBeLoaded(AttendanceRecordStatus status)
    {
        if (!Enum.IsDefined(status) || status == AttendanceRecordStatus.Justified)
            throw new ArgumentException("La carga masiva de asistencia acepta Presente, Tarde o Ausente; Justificado requiere una justificación auditada.");
    }

    public void EnsureCanJustify(AttendanceRecord record, string category, string reason, string? evidenceUrl)
    {
        if (record.Status is not AttendanceRecordStatus.Absent and not AttendanceRecordStatus.Late)
            throw new InvalidOperationException("Solo una ausencia o una llegada tarde pueden justificarse.");
        if (string.IsNullOrWhiteSpace(category))
            throw new ArgumentException("La categoría de justificación es obligatoria.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 3)
            throw new ArgumentException("El motivo de la justificación debe contener al menos tres caracteres.");
        if (!string.IsNullOrWhiteSpace(evidenceUrl)
            && !Uri.TryCreate(evidenceUrl, UriKind.Absolute, out var uri))
            throw new ArgumentException("La URL de evidencia debe ser absoluta.");
        if (!string.IsNullOrWhiteSpace(evidenceUrl)
            && !evidenceUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            && !evidenceUrl.StartsWith("storage://", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("La URL de evidencia debe usar HTTPS o una clave de almacenamiento.");
    }

    /// <summary>
    /// Porcentaje de asistencia. Presente y tarde cuentan la clase; justificada no entra en la cuenta.
    /// Cada grupo completo de N tardanzas resta una clase, donde N es la regla vigente en la fecha de
    /// la clase (las tardanzas que no completan un grupo no restan). Si la regla cambia, las tardanzas
    /// de cada tramo se agrupan por separado.
    /// </summary>
    public AttendanceMeasure Calculate(
        IEnumerable<(AttendanceRecordStatus Status, int Units, DateOnly Date)> records,
        IReadOnlyCollection<(DateOnly EffectiveFrom, int LatesPerAbsence)> rules,
        decimal? minimumAttendancePercentage)
    {
        decimal earned = 0;
        decimal possible = 0;
        var lateUnitsByRule = new Dictionary<(DateOnly? From, int N), int>();
        foreach (var (status, units, date) in records)
        {
            if (status == AttendanceRecordStatus.Justified) continue;
            possible += units;
            if (status is AttendanceRecordStatus.Present or AttendanceRecordStatus.Late) earned += units;
            if (status != AttendanceRecordStatus.Late) continue;
            var segment = RuleSegment(date, rules);
            lateUnitsByRule[segment] = lateUnitsByRule.GetValueOrDefault(segment) + units;
        }
        foreach (var ((_, n), lateUnits) in lateUnitsByRule) earned -= lateUnits / n;

        decimal? percentage = possible == 0 ? null : Math.Round(earned / possible * 100m, 2);
        return new AttendanceMeasure(
            earned,
            possible,
            percentage,
            percentage < minimumAttendancePercentage);
    }

    private static (DateOnly? From, int N) RuleSegment(DateOnly date, IEnumerable<(DateOnly EffectiveFrom, int LatesPerAbsence)> rules)
    {
        var rule = rules.Where(item => item.EffectiveFrom <= date).OrderByDescending(item => item.EffectiveFrom).FirstOrDefault();
        return rule == default ? (null, DefaultLatesPerAbsence) : (rule.EffectiveFrom, rule.LatesPerAbsence);
    }
}

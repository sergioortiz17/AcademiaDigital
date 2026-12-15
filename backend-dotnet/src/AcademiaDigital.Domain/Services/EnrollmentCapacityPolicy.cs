using AcademiaDigital.Domain.Entities;

namespace AcademiaDigital.Domain.Services;

public sealed class EnrollmentCapacityPolicy
{
    public const string MorningShift = "Mañana";
    /// <summary>Turno que ya no se ofrece: solo se conserva para leer datos viejos.</summary>
    public const string AfternoonShift = "Tarde";
    public const string EveningShift = "Noche";

    public void EnsureValidShift(string shift)
    {
        if (shift == AfternoonShift)
            throw new ArgumentException($"El turno {AfternoonShift} ya no se ofrece. Valores válidos: {MorningShift}, {EveningShift}.");
        if (shift is not MorningShift and not EveningShift)
            throw new ArgumentException(
                $"Turno '{shift}' no válido. Valores válidos: {MorningShift}, {EveningShift}.");
    }

    public void EnsureValidQuotas(int morning, int afternoon, int evening)
    {
        if (morning < 0 || afternoon < 0 || evening < 0)
            throw new ArgumentOutOfRangeException(nameof(morning), "Los cupos de inscripción no pueden ser negativos.");
        if (afternoon > 0)
            throw new ArgumentException($"El turno {AfternoonShift} ya no se ofrece: sus cupos deben ser 0.");
    }

    public void EnsureVacancy(
        EnrollmentPeriod period,
        (int Morning, int Afternoon, int Evening) enrolled,
        string shift)
    {
        EnsureValidShift(shift);

        var (quota, occupied) = shift switch
        {
            MorningShift => (period.QuotasMorning, enrolled.Morning),
            AfternoonShift => (period.QuotasAfternoon, enrolled.Afternoon),
            EveningShift => (period.QuotasEvening, enrolled.Evening),
            _ => throw new InvalidOperationException("Turno de inscripción no soportado.")
        };

        if (occupied >= quota)
            throw new InvalidOperationException($"No hay vacantes disponibles para el turno '{shift}'.");
    }

    public void EnsureQuotasCoverCurrentEnrollment(
        (int Morning, int Afternoon, int Evening) enrolled,
        int morning,
        int afternoon,
        int evening)
    {
        EnsureValidQuotas(morning, afternoon, evening);

        if (morning < enrolled.Morning || afternoon < enrolled.Afternoon || evening < enrolled.Evening)
            throw new InvalidOperationException("Los cupos de inscripción no pueden ser menores que la ocupación actual.");
    }
}

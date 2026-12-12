using AcademiaDigital.Domain.Entities;

namespace AcademiaDigital.Domain.Services;

public sealed class TeacherProfilePolicy
{
    public string NormalizeEmployeeNumber(string employeeNumber)
    {
        if (string.IsNullOrWhiteSpace(employeeNumber))
            throw new ArgumentException("El número de legajo es obligatorio.");
        if (IsPlaceholder(employeeNumber))
            throw new ArgumentException("El legajo parece un texto de plantilla (por ejemplo \"N°_LEGAJO_LABORAL_DOCENTE\"). Cargue el número real.");

        return employeeNumber.Trim().ToUpperInvariant();
    }

    /// <summary>Texto de plantilla sin completar, como "N°_LEGAJO_LABORAL_DOCENTE .....".</summary>
    public static bool IsPlaceholder(string employeeNumber)
    {
        var text = employeeNumber.Trim().ToUpperInvariant();
        return text.Contains("LEGAJO") || text.Contains("...") || text.Contains("N°_") || text.Contains("Nº_");
    }

    public void ValidateHireDate(DateTime hireDate, DateTime now)
    {
        if (hireDate.Date > now.Date)
            throw new ArgumentException("La fecha de ingreso no puede ser futura.");
    }

    public void Deactivate(Teacher teacher, long actorUserId, string? reason, DateTime now)
    {
        if (!teacher.IsActive)
            return;

        teacher.IsActive = false;
        teacher.DeactivatedAt = now;
        teacher.DeactivatedByUserId = actorUserId;
        teacher.DeactivationReason = string.IsNullOrWhiteSpace(reason)
            ? "Administrative deactivation."
            : reason.Trim();
    }
}

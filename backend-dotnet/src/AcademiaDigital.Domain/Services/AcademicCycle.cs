namespace AcademiaDigital.Domain.Services;

/// <summary>
/// Ciclo lectivo: del 1 de enero al 31 de marzo del año siguiente (por las mesas de febrero y marzo).
/// Evita cargar comisiones, cursos o notas de años viejos (por ejemplo, 2015) por error de tipeo.
/// </summary>
public static class AcademicCycle
{
    /// <summary>Último día del ciclo: 31/03 del año siguiente.</summary>
    public static DateOnly End(int academicYear) => new(academicYear + 1, 3, 31);

    public static bool IsOpen(int academicYear, DateOnly today) => today <= End(academicYear);

    /// <summary>
    /// Años que se pueden dar de alta: el ciclo en curso, el anterior mientras siga abierto
    /// (hasta el 31/03) y el próximo, para preparar la cursada.
    /// </summary>
    public static (int Min, int Max) AllowedYears(DateOnly today)
        => (IsOpen(today.Year - 1, today) ? today.Year - 1 : today.Year, today.Year + 1);

    public static void EnsureYearAllowed(int academicYear, DateOnly today)
    {
        var (min, max) = AllowedYears(today);
        if (academicYear < min || academicYear > max)
            throw new ArgumentException(min == max - 1
                ? $"El año lectivo debe ser {min} o {max}."
                : $"El año lectivo debe estar entre {min} y {max}.");
    }

    public static void EnsureOpen(int academicYear, DateOnly today)
    {
        if (!IsOpen(academicYear, today))
            throw new InvalidOperationException(
                $"El ciclo lectivo {academicYear} cerró el {End(academicYear):dd/MM/yyyy}: ya no se pueden cargar ni modificar notas de ese año.");
    }
}

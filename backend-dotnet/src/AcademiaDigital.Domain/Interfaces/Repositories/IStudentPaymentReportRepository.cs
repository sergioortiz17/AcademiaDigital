using AcademiaDigital.Domain.Entities;

namespace AcademiaDigital.Domain.Interfaces.Repositories;

/// <summary>Pagos que informan los alumnos (con su comprobante y la verificación de Tesorería).</summary>
public interface IStudentPaymentReportRepository
{
    Task<StudentPaymentReport> AddAsync(StudentPaymentReport report, CancellationToken ct = default);
    /// <summary>Con alumno, usuario y quien verificó, sin seguimiento.</summary>
    Task<StudentPaymentReport?> FindByIdAsync(long id, CancellationToken ct = default);
    /// <summary>Bloquea la fila para modificarla dentro de una transacción.</summary>
    Task<StudentPaymentReport?> FindForUpdateAsync(long id, CancellationToken ct = default);
    Task<List<StudentPaymentReport>> GetByStudentAsync(long studentId, CancellationToken ct = default);
    /// <summary>Todos, con alumno, usuario y quien verificó (para el histórico de Tesorería).</summary>
    Task<List<StudentPaymentReport>> GetAllAsync(CancellationToken ct = default);
}

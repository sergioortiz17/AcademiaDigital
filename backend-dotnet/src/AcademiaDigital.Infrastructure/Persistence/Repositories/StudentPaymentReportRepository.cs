using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;

namespace AcademiaDigital.Infrastructure.Persistence.Repositories;

public class StudentPaymentReportRepository(AppDbContext db) : IStudentPaymentReportRepository
{
    public async Task<StudentPaymentReport> AddAsync(StudentPaymentReport report, CancellationToken ct = default)
    {
        db.StudentPaymentReports.Add(report);
        await db.SaveChangesAsync(ct);
        return report;
    }

    public async Task<StudentPaymentReport?> FindByIdAsync(long id, CancellationToken ct = default)
        => await WithPeople().FirstOrDefaultAsync(r => r.Id == id, ct);

    public async Task<StudentPaymentReport?> FindForUpdateAsync(long id, CancellationToken ct = default)
        => await db.StudentPaymentReports
            .FromSqlInterpolated($"SELECT * FROM \"StudentPaymentReports\" WHERE id = {id} FOR UPDATE")
            .SingleOrDefaultAsync(ct);

    public async Task<List<StudentPaymentReport>> GetByStudentAsync(long studentId, CancellationToken ct = default)
        => await db.StudentPaymentReports.AsNoTracking()
            .Where(r => r.StudentId == studentId)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(ct);

    public async Task<List<StudentPaymentReport>> GetAllAsync(CancellationToken ct = default)
        => await WithPeople().ToListAsync(ct);

    private IQueryable<StudentPaymentReport> WithPeople()
        => db.StudentPaymentReports.AsNoTracking()
            .Include(r => r.Student).ThenInclude(s => s.User)
            .Include(r => r.CreatedByUser)
            .Include(r => r.VerifiedByUser);
}

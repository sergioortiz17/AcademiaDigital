using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Interfaces.Repositories;
using Microsoft.EntityFrameworkCore;

namespace AcademiaDigital.Infrastructure.Persistence.Repositories;

public class InstitutionPaymentAccountRepository(AppDbContext db) : IInstitutionPaymentAccountRepository
{
    public async Task<List<InstitutionPaymentAccount>> GetAllAsync(bool onlyActive, CancellationToken ct = default)
        => await db.InstitutionPaymentAccounts.AsNoTracking()
            .Where(a => !onlyActive || a.IsActive)
            .OrderByDescending(a => a.IsActive).ThenBy(a => a.Label).ThenBy(a => a.Id)
            .ToListAsync(ct);

    public async Task<InstitutionPaymentAccount?> FindByIdAsync(long id, CancellationToken ct = default)
        => await db.InstitutionPaymentAccounts.FirstOrDefaultAsync(a => a.Id == id, ct);

    public async Task<InstitutionPaymentAccount> AddAsync(InstitutionPaymentAccount account, CancellationToken ct = default)
    {
        db.InstitutionPaymentAccounts.Add(account);
        await db.SaveChangesAsync(ct);
        return account;
    }

    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);
}

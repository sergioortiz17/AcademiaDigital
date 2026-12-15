using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Enums;
using AcademiaDigital.Domain.Exceptions;
using AcademiaDigital.Domain.Interfaces.Repositories;
using AcademiaDigital.Domain.Interfaces.Services;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AcademiaDigital.Infrastructure.Persistence.Repositories;

public class UserRepository(AppDbContext db, IPasswordHasher passwordHasher) : IUserRepository
{
    public async Task<User?> FindByIdAsync(long id, CancellationToken ct = default)
        => await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);

    // El correo no distingue mayúsculas de minúsculas ("claU@..." es la misma cuenta que "clau@...").
    public async Task<User?> FindByEmailAsync(string email, CancellationToken ct = default)
    {
        var normalized = email.Trim().ToLowerInvariant();
        return await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email.ToLower() == normalized, ct);
    }

    public async Task<User?> FindByDniAsync(string dni, CancellationToken ct = default)
        => await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Dni == dni.Trim(), ct);

    public async Task<User?> AuthenticateAsync(string email, string password, CancellationToken ct = default)
    {
        var normalized = email.Trim().ToLowerInvariant();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == normalized, ct);
        if (user is null) return null;
        return passwordHasher.Verify(password, user.Password) ? user : null;
    }

    public async Task<User> CreateAsync(string email, string username, string lastName, string password, string dni, UserRole role = UserRole.Alumno, CancellationToken ct = default)
    {
        var user = new User
        {
            Email = email.Trim(),
            Username = username.Trim(),
            LastName = lastName.Trim(),
            Password = passwordHasher.Hash(password),
            Dni = dni.Trim(),
            IsActive = true,
            DateJoined = DateTime.UtcNow,
            Role = role
        };

        db.Users.Add(user);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex, "email"))
        {
            throw new EmailAlreadyExistsException();
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex, "dni"))
        {
            throw new DniAlreadyExistsException();
        }

        return user;
    }

    public async Task<User> RecordFailedLoginAsync(long userId, int maxAttempts, TimeSpan lockoutDuration, CancellationToken ct = default)
    {
        var user = await db.Users.FindAsync([userId], ct)
            ?? throw new UserNotFoundException(userId);

        user.FailedLoginAttempts++;

        if (user.FailedLoginAttempts >= maxAttempts)
            user.LockedUntil = DateTime.UtcNow.Add(lockoutDuration);

        await db.SaveChangesAsync(ct);
        return user;
    }

    public async Task ResetLoginFailuresAsync(long userId, CancellationToken ct = default)
    {
        var user = await db.Users.FindAsync([userId], ct)
            ?? throw new UserNotFoundException(userId);

        user.FailedLoginAttempts = 0;
        user.LockedUntil = null;
        await db.SaveChangesAsync(ct);
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException ex, string column)
    {
        var message = ex.InnerException?.Message ?? ex.Message;
        var isUniqueViolation = ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
            || message.Contains("duplicate", StringComparison.OrdinalIgnoreCase)
            || message.Contains("duplicada", StringComparison.OrdinalIgnoreCase)
            || message.Contains("unique", StringComparison.OrdinalIgnoreCase);

        return isUniqueViolation
            && (message.Contains(column, StringComparison.OrdinalIgnoreCase)
                || message.Contains($"IX_Users_{column}", StringComparison.OrdinalIgnoreCase));
    }

    public async Task<User> UpdateAsync(User user, CancellationToken ct = default)
    {
        db.Users.Update(user);
        await db.SaveChangesAsync(ct);
        return user;
    }

    public async Task UpdatePasswordAsync(long userId, string hashedPassword, CancellationToken ct = default)
    {
        var user = await db.Users.FindAsync([userId], ct)
            ?? throw new UserNotFoundException(userId);
        user.Password = hashedPassword;
        await db.SaveChangesAsync(ct);
    }

    public async Task<(List<User> Users, int Total)> GetAllAsync(string? search, UserRole? role, int skip, int take, int? careerId = null, CancellationToken ct = default)
    {
        // Gestión de Usuarios muestra solo cuentas dadas de alta; las pendientes están en "Aspirantes".
        var query = db.Users.AsNoTracking().Where(u => u.RegistrationStatus == RegistrationStatus.Approved);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(u =>
                u.Email.ToLower().Contains(term) ||
                (u.Dni != null && u.Dni.ToLower().Contains(term)));
        }

        if (role.HasValue)
            query = query.Where(u => u.Role == role.Value);

        // La carrera solo aplica a alumnos: con carrera elegida no aparecen docentes ni personal de gestión.
        if (careerId.HasValue)
            query = query.Where(u => u.Role == UserRole.Alumno && db.StudentCareers.Any(sc =>
                sc.IsActive && sc.CareerId == careerId.Value && sc.Student.UserId == u.Id));

        var total = await query.CountAsync(ct);
        var users = await query
            .OrderByDescending(u => u.DateJoined)
            .Skip(skip)
            .Take(take)
            .ToListAsync(ct);

        return (users, total);
    }

    public async Task<User> UpdateRoleAsync(long userId, UserRole newRole, CancellationToken ct = default)
    {
        var user = await db.Users.FindAsync([userId], ct)
            ?? throw new UserNotFoundException(userId);
        user.Role = newRole;
        await db.SaveChangesAsync(ct);
        return user;
    }

    public async Task<User> UpdateActiveStatusAsync(long userId, bool isActive, CancellationToken ct = default)
    {
        var user = await db.Users.FindAsync([userId], ct)
            ?? throw new UserNotFoundException(userId);

        user.IsActive = isActive;
        if (!isActive)
            user.LockedUntil = null;

        await db.SaveChangesAsync(ct);
        return user;
    }

    public async Task<(List<ApplicantRow> Rows, int Total)> GetApplicantsAsync(ApplicantQuery q, CancellationToken ct = default)
    {
        var query = db.Users.AsNoTracking().Where(u => u.RegistrationStatus == q.Status);

        if (q.Status == RegistrationStatus.Approved)
        {
            // Dados de alta desde la sección Aspirantes: los aprobados por el registro público.
            query = query.Where(u => u.ApprovedAt != null);
            if (q.ApprovedSince is DateTime since)
                query = query.Where(u => u.ApprovedAt >= since);
        }

        if (q.Role.HasValue)
            query = query.Where(u => u.Role == q.Role.Value);

        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var term = q.Search.Trim().ToLower();
            query = query.Where(u =>
                u.Email.ToLower().Contains(term) ||
                u.Username.ToLower().Contains(term) ||
                (u.LastName != null && u.LastName.ToLower().Contains(term)) ||
                (u.Dni != null && u.Dni.Contains(term)));
        }

        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(u => u.DateJoined)
            .Skip(q.Skip)
            .Take(q.Take)
            .Select(u => new
            {
                User = u,
                CareerName = db.Students.Where(s => s.UserId == u.Id).Select(s => s.Career.Name).FirstOrDefault()
            })
            .ToListAsync(ct);

        return (rows.Select(r => new ApplicantRow(r.User, r.CareerName)).ToList(), total);
    }

    public async Task<List<User>> ApproveRegistrationsAsync(
        IReadOnlyCollection<long> userIds, long approvedByUserId, DateTime approvedAt, CancellationToken ct = default)
    {
        var users = await db.Users
            .Where(u => userIds.Contains(u.Id) && u.RegistrationStatus == RegistrationStatus.Pending)
            .ToListAsync(ct);

        foreach (var user in users)
        {
            user.RegistrationStatus = RegistrationStatus.Approved;
            user.ApprovedAt = approvedAt;
            user.ApprovedByUserId = approvedByUserId;
        }

        await db.SaveChangesAsync(ct);
        return users;
    }

    public async Task DeleteAsync(long userId, CancellationToken ct = default)
    {
        var user = await db.Users.FindAsync([userId], ct)
            ?? throw new UserNotFoundException(userId);
        db.Users.Remove(user);
        await db.SaveChangesAsync(ct);
    }
}

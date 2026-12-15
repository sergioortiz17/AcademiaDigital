using AcademiaDigital.Application.Dtos;
using AcademiaDigital.Application.Services;
using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Services;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AcademiaDigital.Infrastructure.Services;

public sealed class StudentManagementService(Persistence.AppDbContext db) : IStudentManagementService
{
    // Fuente única de verdad para los turnos: las constantes de dominio de EnrollmentCapacityPolicy
    // (Mañana/Noche; Tarde ya no se ofrece). Antes acá había una lista propia en inglés,
    // que nunca coincidía con Enrollment.Shift (español): se unifica a español.
    private static readonly string[] Shifts =
        [EnrollmentCapacityPolicy.MorningShift, EnrollmentCapacityPolicy.EveningShift];
    private static readonly string[] ContentTypes = ["application/pdf", "image/jpeg", "image/png"];

    public async Task<PagedResult<StudentListItemDto>> SearchStudentsAsync(string? search, int? careerId,
        StudentStatus? status, int? academicYear, int? commissionId, int page, int pageSize, CancellationToken ct)
    {
        ValidatePage(ref page, ref pageSize);
        // Solo cuentas con rol de alumno: una docente con una ficha de alumno vieja no se lista
        // ni se puede asignar a un curso como alumna.
        var query = db.Students.AsNoTracking().Include(x => x.User).Include(x => x.Career)
            .Where(x => x.User.Role == AcademiaDigital.Domain.Enums.UserRole.Alumno).AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => (x.User.Dni != null && x.User.Dni.Contains(term)) ||
                x.User.Username.Contains(term) || x.User.LastName.Contains(term) ||
                (x.User.Username + " " + x.User.LastName).Contains(term));
        }
        if (careerId.HasValue) query = query.Where(x => db.StudentCareers.Any(sc => sc.StudentId == x.Id &&
            sc.CareerId == careerId && sc.IsActive));
        if (status.HasValue) query = query.Where(x => x.Status == status);
        if (academicYear.HasValue)
            query = query.Where(x => db.StudentAcademicAssignments.Any(a => a.StudentId == x.Id && a.AcademicYear == academicYear));
        if (commissionId.HasValue)
            query = query.Where(x => db.StudentAcademicAssignments.Any(a => a.StudentId == x.Id && a.DivisionId == commissionId));

        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(x => x.User.LastName).ThenBy(x => x.User.Username)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var ids = rows.Select(x => x.Id).ToList();
        var assignments = await db.StudentAcademicAssignments.AsNoTracking().Include(x => x.Division)
            .Where(x => ids.Contains(x.StudentId) && x.IsCurrent && x.CareerId == x.Student.CareerId)
            .ToDictionaryAsync(x => x.StudentId, ct);
        var items = rows.Select(x =>
        {
            assignments.TryGetValue(x.Id, out var a);
            return MapStudent(x, a);
        }).ToList();
        return new(items, page, pageSize, total);
    }

    public async Task<StudentListItemDto> UpdateStudentAsync(long id, UpdateStudentRequest r, CancellationToken ct)
    {
        var student = await db.Students.Include(x => x.User).Include(x => x.Career).SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new KeyNotFoundException("Alumno no encontrado.");
        var legajo = r.LegajoNumber.Trim();
        if (await db.Students.AnyAsync(x => x.Id != id && x.LegajoNumber == legajo, ct))
            throw new InvalidOperationException("El número de legajo ya existe.");
        student.LegajoNumber = legajo;
        // El domicilio y el contacto de emergencia están en la cuenta del usuario.
        var u = student.User;
        u.AddressLine = Clean(r.AddressLine); u.City = Clean(r.City); u.Province = Clean(r.Province);
        u.PostalCode = Clean(r.PostalCode); u.EmergencyContactName = Clean(r.EmergencyContactName);
        u.EmergencyContactRelationship = Clean(r.EmergencyContactRelationship);
        u.EmergencyContactPhone = Clean(r.EmergencyContactPhone); student.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        var assignment = await db.StudentAcademicAssignments.AsNoTracking().Include(x => x.Division)
            .SingleOrDefaultAsync(x => x.StudentId == id && x.IsCurrent && x.CareerId == x.Student.CareerId, ct);
        return MapStudent(student, assignment);
    }

    public async Task UpdateEmergencyContactPhoneAsync(long id, string? phone, CancellationToken ct)
    {
        var student = await db.Students.Include(x => x.User).SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new KeyNotFoundException("Alumno no encontrado.");
        student.User.EmergencyContactPhone = Clean(phone);
        student.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    public async Task<StatusHistoryDto> ChangeStatusAsync(long id, StudentStatus status, string reason, long actorId, CancellationToken ct)
    {
        var student = await db.Students.SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new KeyNotFoundException("Alumno no encontrado.");
        if (student.Status == status) throw new InvalidOperationException("El alumno ya tiene el estado solicitado.");
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("El motivo es obligatorio.");
        var history = new StudentStatusHistory { StudentId = id, PreviousStatus = student.Status, NewStatus = status,
            Reason = reason.Trim(), ChangedByUserId = actorId, ChangedAt = DateTime.UtcNow };
        student.Status = status; student.UpdatedAt = history.ChangedAt;
        db.StudentStatusHistory.Add(history);
        await db.SaveChangesAsync(ct);
        return Map(history);
    }

    public async Task<IReadOnlyList<StatusHistoryDto>> GetStatusHistoryAsync(long id, CancellationToken ct)
    {
        await EnsureStudent(id, ct);
        return await db.StudentStatusHistory.AsNoTracking().Where(x => x.StudentId == id)
            .OrderByDescending(x => x.ChangedAt).Select(x => new StatusHistoryDto(x.Id, x.PreviousStatus, x.NewStatus,
                x.Reason, x.ChangedAt, x.ChangedByUserId)).ToListAsync(ct);
    }

    public async Task SoftDeleteStudentAsync(long id, string reason, long actorId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await ChangeStatusAsync(id, StudentStatus.Withdrawn, reason, actorId, ct);
        var assignments = await db.StudentAcademicAssignments.Where(x => x.StudentId == id && x.IsCurrent).ToListAsync(ct);
        foreach (var a in assignments) { a.IsCurrent = false; a.EndedAt = DateTime.UtcNow; }
        var memberships = await db.StudentCareers.Where(x => x.StudentId == id && x.IsActive).ToListAsync(ct);
        foreach (var membership in memberships) { membership.IsActive = false; membership.UpdatedAt = DateTime.UtcNow; }
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }

    public async Task<StudentRecordDto> GetRecordAsync(long id, CancellationToken ct)
    {
        var s = await db.Students.AsNoTracking().Include(x => x.User).Include(x => x.Career)
            .SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new KeyNotFoundException("Alumno no encontrado.");
        var assignment = await db.StudentAcademicAssignments.AsNoTracking().Include(x => x.Division)
            .SingleOrDefaultAsync(x => x.StudentId == id && x.IsCurrent && x.CareerId == s.CareerId, ct);
        var careerIds = await db.StudentCareers.AsNoTracking().Where(x => x.StudentId == id && x.IsActive)
            .Select(x => x.CareerId).ToListAsync(ct);
        var required = await ApplicableRequirements(careerIds).CountAsync(ct);
        var approved = await db.StudentDocuments.Where(x => x.StudentId == id && x.Status == StudentDocumentStatus.Approved)
            .Select(x => x.DocumentRequirementId).Distinct().CountAsync(ct);
        var scholarships = await GetStudentScholarshipsAsync(id, ct);
        var custom = await GetCustomValuesAsync(id, ct);
        return new(
            new { s.Id, s.LegajoNumber, Status = s.Status.ToString(), s.EnrollmentDate },
            new { Dni = s.User.Dni, FirstName = s.User.Username, s.User.LastName, s.User.Email, s.User.Cuil, s.User.BirthDate,
                Phone = $"{s.User.PhoneCode}{s.User.Phone}" },
            new { s.User.AddressLine, s.User.Neighborhood, s.User.City, s.User.District, s.User.Province, s.User.Country, s.User.PostalCode },
            new { Name = s.User.EmergencyContactName, Relationship = s.User.EmergencyContactRelationship, Phone = s.User.EmergencyContactPhone },
            assignment is null ? null : Map(assignment),
            new { Required = required, Approved = approved, Pending = Math.Max(0, required - approved) },
            scholarships.Where(x => x.Status == StudentScholarshipStatus.Granted).ToList(), custom);
    }

    public Task<bool> IsOwnerAsync(long studentId, long userId, CancellationToken ct)
        => db.Students.AnyAsync(x => x.Id == studentId && x.UserId == userId, ct);

    public async Task<IReadOnlyList<StudentCareerDto>> GetStudentCareersAsync(long studentId, CancellationToken ct)
    {
        var student = await db.Students.AsNoTracking().SingleOrDefaultAsync(x => x.Id == studentId, ct)
            ?? throw new KeyNotFoundException("Alumno no encontrado.");
        var memberships = await db.StudentCareers.AsNoTracking().Include(x => x.Career)
            .Where(x => x.StudentId == studentId).OrderByDescending(x => x.IsActive).ThenBy(x => x.EnrollmentDate).ToListAsync(ct);
        var plans = await db.StudentStudyPlans.AsNoTracking().Include(x => x.StudyPlan).Include(x => x.StudentCareer)
            .Where(x => x.StudentId == studentId && x.IsCurrent).ToDictionaryAsync(x => x.StudentCareerId, ct);
        return memberships.Select(x =>
        {
            plans.TryGetValue(x.Id, out var plan);
            return new StudentCareerDto(x.Id, x.CareerId, x.Career.Name, x.EnrollmentDate, x.IsActive,
                x.CareerId == student.CareerId, plan?.StudyPlanId, plan?.StudyPlan.Name);
        }).ToList();
    }

    public async Task<StudentCareerDto> AddStudentCareerAsync(long studentId, AddStudentCareerRequest r, CancellationToken ct)
    {
        await EnsureStudent(studentId, ct);
        var career = await db.Careers.AsNoTracking().SingleOrDefaultAsync(x => x.Id == r.CareerId, ct)
            ?? throw new KeyNotFoundException("Carrera no encontrada.");
        if (!career.IsActive) throw new InvalidOperationException("La carrera está inactiva.");
        if (await db.StudentCareers.AnyAsync(x => x.StudentId == studentId && x.CareerId == r.CareerId, ct))
            throw new InvalidOperationException("El alumno ya está inscripto en esta carrera.");
        var membership = new StudentCareer
        {
            StudentId = studentId,
            CareerId = career.Id,
            EnrollmentDate = r.EnrollmentDate ?? DateTime.UtcNow,
            AdmissionYear = (r.EnrollmentDate ?? DateTime.UtcNow).Year
        };
        db.StudentCareers.Add(membership);
        await db.SaveChangesAsync(ct);
        return new StudentCareerDto(membership.Id, career.Id, career.Name, membership.EnrollmentDate,
            membership.IsActive, false, null, null);
    }

    public async Task<IReadOnlyList<DivisionDto>> GetDivisionsAsync(int careerId, int? year, CancellationToken ct)
    {
        var q = db.Divisions.AsNoTracking().Where(x => x.CareerId == careerId && x.IsActive);
        if (year.HasValue) q = q.Where(x => x.AcademicYear == year);
        return await q.OrderByDescending(x => x.AcademicYear).ThenBy(x => x.Code).Select(x =>
            new DivisionDto(x.Id, x.CareerId, x.Code, x.Name, x.AcademicYear, x.YearNumber, x.Shift, x.IsActive,
                x.CampusId, x.Campus != null ? x.Campus.Name : null)).ToListAsync(ct);
    }

    public async Task<DivisionDto> SaveDivisionAsync(int careerId, int? id, UpsertDivisionRequest r, CancellationToken ct)
    {
        if (!await db.Careers.AnyAsync(x => x.Id == careerId, ct)) throw new KeyNotFoundException("Carrera no encontrada.");
        if (!Shifts.Contains(r.Shift, StringComparer.OrdinalIgnoreCase)) throw new ArgumentException("Turno inválido.");
        Division item;
        if (id.HasValue) item = await db.Divisions.SingleOrDefaultAsync(x => x.Id == id && x.CareerId == careerId, ct)
            ?? throw new KeyNotFoundException("Curso no encontrado.");
        else { item = new Division { CareerId = careerId }; db.Divisions.Add(item); }
        // Un curso nuevo (o al que se le cambia el año) tiene que ser del ciclo vigente, no de 2015.
        if (!id.HasValue || item.AcademicYear != r.AcademicYear)
            Domain.Services.AcademicCycle.EnsureYearAllowed(r.AcademicYear, DateOnly.FromDateTime(DateTime.UtcNow));
        var code = r.Code.Trim();
        if (await db.Divisions.AnyAsync(x => x.Id != item.Id && x.CareerId == careerId &&
            x.AcademicYear == r.AcademicYear && x.Code == code, ct)) throw new InvalidOperationException("El código del curso ya existe para esta carrera y año.");
        var name = r.Name.Trim();
        if (await db.Divisions.AnyAsync(x => x.Id != item.Id && x.CareerId == careerId &&
            x.AcademicYear == r.AcademicYear && x.Name == name, ct)) throw new InvalidOperationException("El nombre del curso ya existe para esta carrera y año.");
        item.Code = code; item.Name = name; item.AcademicYear = r.AcademicYear;
        item.YearNumber = r.YearNumber; item.Shift = Shifts.Single(x => x.Equals(r.Shift, StringComparison.OrdinalIgnoreCase));
        if (r.CampusId.HasValue && !await db.Campuses.AnyAsync(x => x.Id == r.CampusId && x.IsActive, ct))
            throw new ArgumentException("La escuela no existe o está dada de baja.");
        item.CampusId = r.CampusId;
        await db.SaveChangesAsync(ct);
        var campusName = item.CampusId.HasValue
            ? await db.Campuses.Where(x => x.Id == item.CampusId).Select(x => x.Name).SingleAsync(ct) : null;
        return Map(item) with { CampusName = campusName };
    }

    public async Task DisableDivisionAsync(int careerId, int id, CancellationToken ct)
    {
        var item = await db.Divisions.SingleOrDefaultAsync(x => x.Id == id && x.CareerId == careerId, ct)
            ?? throw new KeyNotFoundException("Curso no encontrado.");
        if (await db.StudentAcademicAssignments.AnyAsync(x => x.DivisionId == id && x.IsCurrent, ct))
            throw new InvalidOperationException("El curso tiene alumnos asignados: reasígnelos antes de darlo de baja.");
        item.IsActive = false; await db.SaveChangesAsync(ct);
    }

    public async Task<AcademicAssignmentDto> AssignAcademicAsync(long studentId, CreateAcademicAssignmentRequest r, long actorId, CancellationToken ct)
    {
        return await ExecuteAtomicAsync(async () =>
        {
            await EnsureStudent(studentId, ct);
            var membership = await db.StudentCareers.SingleOrDefaultAsync(x => x.StudentId == studentId &&
                x.CareerId == r.CareerId && x.IsActive, ct)
                ?? throw new InvalidOperationException("El alumno no está inscripto activamente en la carrera seleccionada.");
            var plan = await db.StudyPlans.SingleOrDefaultAsync(x => x.Id == r.StudyPlanId, ct)
                ?? throw new KeyNotFoundException("Plan de estudios no encontrado.");
            var commission = await db.Divisions.SingleOrDefaultAsync(x => x.Id == r.DivisionId && x.IsActive, ct)
                ?? throw new KeyNotFoundException("Comisión no encontrada.");
            if (plan.CareerId != r.CareerId || commission.CareerId != r.CareerId ||
                commission.AcademicYear != r.AcademicYear || commission.YearNumber != r.YearNumber)
                throw new InvalidOperationException("La carrera, el plan, la comisión y el ciclo académico son incompatibles.");
            var current = await db.StudentAcademicAssignments.Where(x => x.StudentCareerId == membership.Id && x.IsCurrent).ToListAsync(ct);
            var previousDivisionIds = current.Where(x => x.DivisionId != null).Select(x => x.DivisionId!.Value).ToArray();
            foreach (var x in current) { x.IsCurrent = false; x.EndedAt = DateTime.UtcNow; }
            await MoveEnrollmentsToDivisionAsync(membership.Id, previousDivisionIds, r.DivisionId, r.AcademicYear, ct);
            var plans = await db.StudentStudyPlans.Where(x => x.StudentCareerId == membership.Id && x.IsCurrent).ToListAsync(ct);
            foreach (var x in plans) { x.IsCurrent = false; x.EndedAt = DateTime.UtcNow; }
            var assignment = new StudentAcademicAssignment { StudentId = studentId, StudentCareerId = membership.Id,
                CareerId = r.CareerId, StudyPlanId = r.StudyPlanId, DivisionId = r.DivisionId,
                AcademicYear = r.AcademicYear, YearNumber = r.YearNumber, Reason = Clean(r.Reason), AssignedByUserId = actorId };
            db.StudentAcademicAssignments.Add(assignment);
            db.StudentStudyPlans.Add(new StudentStudyPlan { StudentId = studentId, StudentCareerId = membership.Id,
                StudyPlanId = r.StudyPlanId, MigrationReason = r.Reason });
            await db.SaveChangesAsync(ct);
            assignment.Division = commission;
            return Map(assignment);
        }, ct);
    }

    /// <summary>
    /// Al cambiar a un alumno de curso, sus inscripciones del ciclo que estaban en comisiones del
    /// curso anterior pasan a la comisión de la misma materia en el curso nuevo (o quedan sin
    /// comisión si el curso nuevo no la tiene). Sin esto, el alumno seguía en las listas del curso
    /// de origen y no aparecía en las del nuevo. Las de otros cursos (recursantes) no se tocan.
    /// </summary>
    private async Task MoveEnrollmentsToDivisionAsync(long studentCareerId, int[] previousDivisionIds, int newDivisionId, int academicYear, CancellationToken ct)
    {
        if (previousDivisionIds.Length == 0 || previousDivisionIds.All(id => id == newDivisionId)) return;
        var enrollments = await db.Enrollments
            .Where(e => e.StudentCareerId == studentCareerId && e.AcademicYear == academicYear
                && e.Status == EnrollmentStatus.Enrolled && e.CourseSectionId != null
                && db.CourseSections.Any(s => s.Id == e.CourseSectionId && s.DivisionId != null && previousDivisionIds.Contains(s.DivisionId.Value)))
            .ToListAsync(ct);
        if (enrollments.Count == 0) return;
        var courseIds = enrollments.Select(e => e.CourseId).Distinct().ToArray();
        var sections = await db.CourseSections.AsNoTracking()
            .Where(s => s.DivisionId == newDivisionId && s.AcademicYear == academicYear && s.IsActive && courseIds.Contains(s.CourseId))
            .Select(s => new { s.Id, s.CourseId, s.Semester })
            .ToListAsync(ct);
        foreach (var e in enrollments)
            e.CourseSectionId = sections.FirstOrDefault(s => s.CourseId == e.CourseId && s.Semester == e.Semester)?.Id;
    }

    public async Task<IReadOnlyList<AcademicAssignmentDto>> GetAssignmentsAsync(long id, int? year, CancellationToken ct)
    {
        await EnsureStudent(id, ct);
        var q = db.StudentAcademicAssignments.AsNoTracking().Include(x => x.Division).Where(x => x.StudentId == id);
        if (year.HasValue) q = q.Where(x => x.AcademicYear == year);
        return (await q.OrderByDescending(x => x.StartedAt).ToListAsync(ct)).Select(Map).ToList();
    }

    public async Task<IReadOnlyList<DocumentRequirementDto>> GetRequirementsAsync(int? careerId, CancellationToken ct)
        => await ApplicableRequirements(careerId).OrderBy(x => x.Name).Select(x => new DocumentRequirementDto(x.Id, x.Code,
            x.Name, x.Description, x.CareerId, x.IsRequired, x.IsActive, x.ValidFrom, x.ValidTo)).ToListAsync(ct);

    public async Task<DocumentRequirementDto> SaveRequirementAsync(int? id, UpsertDocumentRequirementRequest r, CancellationToken ct)
    {
        if (r.ValidFrom.HasValue && r.ValidTo < r.ValidFrom) throw new ArgumentException("Rango de vigencia inválido.");
        if (r.CareerId.HasValue && !await db.Careers.AnyAsync(x => x.Id == r.CareerId, ct)) throw new KeyNotFoundException("Carrera no encontrada.");
        DocumentRequirement x;
        if (id.HasValue) x = await db.DocumentRequirements.FindAsync([id.Value], ct) ?? throw new KeyNotFoundException("Requisito no encontrado.");
        else { x = new(); db.DocumentRequirements.Add(x); }
        var code = r.Code.Trim();
        if (await db.DocumentRequirements.AnyAsync(y => y.Id != x.Id && y.Code == code, ct)) throw new InvalidOperationException("El código del requisito ya existe.");
        x.Code = code; x.Name = r.Name.Trim(); x.Description = Clean(r.Description); x.CareerId = r.CareerId;
        x.IsRequired = r.IsRequired; x.ValidFrom = r.ValidFrom; x.ValidTo = r.ValidTo;
        await db.SaveChangesAsync(ct); return Map(x);
    }
    public async Task DisableRequirementAsync(int id, CancellationToken ct)
    { var x = await db.DocumentRequirements.FindAsync([id], ct) ?? throw new KeyNotFoundException("Requisito no encontrado."); x.IsActive = false; await db.SaveChangesAsync(ct); }

    public async Task<IReadOnlyList<StudentDocumentDto>> GetDocumentsAsync(long id, CancellationToken ct)
    {
        await EnsureStudent(id, ct);
        return (await db.StudentDocuments.AsNoTracking().Include(x => x.DocumentRequirement).Where(x => x.StudentId == id)
            .OrderByDescending(x => x.SubmittedAt).ToListAsync(ct)).Select(Map).ToList();
    }
    public async Task<StudentDocumentDto> AddDocumentAsync(long id, CreateStudentDocumentRequest r, CancellationToken ct)
    {
        await EnsureStudent(id, ct);
        var req = await db.DocumentRequirements.FindAsync([r.DocumentRequirementId], ct) ?? throw new KeyNotFoundException("Requisito no encontrado.");
        if (!ContentTypes.Contains(r.ContentType)) throw new ArgumentException("Tipo de contenido no soportado.");
        var previous = await db.StudentDocuments.Where(x => x.StudentId == id &&
            x.DocumentRequirementId == r.DocumentRequirementId &&
            (x.Status == StudentDocumentStatus.Submitted || x.Status == StudentDocumentStatus.Approved)).ToListAsync(ct);
        foreach (var old in previous) old.Status = StudentDocumentStatus.Expired;
        var x = new StudentDocument { StudentId = id, DocumentRequirementId = r.DocumentRequirementId, FileUrl = r.FileUrl.Trim(),
            OriginalFileName = r.OriginalFileName.Trim(), ContentType = r.ContentType, FileSizeBytes = r.FileSizeBytes };
        db.StudentDocuments.Add(x); await db.SaveChangesAsync(ct); x.DocumentRequirement = req; return Map(x);
    }
    public async Task<IReadOnlyList<StudentDocumentReviewItemDto>> GetDocumentsForReviewAsync(StudentDocumentStatus? status, CancellationToken ct)
    {
        var query = db.StudentDocuments.AsNoTracking().Include(x => x.DocumentRequirement).Include(x => x.Student).ThenInclude(s => s.User)
            .Where(x => x.Status != StudentDocumentStatus.Expired);
        if (status.HasValue) query = query.Where(x => x.Status == status.Value);
        var items = await query.OrderBy(x => x.SubmittedAt).Take(500).ToListAsync(ct);
        return items.Select(x => new StudentDocumentReviewItemDto(Map(x),
            $"{x.Student.User.Username} {x.Student.User.LastName}".Trim(), x.Student.LegajoNumber, x.Student.User.Dni)).ToList();
    }
    public async Task<StudentDocumentDto> ReviewDocumentAsync(long studentId, long documentId, ReviewStudentDocumentRequest r, long actorId, CancellationToken ct)
    {
        var x = await db.StudentDocuments.Include(y => y.DocumentRequirement).SingleOrDefaultAsync(y => y.Id == documentId && y.StudentId == studentId, ct)
            ?? throw new KeyNotFoundException("Documento no encontrado.");
        // Se revisa un documento enviado (Aprobado o Rechazado) o se corrige una decisión anterior
        // (también se puede volver a "En revisión"). Corregir exige motivo, y todo queda en el historial.
        if (x.Status is not (StudentDocumentStatus.Submitted or StudentDocumentStatus.Approved or StudentDocumentStatus.Rejected))
            throw new InvalidOperationException("Este documento ya no se puede revisar.");
        if (r.Status is not (StudentDocumentStatus.Submitted or StudentDocumentStatus.Approved or StudentDocumentStatus.Rejected))
            throw new ArgumentException("El estado debe ser En revisión, Aprobado o Rechazado.");
        if (r.Status == x.Status) throw new ArgumentException("El documento ya tiene ese estado.");
        var reason = Clean(r.Observation);
        if (r.Status == StudentDocumentStatus.Rejected && reason is null) throw new ArgumentException("La observación es obligatoria al rechazar.");
        if (x.Status != StudentDocumentStatus.Submitted && reason is null)
            throw new ArgumentException("Para cambiar una decisión ya tomada hay que indicar el motivo.");
        db.StudentDocumentStatusChanges.Add(new StudentDocumentStatusChange
        {
            StudentDocumentId = x.Id, FromStatus = x.Status, ToStatus = r.Status, Reason = reason,
            ChangedByUserId = actorId, ChangedAt = DateTime.UtcNow
        });
        x.Status = r.Status; x.Observation = reason;
        x.ReviewedAt = r.Status == StudentDocumentStatus.Submitted ? null : DateTime.UtcNow;
        x.ReviewedByUserId = r.Status == StudentDocumentStatus.Submitted ? null : actorId;
        await db.SaveChangesAsync(ct); return Map(x);
    }

    public async Task<IReadOnlyList<StudentDocumentStatusChangeDto>> GetDocumentHistoryAsync(long studentId, long documentId, CancellationToken ct)
    {
        if (!await db.StudentDocuments.AnyAsync(d => d.Id == documentId && d.StudentId == studentId, ct))
            throw new KeyNotFoundException("Documento no encontrado.");
        return await db.StudentDocumentStatusChanges.AsNoTracking()
            .Where(h => h.StudentDocumentId == documentId)
            .OrderByDescending(h => h.ChangedAt)
            .Select(h => new StudentDocumentStatusChangeDto(h.Id, h.FromStatus, h.ToStatus, h.Reason,
                (h.ChangedByUser.Username + " " + h.ChangedByUser.LastName).Trim(), h.ChangedAt))
            .ToListAsync(ct);
    }
    public async Task DeleteDocumentAsync(long studentId, long documentId, CancellationToken ct)
    {
        var x = await db.StudentDocuments.SingleOrDefaultAsync(y => y.Id == documentId && y.StudentId == studentId, ct)
            ?? throw new KeyNotFoundException("Documento no encontrado.");
        if (x.Status == StudentDocumentStatus.Approved) throw new InvalidOperationException("No se pueden eliminar documentos aprobados.");
        x.Status = StudentDocumentStatus.Expired; await db.SaveChangesAsync(ct);
    }
    public async Task<IReadOnlyList<DocumentRequirementDto>> GetPendingDocumentsAsync(long id, CancellationToken ct)
    {
        await EnsureStudent(id, ct);
        var careerIds = await db.StudentCareers.AsNoTracking().Where(x => x.StudentId == id && x.IsActive)
            .Select(x => x.CareerId).ToListAsync(ct);
        var approved = db.StudentDocuments.Where(x => x.StudentId == id && x.Status == StudentDocumentStatus.Approved).Select(x => x.DocumentRequirementId);
        return await ApplicableRequirements(careerIds).Where(x => x.IsRequired && !approved.Contains(x.Id))
            .Select(x => new DocumentRequirementDto(x.Id, x.Code, x.Name, x.Description, x.CareerId, x.IsRequired, x.IsActive, x.ValidFrom, x.ValidTo)).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<ScholarshipDto>> GetScholarshipsAsync(CancellationToken ct)
        => await db.Scholarships.AsNoTracking().OrderBy(x => x.Name).Select(x => new ScholarshipDto(x.Id, x.Code, x.Name, x.Description, x.IsActive)).ToListAsync(ct);
    public async Task<ScholarshipDto> SaveScholarshipAsync(int? id, UpsertScholarshipRequest r, CancellationToken ct)
    {
        Scholarship x;
        if (id.HasValue) x = await db.Scholarships.FindAsync([id.Value], ct) ?? throw new KeyNotFoundException("Beca no encontrada.");
        else { x = new(); db.Scholarships.Add(x); }
        var code = r.Code.Trim();
        if (await db.Scholarships.AnyAsync(y => y.Id != x.Id && y.Code == code, ct)) throw new InvalidOperationException("El código de la beca ya existe.");
        x.Code = code; x.Name = r.Name.Trim(); x.Description = Clean(r.Description); await db.SaveChangesAsync(ct); return Map(x);
    }
    public async Task DisableScholarshipAsync(int id, CancellationToken ct)
    { var x = await db.Scholarships.FindAsync([id], ct) ?? throw new KeyNotFoundException("Beca no encontrada."); x.IsActive = false; await db.SaveChangesAsync(ct); }
    public async Task<IReadOnlyList<StudentScholarshipDto>> GetStudentScholarshipsAsync(long id, CancellationToken ct)
    {
        await EnsureStudent(id, ct);
        return (await db.StudentScholarships.AsNoTracking().Include(x => x.Scholarship).Where(x => x.StudentId == id)
            .OrderByDescending(x => x.AcademicYear).ToListAsync(ct)).Select(Map).ToList();
    }
    public async Task<StudentScholarshipDto> SaveStudentScholarshipAsync(long studentId, long? id, UpsertStudentScholarshipRequest r, long actorId, CancellationToken ct)
    {
        await EnsureStudent(studentId, ct);
        var scholarship = await db.Scholarships.SingleOrDefaultAsync(x => x.Id == r.ScholarshipId && x.IsActive, ct)
            ?? throw new KeyNotFoundException("Beca no encontrada.");
        if (r.ValidFrom.HasValue && r.ValidTo < r.ValidFrom) throw new ArgumentException("Rango de vigencia inválido.");
        StudentScholarship x;
        if (id.HasValue) x = await db.StudentScholarships.SingleOrDefaultAsync(y => y.Id == id && y.StudentId == studentId, ct)
            ?? throw new KeyNotFoundException("Beca del alumno no encontrada.");
        else { x = new() { StudentId = studentId }; db.StudentScholarships.Add(x); }
        x.ScholarshipId = r.ScholarshipId; x.AcademicYear = r.AcademicYear; x.Status = r.Status;
        x.ValidFrom = r.ValidFrom; x.ValidTo = r.ValidTo; x.Notes = Clean(r.Notes); x.UpdatedByUserId = actorId;
        if (r.Status == StudentScholarshipStatus.Granted && x.GrantedAt is null) x.GrantedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct); x.Scholarship = scholarship; return Map(x);
    }
    public async Task RevokeStudentScholarshipAsync(long studentId, long id, long actorId, CancellationToken ct)
    {
        var x = await db.StudentScholarships.SingleOrDefaultAsync(y => y.Id == id && y.StudentId == studentId, ct)
            ?? throw new KeyNotFoundException("Beca del alumno no encontrada.");
        if (x.Status == StudentScholarshipStatus.Revoked) throw new InvalidOperationException("La beca ya está revocada.");
        x.Status = StudentScholarshipStatus.Revoked; x.UpdatedByUserId = actorId; await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<CustomFieldDefinitionDto>> GetCustomFieldsAsync(CancellationToken ct)
        => (await db.CustomFieldDefinitions.AsNoTracking().Where(x => x.IsActive)
            .OrderBy(x => x.SortOrder).ToListAsync(ct)).Select(Map).ToList();
    public async Task<CustomFieldDefinitionDto> SaveCustomFieldAsync(int? id, UpsertCustomFieldRequest r, CancellationToken ct)
    {
        if (!Regex.IsMatch(r.Key, "^[a-z][a-z0-9_]*$")) throw new ArgumentException("Clave de campo personalizado inválida.");
        if (r.DataType == CustomFieldDataType.Select && (r.Options is null || r.Options.Count == 0)) throw new ArgumentException("Los campos de selección requieren opciones.");
        CustomFieldDefinition x;
        if (id.HasValue) x = await db.CustomFieldDefinitions.FindAsync([id.Value], ct) ?? throw new KeyNotFoundException("Campo personalizado no encontrado.");
        else { x = new(); db.CustomFieldDefinitions.Add(x); }
        if (x.Id != 0 && x.DataType != r.DataType && await db.StudentCustomFieldValues.AnyAsync(v => v.CustomFieldDefinitionId == x.Id, ct))
            throw new InvalidOperationException("El tipo de dato no puede cambiar una vez que existen valores.");
        if (await db.CustomFieldDefinitions.AnyAsync(y => y.Id != x.Id && y.Key == r.Key, ct)) throw new InvalidOperationException("La clave del campo personalizado ya existe.");
        x.Key = r.Key; x.Label = r.Label.Trim(); x.DataType = r.DataType; x.IsRequired = r.IsRequired;
        x.OptionsJson = r.Options is null ? null : JsonSerializer.Serialize(r.Options); x.SortOrder = r.SortOrder;
        await db.SaveChangesAsync(ct); return Map(x);
    }
    public async Task DisableCustomFieldAsync(int id, CancellationToken ct)
    { var x = await db.CustomFieldDefinitions.FindAsync([id], ct) ?? throw new KeyNotFoundException("Campo personalizado no encontrado."); x.IsActive = false; await db.SaveChangesAsync(ct); }
    public async Task<IReadOnlyDictionary<string, object?>> GetCustomValuesAsync(long id, CancellationToken ct)
    {
        await EnsureStudent(id, ct);
        var values = await db.StudentCustomFieldValues.AsNoTracking().Include(x => x.CustomFieldDefinition)
            .Where(x => x.StudentId == id && x.CustomFieldDefinition.IsActive).ToListAsync(ct);
        return values.ToDictionary(x => x.CustomFieldDefinition.Key, x => ParseValue(x.Value, x.CustomFieldDefinition.DataType));
    }
    public async Task<IReadOnlyDictionary<string, object?>> SaveCustomValuesAsync(long id, UpsertCustomValuesRequest r, long actorId, CancellationToken ct)
    {
        await EnsureStudent(id, ct);
        var keys = r.Values.Keys.ToList();
        var defs = await db.CustomFieldDefinitions.Where(x => keys.Contains(x.Key) && x.IsActive).ToDictionaryAsync(x => x.Key, ct);
        if (defs.Count != keys.Count) throw new ArgumentException("Uno o más campos personalizados no existen.");
        var normalized = r.Values.ToDictionary(x => x.Key, x => NormalizeValue(x.Value, defs[x.Key]));
        var existing = await db.StudentCustomFieldValues.Where(x => x.StudentId == id && defs.Values.Select(d => d.Id).Contains(x.CustomFieldDefinitionId)).ToListAsync(ct);
        foreach (var pair in normalized)
        {
            var def = defs[pair.Key]; var value = existing.SingleOrDefault(x => x.CustomFieldDefinitionId == def.Id);
            if (value is null) { value = new() { StudentId = id, CustomFieldDefinitionId = def.Id }; db.StudentCustomFieldValues.Add(value); }
            value.Value = pair.Value; value.UpdatedAt = DateTime.UtcNow; value.UpdatedByUserId = actorId;
        }
        await db.SaveChangesAsync(ct); return await GetCustomValuesAsync(id, ct);
    }

    public async Task<PagedResult<AcademicHistoryItemDto>> GetAcademicHistoryAsync(long id, int? year, int page, int pageSize, CancellationToken ct)
    {
        await EnsureStudent(id, ct); ValidatePage(ref page, ref pageSize);
        var q = db.Enrollments.AsNoTracking().Include(x => x.Course).Where(x => x.StudentId == id);
        if (year.HasValue) q = q.Where(x => x.AcademicYear == year);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(x => x.AcademicYear).ThenByDescending(x => x.Semester)
            .Skip((page - 1) * pageSize).Take(pageSize).Select(x => new AcademicHistoryItemDto(x.Id, x.AcademicYear,
                x.Semester, x.CourseId, x.Course.Code, x.Course.Name, x.Status.ToString(), x.FinalGrade, x.EnrollmentDate)).ToListAsync(ct);
        return new(items, page, pageSize, total);
    }

    private IQueryable<DocumentRequirement> ApplicableRequirements(int? careerId)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return db.DocumentRequirements.AsNoTracking().Where(x => x.IsActive &&
            (!careerId.HasValue || x.CareerId == null || x.CareerId == careerId) &&
            (!x.ValidFrom.HasValue || x.ValidFrom <= today) && (!x.ValidTo.HasValue || x.ValidTo >= today));
    }
    private IQueryable<DocumentRequirement> ApplicableRequirements(IReadOnlyCollection<int> careerIds)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return db.DocumentRequirements.AsNoTracking().Where(x => x.IsActive &&
            (x.CareerId == null || careerIds.Contains(x.CareerId.Value)) &&
            (!x.ValidFrom.HasValue || x.ValidFrom <= today) && (!x.ValidTo.HasValue || x.ValidTo >= today));
    }
    private async Task<T> ExecuteAtomicAsync<T>(Func<Task<T>> operation, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null) return await operation();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var result = await operation();
            await transaction.CommitAsync(ct);
            return result;
        }
        catch
        {
            await transaction.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            throw;
        }
    }
    private async Task EnsureStudent(long id, CancellationToken ct)
    { if (!await db.Students.AnyAsync(x => x.Id == id, ct)) throw new KeyNotFoundException("Alumno no encontrado."); }
    private static void ValidatePage(ref int page, ref int size)
    { if (page < 1 || size < 1 || size > 100) throw new ArgumentException("Paginación inválida."); }
    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static StudentListItemDto MapStudent(Student s, StudentAcademicAssignment? a) => new(s.Id, s.UserId, s.User.Dni,
        $"{s.User.Username} {s.User.LastName}".Trim(), s.LegajoNumber, s.Status, s.CareerId, s.Career.Name,
        a?.AcademicYear, a?.YearNumber, a?.DivisionId, a?.Division?.Name);
    private static StatusHistoryDto Map(StudentStatusHistory x) => new(x.Id, x.PreviousStatus, x.NewStatus, x.Reason, x.ChangedAt, x.ChangedByUserId);
    private static DivisionDto Map(Division x) => new(x.Id, x.CareerId, x.Code, x.Name, x.AcademicYear, x.YearNumber, x.Shift, x.IsActive, x.CampusId);

    /// <summary>
    /// Árbol carrera → plan → curso → materia del ciclo, con conteos. Se arma con pocas consultas
    /// agregadas (no una por nodo). Un curso cuelga del plan que tienen la mayoría de sus alumnos;
    /// sin alumnos, del plan vigente de la carrera.
    /// </summary>
    public async Task<IReadOnlyList<AcademicMapCareerDto>> GetAcademicMapAsync(int academicYear, int? campusId, CancellationToken ct)
    {
        var careers = await db.Careers.AsNoTracking().Where(c => c.IsActive)
            .OrderBy(c => c.Name).Select(c => new { c.Id, c.Name, c.Code }).ToListAsync(ct);
        var plans = await db.StudyPlans.AsNoTracking().Where(p => p.IsActive)
            .Select(p => new { p.Id, p.CareerId, p.Name, p.VersionNumber, p.Status }).ToListAsync(ct);
        var divisions = await db.Divisions.AsNoTracking()
            .Where(d => d.IsActive && d.AcademicYear == academicYear && (campusId == null || d.CampusId == campusId))
            .Select(d => new { d.Id, d.CareerId, d.Code, d.Name, d.YearNumber, d.Shift, CampusName = d.Campus != null ? d.Campus.Name : null })
            .ToListAsync(ct);
        var divisionIds = divisions.Select(d => d.Id).ToArray();
        // Alumnos asignados hoy a cada curso: dan el conteo del curso y separan, en cada materia,
        // a los del curso (actuales) de los que la cursan desde otro curso (histórico, recursantes).
        var members = await db.StudentAcademicAssignments.AsNoTracking()
            .Where(a => a.IsCurrent && a.DivisionId != null && divisionIds.Contains(a.DivisionId.Value))
            .Select(a => new { DivisionId = a.DivisionId!.Value, a.StudyPlanId, a.StudentId })
            .ToListAsync(ct);
        var assignments = members.GroupBy(a => new { a.DivisionId, a.StudyPlanId })
            .Select(g => new { g.Key.DivisionId, g.Key.StudyPlanId, Count = g.Select(a => a.StudentId).Distinct().Count() })
            .ToList();
        var studentsByDivision = members.GroupBy(a => a.DivisionId)
            .ToDictionary(g => g.Key, g => g.Select(a => a.StudentId).Distinct().OrderBy(x => x).ToArray());
        var sections = await db.CourseSections.AsNoTracking()
            .Where(s => s.IsActive && s.DivisionId != null && divisionIds.Contains(s.DivisionId.Value))
            .Select(s => new
            {
                s.Id, DivisionId = s.DivisionId!.Value, s.CourseId, CourseName = s.Course.Name, s.Semester, s.IsAnnual,
                TeacherName = s.Teacher != null ? (s.Teacher.User.Username + " " + s.Teacher.User.LastName) : null
            })
            .ToListAsync(ct);
        var sectionIds = sections.Select(s => s.Id).ToArray();
        var enrollments = await db.Enrollments.AsNoTracking()
            .Where(e => e.CourseSectionId != null && sectionIds.Contains(e.CourseSectionId.Value)
                && e.Status != EnrollmentStatus.Withdrawn)
            .Select(e => new { SectionId = e.CourseSectionId!.Value, e.StudentId })
            .ToListAsync(ct);
        var enrolledBySection = enrollments.GroupBy(e => e.SectionId)
            .ToDictionary(g => g.Key, g => g.Select(e => e.StudentId).ToArray());

        var result = new List<AcademicMapCareerDto>();
        foreach (var career in careers)
        {
            var careerPlans = plans.Where(p => p.CareerId == career.Id).OrderByDescending(p => p.VersionNumber).ToList();
            if (careerPlans.Count == 0) continue;
            var currentPlanId = (careerPlans.FirstOrDefault(p => p.Status == Domain.Enums.StudyPlanStatus.Active) ?? careerPlans[0]).Id;
            var coursesByPlan = divisions.Where(d => d.CareerId == career.Id)
                .Select(d =>
                {
                    var byPlan = assignments.Where(a => a.DivisionId == d.Id).ToList();
                    var planId = byPlan.Count == 0 ? currentPlanId : byPlan.OrderByDescending(a => a.Count).First().StudyPlanId;
                    var courseStudents = studentsByDivision.GetValueOrDefault(d.Id) ?? [];
                    var inCourse = courseStudents.ToHashSet();
                    var subjects = sections.Where(s => s.DivisionId == d.Id)
                        .OrderBy(s => s.IsAnnual ? 0 : s.Semester).ThenBy(s => s.CourseName)
                        .Select(s =>
                        {
                            var students = enrolledBySection.GetValueOrDefault(s.Id) ?? [];
                            return new AcademicMapSubjectDto(s.Id, s.CourseId, s.CourseName, s.Semester, s.IsAnnual,
                                s.TeacherName, students.Length, students.Count(inCourse.Contains));
                        })
                        .ToArray();
                    return (planId, course: new AcademicMapCourseDto(d.Id, d.Code, d.Name, d.YearNumber, d.Shift, d.CampusName,
                        byPlan.Sum(a => a.Count), subjects, courseStudents));
                })
                .ToLookup(x => x.planId, x => x.course);
            result.Add(new AcademicMapCareerDto(career.Id, career.Name, career.Code, careerPlans
                .Select(p =>
                {
                    var courses = coursesByPlan[p.Id].OrderBy(c => c.YearNumber).ThenBy(c => c.Shift).ThenBy(c => c.Code).ToArray();
                    return new AcademicMapPlanDto(p.Id, p.Name, p.Status.ToString(), p.Id == currentPlanId, courses.Sum(c => c.StudentCount), courses);
                })
                .ToArray()));
        }
        return result;
    }

    public async Task<IReadOnlyList<CampusDto>> GetCampusesAsync(bool includeInactive, CancellationToken ct)
    {
        var q = db.Campuses.AsNoTracking();
        if (!includeInactive) q = q.Where(x => x.IsActive);
        return await q.OrderBy(x => x.Name).Select(x => new CampusDto(x.Id, x.Name, x.Address, x.IsActive)).ToListAsync(ct);
    }

    public async Task<CampusDto> SaveCampusAsync(int? id, UpsertCampusRequest r, CancellationToken ct)
    {
        var name = r.Name.Trim();
        if (name.Length == 0) throw new ArgumentException("El nombre de la escuela es obligatorio.");
        Campus item;
        if (id.HasValue) item = await db.Campuses.SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new KeyNotFoundException("Escuela no encontrada.");
        else { item = new Campus(); db.Campuses.Add(item); }
        if (await db.Campuses.AnyAsync(x => x.Id != item.Id && x.Name.ToLower() == name.ToLower(), ct))
            throw new InvalidOperationException("Ya existe una escuela con ese nombre.");
        item.Name = name;
        item.Address = string.IsNullOrWhiteSpace(r.Address) ? null : r.Address.Trim();
        item.IsActive = true;
        // Una escuela nueva ya queda lista para asignar docentes: se crean sus cursos con todas las
        // materias. Se guarda todo junto (una sola transacción de SaveChanges).
        if (!id.HasValue) await AddDefaultCoursesAsync(item, ct);
        await db.SaveChangesAsync(ct);
        return new CampusDto(item.Id, item.Name, item.Address, item.IsActive);
    }

    /// <summary>Turnos con los que se arma una escuela nueva (Tarde ya no se ofrece).</summary>
    private static readonly string[] DefaultCampusShifts = [EnrollmentCapacityPolicy.MorningShift, EnrollmentCapacityPolicy.EveningShift];

    /// <summary>
    /// Para cada carrera activa con plan vigente: un curso por año del plan y turno (Mañana y Noche)
    /// del ciclo en curso, y en cada curso una comisión vacante por materia de ese año.
    /// </summary>
    private async Task AddDefaultCoursesAsync(Campus campus, CancellationToken ct)
    {
        // Ciclo en curso según la hora de Argentina (UTC-3), como el resto del sistema.
        var academicYear = DateTime.UtcNow.AddHours(-3).Year;
        var plans = await db.StudyPlans.AsNoTracking()
            .Where(plan => plan.IsActive && plan.Status == AcademiaDigital.Domain.Enums.StudyPlanStatus.Active && plan.Career.IsActive)
            .Select(plan => new { plan.Id, plan.CareerId, plan.VersionNumber, CareerCode = plan.Career.Code, CareerName = plan.Career.Name })
            .ToListAsync(ct);
        foreach (var plan in plans.GroupBy(x => x.CareerId).Select(group => group.OrderByDescending(x => x.VersionNumber).First()))
        {
            var courses = await db.StudyPlanCourses.AsNoTracking()
                .Where(course => course.StudyPlanId == plan.Id && course.IsActive)
                .ToListAsync(ct);
            var takenCodes = (await db.Divisions.AsNoTracking()
                    .Where(d => d.CareerId == plan.CareerId && d.AcademicYear == academicYear)
                    .Select(d => d.Code).ToListAsync(ct))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var year in courses.Select(course => course.YearNumber).Distinct().Order())
            foreach (var shift in DefaultCampusShifts)
            {
                var code = $"{plan.CareerCode}-{year}{shift[0]}-{academicYear}";
                // Si otra escuela ya usa el código del curso, se le agrega la escuela para no repetirlo.
                if (!takenCodes.Add(code)) code = UniqueCode($"{code}-{CampusTag(campus.Name)}", takenCodes);
                var division = new Division
                {
                    CareerId = plan.CareerId,
                    Code = code,
                    Name = $"{plan.CareerName} · {year}.º año · {shift} · {academicYear} · {campus.Name}",
                    AcademicYear = academicYear,
                    YearNumber = year,
                    Shift = shift,
                    Campus = campus,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                };
                db.Divisions.Add(division);
                foreach (var course in courses.Where(course => course.YearNumber == year))
                    db.CourseSections.Add(new CourseSection
                    {
                        CourseId = course.CourseId,
                        Division = division,
                        AcademicYear = academicYear,
                        Semester = course.IsAnnual ? 1 : course.Semester,
                        IsAnnual = course.IsAnnual,
                        PositionType = PositionType.Titular,
                        MaxStudents = 30,
                        IsVacant = true,
                        IsActive = true,
                        CreatedAt = DateTime.UtcNow,
                        UpdatedAt = DateTime.UtcNow
                    });
            }
        }
    }

    /// <summary>Iniciales de la escuela para el código del curso: «Sede Norte» → «SN».</summary>
    private static string CampusTag(string campusName)
    {
        var initials = string.Concat(campusName.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(word => char.ToUpperInvariant(word[0])).Where(char.IsLetterOrDigit));
        return initials.Length > 0 ? initials : "E";
    }

    private static string UniqueCode(string code, HashSet<string> taken)
    {
        var candidate = code;
        for (var n = 2; !taken.Add(candidate); n++) candidate = $"{code}{n}";
        return candidate;
    }

    public async Task DisableCampusAsync(int id, CancellationToken ct)
    {
        var item = await db.Campuses.SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new KeyNotFoundException("Escuela no encontrada.");
        if (await db.Divisions.AnyAsync(x => x.CampusId == id && x.IsActive, ct))
            throw new InvalidOperationException("La escuela tiene cursos activos: cámbielos de escuela o délos de baja primero.");
        item.IsActive = false;
        await db.SaveChangesAsync(ct);
    }
    private static AcademicAssignmentDto Map(StudentAcademicAssignment x) => new(x.Id, x.StudentId, x.CareerId, x.StudyPlanId,
        x.DivisionId, x.Division?.Name, x.AcademicYear, x.YearNumber, x.StartedAt, x.EndedAt, x.IsCurrent, x.Reason);
    private static DocumentRequirementDto Map(DocumentRequirement x) => new(x.Id, x.Code, x.Name, x.Description, x.CareerId, x.IsRequired, x.IsActive, x.ValidFrom, x.ValidTo);
    private static StudentDocumentDto Map(StudentDocument x) => new(x.Id, x.StudentId, x.DocumentRequirementId,
        x.DocumentRequirement.Name, x.FileUrl, x.OriginalFileName, x.ContentType, x.FileSizeBytes, x.Status, x.SubmittedAt, x.ReviewedAt, x.Observation);
    private static ScholarshipDto Map(Scholarship x) => new(x.Id, x.Code, x.Name, x.Description, x.IsActive);
    private static StudentScholarshipDto Map(StudentScholarship x) => new(x.Id, x.StudentId, x.ScholarshipId, x.Scholarship.Name,
        x.AcademicYear, x.Status, x.GrantedAt, x.ValidFrom, x.ValidTo, x.Notes);
    private static CustomFieldDefinitionDto Map(CustomFieldDefinition x) => new(x.Id, x.Key, x.Label, x.DataType, x.IsRequired,
        x.OptionsJson is null ? null : JsonSerializer.Deserialize<List<string>>(x.OptionsJson), x.IsActive, x.SortOrder);
    private static string? NormalizeValue(object? raw, CustomFieldDefinition def)
    {
        if (raw is null) { if (def.IsRequired) throw new ArgumentException($"{def.Key} es obligatorio."); return null; }
        var text = raw is JsonElement e ? e.ToString() : Convert.ToString(raw, CultureInfo.InvariantCulture);
        return def.DataType switch
        {
            CustomFieldDataType.Text => text,
            CustomFieldDataType.Number when decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) => n.ToString(CultureInfo.InvariantCulture),
            CustomFieldDataType.Date when DateOnly.TryParse(text, out var d) => d.ToString("yyyy-MM-dd"),
            CustomFieldDataType.Boolean when bool.TryParse(text, out var b) => b.ToString().ToLowerInvariant(),
            CustomFieldDataType.Select when JsonSerializer.Deserialize<List<string>>(def.OptionsJson ?? "[]")!.Contains(text!) => text,
            _ => throw new ArgumentException($"Valor inválido para {def.Key}.")
        };
    }
    private static object? ParseValue(string? value, CustomFieldDataType type)
    {
        if (value is null) return null;
        return type switch { CustomFieldDataType.Number => decimal.Parse(value, CultureInfo.InvariantCulture),
            CustomFieldDataType.Boolean => bool.Parse(value), _ => value };
    }
}

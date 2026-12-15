using AcademiaDigital.Domain.Entities;
using System.ComponentModel.DataAnnotations;

namespace AcademiaDigital.Application.Dtos;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);
public sealed record StudentListItemDto(long Id, long UserId, string? Dni, string FullName, string LegajoNumber,
    StudentStatus Status, int CareerId, string CareerName, int? AcademicYear, int? YearNumber, int? DivisionId, string? DivisionName);
public sealed record StudentRecordDto(object Student, object PersonalData, object Address, object EmergencyContact,
    object? CurrentAcademicAssignment, object DocumentsSummary, IReadOnlyList<StudentScholarshipDto> ActiveScholarships,
    IReadOnlyDictionary<string, object?> CustomFields);
public sealed record StatusHistoryDto(long Id, StudentStatus PreviousStatus, StudentStatus NewStatus, string Reason,
    DateTime ChangedAt, long ChangedByUserId);
public sealed record DivisionDto(int Id, int CareerId, string Code, string Name, int AcademicYear, int YearNumber, string Shift, bool IsActive,
    int? CampusId = null, string? CampusName = null);
public sealed record CampusDto(int Id, string Name, string? Address, bool IsActive);
public sealed record AcademicAssignmentDto(long Id, long StudentId, int CareerId, int StudyPlanId, int? DivisionId,
    string? DivisionName, int AcademicYear, int YearNumber, DateTime StartedAt, DateTime? EndedAt, bool IsCurrent, string? Reason);
public sealed record DocumentRequirementDto(int Id, string Code, string Name, string? Description, int? CareerId,
    bool IsRequired, bool IsActive, DateOnly? ValidFrom, DateOnly? ValidTo);
public sealed record StudentDocumentDto(long Id, long StudentId, int DocumentRequirementId, string RequirementName,
    string FileUrl, string OriginalFileName, string ContentType, long FileSizeBytes, StudentDocumentStatus Status,
    DateTime SubmittedAt, DateTime? ReviewedAt, string? Observation);
public sealed record StudentDocumentReviewItemDto(StudentDocumentDto Document, string StudentName, string LegajoNumber, string? Dni);
public sealed record StudentDocumentStatusChangeDto(long Id, StudentDocumentStatus FromStatus, StudentDocumentStatus ToStatus,
    string? Reason, string ChangedBy, DateTime ChangedAt);
public sealed record ScholarshipDto(int Id, string Code, string Name, string? Description, bool IsActive);
public sealed record StudentScholarshipDto(long Id, long StudentId, int ScholarshipId, string ScholarshipName,
    int AcademicYear, StudentScholarshipStatus Status, DateTime? GrantedAt, DateOnly? ValidFrom, DateOnly? ValidTo, string? Notes);
public sealed record CustomFieldDefinitionDto(int Id, string Key, string Label, CustomFieldDataType DataType,
    bool IsRequired, IReadOnlyList<string>? Options, bool IsActive, int SortOrder);
public sealed record AcademicHistoryItemDto(long EnrollmentId, int AcademicYear, int Semester, int CourseId,
    string CourseCode, string CourseName, string Status, decimal? FinalGrade, DateTime EnrollmentDate);

public sealed class UpdateStudentRequest
{
    [Required, MaxLength(50)] public string LegajoNumber { get; set; } = string.Empty;
    [MaxLength(300)] public string? AddressLine { get; set; }
    [MaxLength(100)] public string? City { get; set; }
    [MaxLength(100)] public string? Province { get; set; }
    [MaxLength(20)] public string? PostalCode { get; set; }
    [MaxLength(200)] public string? EmergencyContactName { get; set; }
    [MaxLength(100)] public string? EmergencyContactRelationship { get; set; }
    [MaxLength(30)] public string? EmergencyContactPhone { get; set; }
}
public sealed record ChangeStudentStatusRequest(StudentStatus Status, [Required, MaxLength(500)] string Reason);
public sealed record DeleteStudentRequest([Required, MaxLength(500)] string Reason);
public sealed record UpsertDivisionRequest([Required, MaxLength(30)] string Code,
    [Required, MaxLength(100)] string Name, [Range(2000, 2100)] int AcademicYear,
    [Range(1, 20)] int YearNumber, [Required] string Shift, int? CampusId = null);
public sealed record UpsertCampusRequest([Required, MaxLength(100)] string Name, [MaxLength(200)] string? Address);
public sealed record CreateAcademicAssignmentRequest(int CareerId, int StudyPlanId, int DivisionId,
    [Range(2000, 2100)] int AcademicYear, [Range(1, 20)] int YearNumber, string? Reason);
public sealed record UpsertDocumentRequirementRequest([Required, MaxLength(30)] string Code,
    [Required, MaxLength(150)] string Name, string? Description, int? CareerId, bool IsRequired,
    DateOnly? ValidFrom, DateOnly? ValidTo);
public sealed record CreateStudentDocumentRequest(int DocumentRequirementId, [Required] string FileUrl,
    [Required] string OriginalFileName, [Required] string ContentType,
    [Range(1, long.MaxValue)] long FileSizeBytes);
public sealed record ReviewStudentDocumentRequest(StudentDocumentStatus Status, string? Observation);
public sealed record UpsertScholarshipRequest([Required, MaxLength(30)] string Code,
    [Required, MaxLength(150)] string Name, string? Description);
public sealed record UpsertStudentScholarshipRequest(int ScholarshipId, [Range(2000, 2100)] int AcademicYear,
    StudentScholarshipStatus Status, DateOnly? ValidFrom, DateOnly? ValidTo, string? Notes);
public sealed record UpsertCustomFieldRequest([Required] string Key, [Required] string Label,
    CustomFieldDataType DataType, bool IsRequired, IReadOnlyList<string>? Options, int SortOrder);
public sealed record UpsertCustomValuesRequest(IReadOnlyDictionary<string, object?> Values);

/// <summary>Mapa académico (Gestión de Carreras → Flujo de trabajo): carrera → plan → curso → materia.</summary>
public sealed record AcademicMapCareerDto(int CareerId, string CareerName, string CareerCode, IReadOnlyList<AcademicMapPlanDto> Plans);

public sealed record AcademicMapPlanDto(int PlanId, string Name, string Status, bool IsActive, int StudentCount, IReadOnlyList<AcademicMapCourseDto> Courses);

/// <summary>Curso (división): alumnos con asignación vigente y sus materias del ciclo.</summary>
public sealed record AcademicMapCourseDto(
    int DivisionId, string Code, string Name, int YearNumber, string Shift, string? CampusName,
    int StudentCount, IReadOnlyList<AcademicMapSubjectDto> Subjects, IReadOnlyList<long> StudentIds);

/// <summary>Materia dictada en el curso (comisión): docente y alumnos inscriptos (sin los que se dieron de baja).</summary>
public sealed record AcademicMapSubjectDto(
    int CourseSectionId, int CourseId, string CourseName, int Semester, bool IsAnnual, string? TeacherName, int StudentCount,
    int CurrentStudentCount);

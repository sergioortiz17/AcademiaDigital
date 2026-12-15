using AcademiaDigital.Domain.Interfaces.Repositories;
using AcademiaDigital.Domain.Interfaces.Services;
using AcademiaDigital.Application.Interfaces;
using AcademiaDigital.Application.Services;
using AcademiaDigital.Infrastructure.Persistence;
using AcademiaDigital.Infrastructure.Persistence.Repositories;
using AcademiaDigital.Infrastructure.Tenancy;
using AcademiaDigital.Infrastructure.Services;
using AcademiaDigital.Infrastructure.Services.Email;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AcademiaDigital.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Multitenant: base de control + una base académica por institución (AppDbContext por request).
        services.AddTenancy(configuration);

        // Repositorios
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<ISessionRepository, SessionRepository>();
        services.AddScoped<ICertificateRequestRepository, CertificateRequestRepository>();
        services.AddScoped<IStudentPaymentReportRepository, StudentPaymentReportRepository>();
        services.AddScoped<IInstitutionPaymentAccountRepository, InstitutionPaymentAccountRepository>();
        services.AddScoped<ICareerRepository, CareerRepository>();
        services.AddScoped<ICourseRepository, CourseRepository>();
        services.AddScoped<ICourseTypeRepository, CourseTypeRepository>();
        services.AddScoped<IStudyPlanRepository, StudyPlanRepository>();
        services.AddScoped<IStudyPlanCourseRepository, StudyPlanCourseRepository>();
        services.AddScoped<ICoursePrerequisiteRepository, CoursePrerequisiteRepository>();
        services.AddScoped<IStudentAcademicRepository, StudentAcademicRepository>();
        services.AddScoped<IStudentRepository, StudentRepository>();
        services.AddScoped<IStudentCareerRepository, StudentCareerRepository>();
        services.AddScoped<IRematriculationRepository, RematriculationRepository>();
        services.AddScoped<ITeacherRepository, TeacherRepository>();
        services.AddScoped<IProfileContactRepository, ProfileContactRepository>();
        services.AddScoped<AcademiaDigital.Application.Services.IExamSchedulePlanner, Services.ExamSchedulePlanner>();
        services.AddScoped<AcademiaDigital.Application.Interfaces.ITranscriptService, Services.TranscriptService>();
        services.AddScoped<AcademiaDigital.Application.Services.IBulkStudentActionsService, Services.BulkStudentActionsService>();
        services.AddScoped<AcademiaDigital.Application.Interfaces.IStudentReportQuery, Persistence.Queries.StudentReportQuery>();
        services.AddSingleton<AcademiaDigital.Application.Interfaces.IGoogleIdentityVerifier, Services.GoogleIdentityVerifier>();
        services.AddScoped<ITeacherDocumentRepository, TeacherDocumentRepository>();
        services.AddScoped<ITeacherAssignmentRepository, TeacherAssignmentRepository>();
        services.AddScoped<ITeacherCareerRepository, TeacherCareerRepository>();
        services.AddScoped<IAttendanceRepository, AttendanceRepository>();
        services.AddScoped<IGradebookRepository, GradebookRepository>();
        services.AddScoped<IExamTableRepository, ExamTableRepository>();
        services.AddScoped<IAdministrativeRepository, AdministrativeRepository>();
        services.AddScoped<ICooperativeEntityRepository, CooperativeEntityRepository>();
        services.AddScoped<ICommunicationRepository, CommunicationRepository>();
        services.AddScoped<IEnrollmentRepository, EnrollmentRepository>();
        services.AddScoped<IEnrollmentPeriodRepository, EnrollmentPeriodRepository>();
        services.AddScoped<IAdmissionRepository, AdmissionRepository>();
        services.AddScoped<IDivisionRepository, DivisionRepository>();
        services.AddScoped<ITeacherContestRepository, TeacherContestRepository>();
        services.AddScoped<IContestApplicationRepository, ContestApplicationRepository>();
        services.AddScoped<ICourseSectionRepository, CourseSectionRepository>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();

        // Servicios
        services.AddScoped<ITokenService, JwtTokenService>();
        services.AddScoped<IPasswordHasher, PasswordHasher>();

        // Cliente HTTP del microservicio Finance (ADR 0001). Fire-and-forget: nunca bloquea.
        services.AddHttpClient<IFinanceClient, HttpFinanceClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(5); // corto: no queremos demorar la matriculación
        });
        // Parser CSV de planes de estudio (impl con CsvHelper vive acá, en Infrastructure;
        // Application solo conoce la interfaz IStudyPlanCsvParser).
        services.AddScoped<AcademiaDigital.Application.UseCases.StudyPlanImport.IStudyPlanCsvParser,
            AcademiaDigital.Infrastructure.Csv.CsvHelperStudyPlanParser>();
        services.AddScoped<IStudentManagementService, StudentManagementService>();
        // Disco local por defecto; S3 con Storage:Provider=S3 (AWS, varias instancias).
        services.AddFileStorage(configuration);
        // Correo saliente: log en desarrollo, Amazon SES con Email:Provider=Ses (producción).
        services.AddEmailSender(configuration);
        services.AddSingleton<IAdmissionAgreementPdfGenerator, SimpleAdmissionAgreementPdfGenerator>();
        // Scoped (no singleton): escribe vía IFileStorage, que es por institución.
        services.AddScoped<IAdmissionNotificationSender, LocalAdmissionNotificationSender>();
        services.AddSingleton<IAdmissionChallengeVerifier, ConfigurableAdmissionChallengeVerifier>();
        services.AddSingleton<IAttendanceReportGenerator, SimpleAttendanceReportGenerator>();
        services.AddSingleton<ICertificatePdfGenerator, SimpleCertificatePdfGenerator>();

        return services;
    }
}

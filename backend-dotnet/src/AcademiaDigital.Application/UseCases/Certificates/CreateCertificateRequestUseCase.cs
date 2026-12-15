using AcademiaDigital.Application.Interfaces;
using AcademiaDigital.Domain.Entities;
using AcademiaDigital.Domain.Interfaces.Repositories;
using AcademiaDigital.Domain.Services;

namespace AcademiaDigital.Application.UseCases.Certificates;

public class CreateCertificateRequestUseCase(
    ICertificateRequestRepository repository,
    CertificatePolicy policy,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    public Task<CertificateRequestDto> ExecuteAsync(
        long userId,
        string certificateType,
        long? studentCareerId = null,
        long? examRegistrationId = null,
        CancellationToken ct = default)
        => unitOfWork.ExecuteInSerializableTransactionAsync(async transactionCt =>
        {
            var kind = policy.ParseKind(certificateType);

            if (kind == CertificateKind.ActiveTeacher)
            {
                var teacher = await repository.GetTeacherRecordAsync(userId, transactionCt)
                    ?? throw new KeyNotFoundException("Docente no encontrado.");
                policy.EnsureTeacherEligible(teacher);
                if (await repository.HasActiveTeacherRequestAsync(userId, kind, transactionCt))
                    throw new InvalidOperationException("Ya existe una solicitud activa para este certificado.");

                var teacherRequest = await repository.CreateAsync(new CertificateRequest
                {
                    UserId = userId,
                    CertificateType = policy.DisplayName(kind),
                    Kind = kind,
                    Status = CertificateStatus.Pending,
                    CreatedAt = timeProvider.GetUtcNow().UtcDateTime
                }, transactionCt);
                return GetCertificateRequestsUseCase.Map(teacherRequest);
            }

            // Permiso de examen sin mesa indicada: se usa la próxima mesa abierta a la que está inscripto.
            if (kind == CertificateKind.ExamPermit && examRegistrationId is null)
                examRegistrationId = await repository.FindNextOpenExamRegistrationIdAsync(
                        userId, studentCareerId, timeProvider.GetUtcNow().UtcDateTime, transactionCt)
                    ?? throw new InvalidOperationException(
                        "No tiene inscripciones a mesas de examen abiertas. Inscríbase a una mesa antes de pedir el certificado de examen.");

            var academic = await repository.GetAcademicRecordAsync(
                userId, studentCareerId, examRegistrationId, transactionCt)
                ?? throw new KeyNotFoundException("Carrera del alumno no encontrada.");
            policy.EnsureEligible(kind, academic, examRegistrationId);
            if (await repository.HasActiveRequestAsync(
                    userId, academic.StudentCareerId, kind, examRegistrationId, transactionCt))
                throw new InvalidOperationException("Ya existe una solicitud activa para este certificado.");

            var request = await repository.CreateAsync(new CertificateRequest
            {
                UserId = userId,
                CertificateType = policy.DisplayName(kind),
                Kind = kind,
                StudentCareerId = academic.StudentCareerId,
                ExamRegistrationId = examRegistrationId,
                Status = CertificateStatus.Pending,
                CreatedAt = timeProvider.GetUtcNow().UtcDateTime
            }, transactionCt);
            return GetCertificateRequestsUseCase.Map(request);
        }, ct);
}

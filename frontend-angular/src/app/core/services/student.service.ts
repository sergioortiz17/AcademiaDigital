import { Injectable } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable, forkJoin, of } from 'rxjs';
import { map, switchMap } from 'rxjs/operators';
import { environment } from '../../../environments/environment';

export interface Student {
  id: number;
  userId: number;
  userEmail: string;
  userName: string;
  careerId: number;
  careerName: string;
  legajoNumber: string;
  enrollmentDate: string;
  status: string;
  currentStudyPlanId: number;
  currentStudyPlanName: string;
}

export interface StudentListItem {
  id: number;
  userId: number;
  dni: string | null;
  fullName: string;
  legajoNumber: string;
  status: string;
  careerId: number;
  careerName: string;
  academicYear: number | null;
  yearNumber: number | null;
  divisionId: number | null;
  divisionName: string | null;
}

export interface StudentRecord {
  student: {
    id: number;
    legajoNumber: string;
    status: string;
    enrollmentDate: string;
  };
  address: {
    addressLine: string | null;
    city: string | null;
    province: string | null;
    postalCode: string | null;
  };
  emergencyContact: {
    name: string | null;
    relationship: string | null;
    phone: string | null;
  };
  personalData: {
    dni: string | null;
    firstName: string;
    lastName: string | null;
    email: string;
    cuil: string | null;
    birthDate: string | null;
    phone: string;
  };
}

export interface UpdateStudentRequest {
  legajoNumber: string;
  addressLine: string | null;
  city: string | null;
  province: string | null;
  postalCode: string | null;
  emergencyContactName: string | null;
  emergencyContactRelationship: string | null;
  emergencyContactPhone: string | null;
}

export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  total: number;
}

/** Debe coincidir con CreateAcademicAssignmentRequest del backend. */
export interface CreateAcademicAssignmentRequest {
  careerId: number;
  studyPlanId: number;
  divisionId: number;
  academicYear: number;
  yearNumber: number;
  reason?: string | null;
}

export interface AcademicAssignment {
  id: number;
  studentId: number;
  careerId: number;
  studyPlanId: number;
  divisionId: number | null;
}

/** Una correlativa faltante para una materia (del cálculo real de elegibilidad del backend). */
export interface MissingPrerequisite {
  courseId: number;
  code: string;
  name: string;
  prerequisiteType: string;   // 'Strict' | 'Soft'
  requiredStatus: string;
  currentStatus: string | null;
}

/** Materia del plan con su estado de elegibilidad calculado por el backend
 *  (misma fuente de verdad que la validación real de inscripción). */
export interface EligibleCourse {
  courseId: number;
  studyPlanCourseId: number;
  code: string;
  name: string;
  yearNumber: number;
  semester: number;
  eligibilityStatus: 'Eligible' | 'EligibleWithWarning' | 'BlockedByStrictPrerequisite' | 'AlreadyApproved' | 'AlreadyEnrolled';
  missingPrerequisites: MissingPrerequisite[];
}

export interface StudentCourseProgress {
  courseId: number;
  code: string;
  name: string;
  yearNumber: number;
  semester: number;
  academicStatus: string;
  // Estado real sin agrupar: Enrolled | Regularized | Failed | Approved | Promoted | null
  enrollmentStatus: string | null;
  finalGrade: number | null;
  academicYear: number | null;
  /** Cuatrimestre en que cursa; puede diferir del que figura en el plan (semester). */
  enrollmentSemester?: number | null;
}

export interface StudentAcademicProgress {
  studentId: number;
  careerId: number;
  careerName: string;
  studyPlanId: number;
  studyPlanName: string;
  totalCourses: number;
  approvedCourses: number;
  inProgressCourses: number;
  pendingCourses: number;
  progressPercentage: number;
  courses: StudentCourseProgress[];
}

export interface StudentExamTable {
  examTable: {
    courseId: number;
    academicYear: number;
    examDateUtc: string;
    status: string;
  };
  registrationId: number | null;
  attemptNumber: number | null;
  result: {
    grade: number | null;
    outcome: string;
  } | null;
}

@Injectable({
  providedIn: 'root'
})
export class StudentService {

  private baseURL = environment.apiServer;

  constructor(private readonly http: HttpClient) {}

  /** Ficha completa del alumno (incluye currentStudyPlanId) */
  getStudent(studentId: number): Observable<Student> {
    return this.http.get<Student>(`${this.baseURL}v1/students/${studentId}`);
  }

  getStudentRecord(studentId: number): Observable<StudentRecord> {
    return this.http.get<StudentRecord>(`${this.baseURL}v1/students/${studentId}/record`);
  }

  updateStudent(studentId: number, request: UpdateStudentRequest): Observable<StudentListItem> {
    return this.http.put<StudentListItem>(`${this.baseURL}v1/students/${studentId}`, request);
  }

  updateEmergencyContactPhone(studentId: number, emergencyContactPhone: string | null): Observable<void> {
    return this.http.patch<void>(`${this.baseURL}v1/students/${studentId}/emergency-contact`, {
      emergencyContactPhone
    });
  }

  /** Listado paginado de alumnos*/
  searchStudents(search?: string, careerId?: number, page = 1, pageSize = 50): Observable<PagedResult<StudentListItem>> {
    let params = new HttpParams().set('page', page).set('pageSize', pageSize);
    if (search) params = params.set('search', search);
    if (careerId != null) params = params.set('careerId', careerId);
    return this.http.get<PagedResult<StudentListItem>>(`${this.baseURL}v1/students`, { params });
  }

  /** Crea el vínculo alumno-comisión (StudentAcademicAssignment). Backend valida carrera y deduplica. */
  /** Todos los alumnos de una carrera (la API devuelve como máximo 100 por página). */
  getAllStudentsOfCareer(careerId: number): Observable<StudentListItem[]> {
    const pageSize = 100;
    return this.searchStudents(undefined, careerId, 1, pageSize).pipe(
      switchMap(first => {
        const pages = Math.ceil(first.total / pageSize);
        if (pages <= 1) return of(first.items);
        const rest = Array.from({ length: pages - 1 }, (_, i) => this.searchStudents(undefined, careerId, i + 2, pageSize));
        return forkJoin(rest).pipe(map(more => [...first.items, ...more.flatMap(p => p.items)]));
      })
    );
  }

  /** Asigna varios alumnos a un curso; informa los asignados y el motivo de cada uno que falló. */
  assignStudentsToDivision(careerId: number, divisionId: number, studentIds: number[], reason?: string | null):
    Observable<{ success: boolean; assigned: number[]; failed: { studentId: number; reason: string }[] }> {
    return this.http.post<{ success: boolean; assigned: number[]; failed: { studentId: number; reason: string }[] }>(
      `${this.baseURL}v1/careers/${careerId}/divisions/${divisionId}/students`, { studentIds, reason: reason ?? null });
  }

  assignAcademic(studentId: number, request: CreateAcademicAssignmentRequest): Observable<AcademicAssignment> {
    return this.http.post<AcademicAssignment>(`${this.baseURL}v1/students/${studentId}/academic-assignments`, request);
  }

  /** Materias del plan del alumno con su estado de elegibilidad */
  getMyEligibleCourses(careerId?: number): Observable<EligibleCourse[]> {
    let params = new HttpParams();
    if (careerId != null) params = params.set('careerId', careerId);
    return this.http.get<EligibleCourse[]>(`${this.baseURL}v1/students/me/eligible-courses`, { params });
  }

  /** Historial académico del alumno: materias del plan con su estado real por materia */
  getMyAcademicProgress(careerId?: number): Observable<StudentAcademicProgress> {
    let params = new HttpParams();
    if (careerId != null) params = params.set('careerId', careerId);
    return this.http.get<StudentAcademicProgress>(`${this.baseURL}v1/students/me/academic-progress`, { params });
  }

  getMyExamTables(): Observable<StudentExamTable[]> {
    return this.http.get<StudentExamTable[]>(`${this.baseURL}v1/exam-tables/me`);
  }
}
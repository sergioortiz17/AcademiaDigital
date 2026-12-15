import { Injectable } from '@angular/core';

import { HttpClient } from '@angular/common/http';

import { Observable } from 'rxjs';

import { environment } from '../../../environments/environment';

export interface Career {
  success: boolean;
  id: number;
  name: string;
  code: string;
  description: string;
  totalCredits: number;
  durationYears: number;
  isActive: boolean;
  createdAt: string;
  courseCount?: number;
}

export interface CreateCareerPayload {
  name: string;
  code: string;
  description?: string;
  totalCredits: number;
  durationYears: number;
}

export interface StudyPlan {
  id: number;
  careerId: number;
  code: string;
  name: string;
  versionNumber: number;
  status: 'Draft' | 'Active' | 'Archived';
  effectiveFrom: string | null;
  effectiveTo: string | null;
  isActive: boolean;
  /** Archivo propio del plan (imagen o PDF) cargado por Administración; si no hay, se dibuja el plan. */
  hasDiagramFile?: boolean;
  diagramFileName?: string | null;
  diagramContentType?: string | null;
  diagramUpdatedAt?: string | null;
}

/** Plan agrupado por año y cuatrimestre (GET .../study-plans/{id}/courses-grouped). */
export interface GroupedStudyPlan {
  careerId: number;
  careerName: string;
  studyPlanId: number;
  studyPlanName: string;
  versionNumber: number;
  years: Array<{
    yearNumber: number;
    semesters: Array<{ semester: number; courses: GroupedStudyPlanCourse[] }>;
  }>;
}

export interface GroupedStudyPlanCourse {
  courseId: number;
  studyPlanCourseId: number;
  code: string;
  name: string;
  courseType: string;
  yearNumber: number;
  semester: number;
  isMandatory: boolean;
  sortOrder: number;
  isAnnual: boolean;
  workloadHours: number | null;
  prerequisites: Array<{
    courseId: number;
    prerequisiteCourseId: number;
    prerequisiteCourseCode: string;
    prerequisiteCourseName: string;
    prerequisiteType: string;
    minimumRequiredStatus: string;
  }>;
}

export interface CareerDivision {
  id: number;
  careerId: number;
  code: string;
  name: string;
  academicYear: number;
  yearNumber: number;
  shift: string;
  isActive: boolean;
  /** Escuela donde se dicta; null en cursos anteriores a las escuelas. */
  campusId?: number | null;
  campusName?: string | null;
}

/** Escuela (sede) del instituto. */
/** Mapa académico (GET /academic-map): carrera → plan → curso → materia, con conteos de alumnos. */
export interface AcademicMapSubject {
  courseSectionId: number; courseId: number; courseName: string;
  semester: number; isAnnual: boolean; teacherName: string | null;
  /** Inscriptos en la comisión, vengan del curso que vengan (histórico, con recursantes). */
  studentCount: number;
  /** Inscriptos que están asignados hoy a este curso (actuales). */
  currentStudentCount: number;
}
export interface AcademicMapCourse {
  divisionId: number; code: string; name: string; yearNumber: number; shift: string;
  campusName: string | null; studentCount: number; subjects: AcademicMapSubject[];
  /** Alumnos asignados hoy al curso. */
  studentIds: number[];
}
export interface AcademicMapPlan {
  planId: number; name: string; status: string; isActive: boolean; studentCount: number; courses: AcademicMapCourse[];
}
export interface AcademicMapCareer { careerId: number; careerName: string; careerCode: string; plans: AcademicMapPlan[]; }

export interface Campus {
  id: number;
  name: string;
  address: string | null;
  isActive: boolean;
}

export interface StudyPlanCourse {
  id: number;
  studyPlanId: number;
  courseId: number;
  courseCode: string;
  courseName: string;
  yearNumber: number;
  semester: number;
  isAnnual: boolean;
  sortOrder: number;
  isMandatory: boolean;
  credits: number | null;
  workloadHours: number | null;
  courseType: string | null;
}

export interface CsvRowError {
  row: number;
  error: string;
}

export interface StudyPlanImportResult {
  success: boolean;
  studyPlanId?: number;
  coursesCreated?: number;
  prerequisitesCreated?: number;
  errors?: CsvRowError[];
}

export interface FieldChange {
  field: string;
  oldValue: string | null;
  newValue: string | null;
}

export interface PrerequisiteChanges {
  added: string[];
  removed: string[];
}

export interface CourseDiffItem {
  courseCode: string;
  name: string;
  yearNumber: number;
  semester: number;
  isAnnual?: boolean;
  courseTypeCode: string | null;
  workloadHours: number | null;
  isMandatory: boolean;
  prerequisites: string[];
}

export interface ModifiedCourseDiff {
  courseCode: string;
  name: string;
  fieldChanges: FieldChange[];
  prerequisiteChanges: PrerequisiteChanges | null;
}

export interface StudyPlanDiff {
  studyPlanAId: number;
  studyPlanBId: number | null;
  addedCourses: CourseDiffItem[];
  removedCourses: CourseDiffItem[];
  modifiedCourses: ModifiedCourseDiff[];
  unchangedCourseCount: number;
}

@Injectable({
  providedIn: 'root'
})
export class CareerService {
  private baseURL = environment.apiServer;

  constructor(private http: HttpClient) {}

  getCareers(): Observable<Career[]> {
    return this.http.get<Career[]>(`${this.baseURL}v1/careers`);
  }

  createCareer(payload: CreateCareerPayload): Observable<Career> {
    return this.http.post<Career>(`${this.baseURL}v1/careers`, payload);
  }

  deleteCareer(id: number): Observable<void> {
    return this.http.delete<void>(`${this.baseURL}v1/careers/${id}`);
  }

  getStudyPlanGrouped(careerId: number, studyPlanId: number): Observable<GroupedStudyPlan> {
    return this.http.get<GroupedStudyPlan>(`${this.baseURL}v1/careers/${careerId}/study-plans/${studyPlanId}/courses-grouped`);
  }

  /** Archivo propio del plan (imagen o PDF). Se pide como blob porque necesita la sesión. */
  getStudyPlanDiagramFile(careerId: number, studyPlanId: number): Observable<Blob> {
    return this.http.get(`${this.baseURL}v1/careers/${careerId}/study-plans/${studyPlanId}/diagram`, { responseType: 'blob' });
  }

  uploadStudyPlanDiagram(careerId: number, studyPlanId: number, file: File): Observable<StudyPlan> {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.http.put<StudyPlan>(`${this.baseURL}v1/careers/${careerId}/study-plans/${studyPlanId}/diagram`, form);
  }

  removeStudyPlanDiagram(careerId: number, studyPlanId: number): Observable<StudyPlan> {
    return this.http.delete<StudyPlan>(`${this.baseURL}v1/careers/${careerId}/study-plans/${studyPlanId}/diagram`);
  }

  getStudyPlans(careerId: number): Observable<StudyPlan[]> {
    return this.http.get<StudyPlan[]>(`${this.baseURL}v1/careers/${careerId}/study-plans`);
  }

  getAcademicMap(academicYear: number, campusId: number | null): Observable<AcademicMapCareer[]> {
    const params: Record<string, string | number> = { academicYear };
    if (campusId != null) params['campusId'] = campusId;
    return this.http.get<AcademicMapCareer[]>(`${this.baseURL}v1/academic-map`, { params });
  }

  getCampuses(includeInactive = false): Observable<Campus[]> {
    return this.http.get<Campus[]>(`${this.baseURL}v1/campuses`, { params: { includeInactive } });
  }

  saveCampus(id: number | null, request: { name: string; address: string | null }): Observable<Campus> {
    return id == null
      ? this.http.post<Campus>(`${this.baseURL}v1/campuses`, request)
      : this.http.put<Campus>(`${this.baseURL}v1/campuses/${id}`, request);
  }

  deactivateCampus(id: number): Observable<void> {
    return this.http.delete<void>(`${this.baseURL}v1/campuses/${id}`);
  }

  getDivisions(careerId: number): Observable<CareerDivision[]> {
    return this.http.get<CareerDivision[]>(`${this.baseURL}v1/careers/${careerId}/divisions`);
  }

  getStudyPlanCourses(studyPlanId: number): Observable<StudyPlanCourse[]> {
    return this.http.get<StudyPlanCourse[]>(`${this.baseURL}v1/study-plans/${studyPlanId}/courses`);
  }

  importStudyPlanCsv(careerId: number, formData: FormData): Observable<StudyPlanImportResult> {
    return this.http.post<StudyPlanImportResult>(
      `${this.baseURL}v1/careers/${careerId}/study-plans/import`,
      formData
    );
  }

  previewStudyPlanDiff(careerId: number, studyPlanId: number, formData: FormData): Observable<StudyPlanDiff> {
    return this.http.post<StudyPlanDiff>(
      `${this.baseURL}v1/careers/${careerId}/study-plans/${studyPlanId}/diff-preview`,
      formData
    );
  }

  diffStudyPlans(planAId: number, planBId: number): Observable<StudyPlanDiff> {
    return this.http.get<StudyPlanDiff>(`${this.baseURL}v1/study-plans/${planAId}/diff/${planBId}`);
  }
}

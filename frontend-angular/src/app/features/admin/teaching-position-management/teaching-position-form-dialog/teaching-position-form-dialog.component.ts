import { ChangeDetectorRef, Component, Inject, OnInit } from '@angular/core';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { CareerService, Career, StudyPlanCourse } from '../../../../core/services/career.service';
import { CourseService, Course } from '../../../../core/services/course.service';
import { CommissionService, Commission } from '../../../../core/services/commission.service';
import { SaveTeachingPositionRequest, TeachingPosition } from '../../../../core/services/teaching-position.service';
import { Router } from '@angular/router';
import { of, switchMap } from 'rxjs';
import { allowedAcademicYears } from '../../../../core/utils/academic-cycle';

export interface TeachingPositionFormDialogData {
  position: TeachingPosition | null;
}

const POSITION_TYPES = [
  { value: 'Titular', label: 'Titular' },
  { value: 'Adjunct', label: 'Adjunto' },
  { value: 'JTP', label: 'Jefe de Trabajos Prácticos' },
  { value: 'Assistant', label: 'Ayudante' }
];

@Component({
  selector: 'app-teaching-position-form-dialog',
  templateUrl: './teaching-position-form-dialog.component.html',
  styleUrls: ['./teaching-position-form-dialog.component.scss'],
  standalone: false
})
export class TeachingPositionFormDialogComponent implements OnInit {
  isEdit: boolean;
  positionTypes = POSITION_TYPES;

  careers: Career[] = [];
  courses: Course[] = [];
  commissions: Commission[] = [];
  /** Materias del plan vigente: dicen si la materia elegida es anual. */
  private planCourses: StudyPlanCourse[] = [];

  selectedCareerId: number | null = null;
  courseId: number | null = null;
  commissionId: number | null = null;
  academicYear = new Date().getFullYear();
  /** Años permitidos para una comisión nueva; al editar se respeta el año que ya tenía. */
  readonly years = allowedAcademicYears();
  private originalYear: number | null = null;
  semester = 1;
  positionType = 'Titular';
  maxStudents = 30;

  constructor(
    public dialogRef: MatDialogRef<TeachingPositionFormDialogComponent>,
    private readonly router: Router,
    @Inject(MAT_DIALOG_DATA) public data: TeachingPositionFormDialogData,
    private readonly careerService: CareerService,
    private readonly courseService: CourseService,
    private readonly commissionService: CommissionService,
    private readonly cdr: ChangeDetectorRef
  ) {
    this.isEdit = !!data.position;
    if (data.position) {
      this.courseId = data.position.courseId;
      this.commissionId = data.position.divisionId;
      this.academicYear = data.position.academicYear;
      this.originalYear = data.position.academicYear;
      this.semester = data.position.semester;
      this.positionType = data.position.positionType;
      this.maxStudents = data.position.maxStudents;
    }
  }

  ngOnInit(): void {
    if (!this.isEdit) {
      this.careerService.getCareers().subscribe(careers => {
        this.careers = careers;
        this.cdr.detectChanges();
      });
    }
  }

  onCareerChange(): void {
    this.courseId = null;
    this.commissionId = null;
    this.courses = [];
    this.commissions = [];
    this.planCourses = [];
    const careerId = this.selectedCareerId;
    if (!careerId) return;

    this.careerService.getStudyPlans(careerId).pipe(
      switchMap(plans => {
        const plan = plans.find(p => p.status === 'Active' && p.isActive);
        return plan ? this.careerService.getStudyPlanCourses(plan.id) : of([] as StudyPlanCourse[]);
      })
    ).subscribe(courses => {
      if (this.selectedCareerId !== careerId) return;
      this.planCourses = courses;
      this.onCourseChange();
      this.cdr.detectChanges();
    });

    this.courseService.getCoursesByCareer(careerId).subscribe(courses => {
      this.courses = courses;
      this.cdr.detectChanges();
    });
    this.commissionService.getCommissions(careerId).subscribe(commissions => {
      this.commissions = commissions;
      this.cdr.detectChanges();
    });
  }

  /** La materia es anual: no se elige cuatrimestre (el servidor también toma el régimen del plan). */
  get isAnnual(): boolean {
    if (this.isEdit) return !!this.data.position?.isAnnual;
    return !!this.planCourses.find(c => c.courseId === this.courseId)?.isAnnual;
  }

  /** Al elegir la materia, propone el cuatrimestre que figura en el plan. */
  onCourseChange(): void {
    const planned = this.planCourses.find(c => c.courseId === this.courseId);
    if (planned) this.semester = planned.isAnnual ? 1 : planned.semester;
  }

  get yearAllowed(): boolean {
    return this.academicYear === this.originalYear
      || (this.academicYear >= this.years.min && this.academicYear <= this.years.max);
  }

  get isValid(): boolean {
    if (!this.isEdit && (!this.courseId || !this.commissionId)) return false;
    return this.yearAllowed && (this.semester === 1 || this.semester === 2) && this.maxStudents > 0;
  }

  cancel(): void {
    this.dialogRef.close(null);
  }

  confirm(): void {
    if (!this.isValid) return;
    const request: SaveTeachingPositionRequest = {
      courseId: this.courseId!,
      divisionId: this.commissionId!,
      academicYear: this.academicYear,
      semester: this.semester,
      positionType: this.positionType,
      maxStudents: this.maxStudents
    };
    this.dialogRef.close(request);
  }

  /** Cierra el diálogo y abre Cursos con la carrera elegida, para crear el curso que falta. */
  goToCreateCourse(): void {
    this.dialogRef.close(null);
    this.router.navigate(['/app/admin/commissions'], { queryParams: { careerId: this.selectedCareerId } });
  }
}

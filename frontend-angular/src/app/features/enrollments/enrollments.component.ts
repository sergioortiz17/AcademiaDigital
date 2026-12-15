import { ChangeDetectorRef, Component, OnInit } from '@angular/core';
import { EnrollmentService, MyEnrollmentPeriodDto } from '../../core/services/enrollment. service';
import { StudentService } from '../../core/services/student.service';

@Component({
  selector: 'app-enrollments',
  templateUrl: './enrollments.component.html',
  styleUrls: ['./enrollments.component.scss'],
  standalone: false
})
export class EnrollmentsComponent implements OnInit {
  showMyEnrollments = false;

  /** Carrera y plan del alumno, para mostrar su plan de estudios. */
  planCareerId: number | null = null;
  planStudyPlanId: number | null = null;

  myEnrollments: MyEnrollmentPeriodDto[] = [];
  loadingMyEnrollments = false;
  myEnrollmentsError = '';

  constructor(
    private readonly enrollmentService: EnrollmentService,
    private readonly cdr: ChangeDetectorRef,
    private readonly studentService: StudentService
  ) {}

  ngOnInit(): void {
    this.studentService.getMyAcademicProgress().subscribe({
      next: progress => {
        this.planCareerId = progress.careerId;
        this.planStudyPlanId = progress.studyPlanId;
        this.cdr.markForCheck();
      },
      error: () => this.cdr.markForCheck()
    });
  }

  openMyEnrollments(): void {
    if (this.loadingMyEnrollments) return;
    this.loadingMyEnrollments = true;
    this.myEnrollmentsError = '';
    this.enrollmentService.getMyEnrollments().subscribe({
      next: res => {
        this.myEnrollments = res.data;
        this.loadingMyEnrollments = false;
        this.showMyEnrollments = true;   // panel opens only after data is ready
        this.cdr.markForCheck();
      },
      error: () => {
        this.myEnrollmentsError = 'No se pudieron cargar tus inscripciones.';
        this.loadingMyEnrollments = false;
        this.showMyEnrollments = true;
        this.cdr.markForCheck();
      }
    });
  }

  backToPlan(): void {
    this.showMyEnrollments = false;
    this.myEnrollments = [];
    this.myEnrollmentsError = '';
  }

  printEnrollment(item: MyEnrollmentPeriodDto): void {
    const esc = (value: unknown) => String(value ?? '').replace(/[&<>"']/g, ch => (
      { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' } as Record<string, string>)[ch]);
    const courseList = item.courseNames.map(c => `<li>${esc(c)}</li>`).join('');
    // Sin charset declarado el navegador lee el archivo como Latin-1 y rompe tildes y eñes.
    const html = `
      <!DOCTYPE html><html lang="es"><head>
      <meta charset="utf-8">
      <title>Constancia de inscripción</title>
      <style>
        body { font-family: Arial, sans-serif; padding: 32px; max-width: 700px; margin: 0 auto; }
        h2 { color: #1565c0; border-bottom: 2px solid #1565c0; padding-bottom: 8px; }
        .meta { color: #555; margin-bottom: 16px; }
        ul { line-height: 2; }
        .footer { margin-top: 48px; color: #888; font-size: 12px; }
      </style></head><body>
      <h2>Instituto Técnico Superior Córdoba</h2>
      <h3>Constancia de Inscripción</h3>
      <div class="meta">
        <p><strong>Año académico:</strong> ${item.academicYear} — ${this.semesterLabel(item.semester)}</p>
        <p><strong>Turno:</strong> ${esc(item.shift ?? '-')}</p>
        <p><strong>Fecha de inscripción:</strong> ${new Date(item.enrollmentDate).toLocaleDateString('es-AR')}</p>
      </div>
      <p><strong>Materias inscriptas:</strong></p>
      <ul>${courseList}</ul>
      <div class="footer">Documento generado el ${new Date().toLocaleDateString('es-AR')}</div>
      </body></html>`;

    const blob = new Blob([html], { type: 'text/html;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const win = window.open(url, '_blank');
    if (win) {
      win.addEventListener('load', () => {
        win.print();
        URL.revokeObjectURL(url);
      });
    }
  }

  cancelEnrollment(item: MyEnrollmentPeriodDto): void {
    if (!item.periodId) {
      alert('No se puede dar de baja: período no encontrado.');
      return;
    }
    if (!confirm(`¿Cancelar tu inscripción del ${item.academicYear} - ${this.semesterLabel(item.semester)}?\nSe eliminarán todas las materias inscriptas.`)) return;
    this.enrollmentService.cancelMyEnrollment(item.periodId).subscribe({
      next: () => {
        this.myEnrollments = this.myEnrollments.filter(e => e.periodId !== item.periodId);
        this.cdr.markForCheck();
      },
      error: err => alert(err.message || 'No se pudo cancelar la inscripción.')
    });
  }

  semesterLabel(s: number): string {
    return s === 1 ? '1.er cuatrimestre' : '2.º cuatrimestre';
  }
}

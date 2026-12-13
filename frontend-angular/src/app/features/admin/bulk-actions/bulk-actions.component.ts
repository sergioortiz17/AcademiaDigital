import { ActivatedRoute } from '@angular/router';
import { ChangeDetectorRef, Component, OnInit } from '@angular/core';
import Swal from 'sweetalert2';
import { Career, CareerDivision, CareerService } from '../../../core/services/career.service';
import { StudentListItem, StudentService } from '../../../core/services/student.service';
import { BulkActionsService, BulkEnrollResult, BulkGraduateResult } from '../../../core/services/bulk-actions.service';
import { isoDateMemo, toIsoDate } from '../../../core/dates/ar-date-adapter';

/**
 * Acciones masivas: egresar alumnos con fecha e inscribir un curso en las materias de su año.
 * Desde el botón "Inscribir en materias" de Cursos (?accion=inscribir-division&careerId=) muestra
 * solo la inscripción, con la carrera ya elegida.
 */
@Component({
  selector: 'app-bulk-actions',
  templateUrl: './bulk-actions.component.html',
  styleUrls: ['./bulk-actions.component.scss'],
  standalone: false
})
export class BulkActionsComponent implements OnInit {
  careers: Career[] = [];

  // --- Egreso ---
  graduateCareerId: number | null = null;
  students: StudentListItem[] = [];
  selected = new Set<number>();
  search = '';
  onlyFinalYear = true;
  graduatedOn: string | null = toIsoDate(new Date());
  private readonly graduatedOnMemo = isoDateMemo();
  /**
   * Fecha de egreso con calendario (DD/MM/AAAA); queda null si se escribe una fecha inválida.
   * El getter devuelve siempre la misma instancia mientras el texto no cambie: un Date nuevo en
   * cada lectura reprograma la detección de cambios de ngModel sin fin y traba la pantalla.
   */
  get graduatedOnDate(): Date | null { return this.graduatedOnMemo(this.graduatedOn); }
  set graduatedOnDate(value: Date | null) { this.graduatedOn = toIsoDate(value); }
  reason = '';
  loadingStudents = false;
  graduating = false;
  graduateResult: BulkGraduateResult | null = null;

  // --- Inscripción de un curso ---
  enrollCareerId: number | null = null;
  /** Curso que llega desde "Asignar curso a alumnos" (?divisionId=). */
  private presetDivisionId: number | null = null;
  divisions: CareerDivision[] = [];
  divisionId: number | null = null;
  semester = 1;
  enrolling = false;
  enrollResult: BulkEnrollResult | null = null;

  errorMsg = '';

  constructor(
    private readonly careerService: CareerService,
    private readonly studentService: StudentService,
    private readonly bulk: BulkActionsService,
    private readonly cdr: ChangeDetectorRef,
    private readonly route: ActivatedRoute
  ) {}

  /** 'all' desde el menú (egreso e inscripción por curso); 'enroll' desde el botón de Cursos. */
  mode: 'all' | 'enroll' = 'all';

  ngOnInit(): void {
    const query = this.route.snapshot.queryParamMap;
    this.mode = query.get('accion') === 'inscribir-division' ? 'enroll' : 'all';
    const presetCareerId = Number(query.get('careerId')) || null;
    this.presetDivisionId = Number(query.get('divisionId')) || null;
    this.careerService.getCareers().subscribe(careers => {
      this.careers = careers;
      if (this.mode === 'enroll' && presetCareerId && careers.some(c => c.id === presetCareerId)) {
        this.enrollCareerId = presetCareerId;
        this.loadDivisions();
      }
      this.cdr.markForCheck();
    });
  }

  // ---------- Egreso ----------
  loadStudents(): void {
    if (this.graduateCareerId == null) return;
    this.loadingStudents = true;
    this.selected.clear();
    this.graduateResult = null;
    this.studentService.getAllStudentsOfCareer(this.graduateCareerId).subscribe({
      next: students => {
        this.students = students.filter(s => s.status !== 'Graduated' && s.status !== 'Withdrawn');
        this.loadingStudents = false;
        this.cdr.markForCheck();
      },
      error: err => {
        this.errorMsg = err?.message || 'No se pudieron cargar los alumnos.';
        this.loadingStudents = false;
        this.cdr.markForCheck();
      }
    });
  }

  get maxYear(): number {
    return Math.max(0, ...this.students.map(s => s.yearNumber ?? 0));
  }

  get visibleStudents(): StudentListItem[] {
    const term = this.search.trim().toLowerCase();
    return this.students
      .filter(s => !this.onlyFinalYear || this.maxYear === 0 || s.yearNumber === this.maxYear)
      .filter(s => !term || s.fullName.toLowerCase().includes(term) || (s.legajoNumber ?? '').includes(term) || (s.dni ?? '').includes(term));
  }

  toggle(id: number, checked: boolean): void {
    if (checked) this.selected.add(id); else this.selected.delete(id);
  }

  get allVisibleSelected(): boolean {
    return this.visibleStudents.length > 0 && this.visibleStudents.every(s => this.selected.has(s.id));
  }

  toggleAll(checked: boolean): void {
    for (const s of this.visibleStudents) this.toggle(s.id, checked);
  }

  async graduate(): Promise<void> {
    if (this.selected.size === 0 || this.reason.trim().length < 3) return;
    const confirm = await Swal.fire({
      icon: 'question',
      titleText: `¿Marcar ${this.selected.size} alumno(s) como egresados?`,
      text: `Fecha de egreso: ${(this.graduatedOn ?? '').split('-').reverse().join('/')}. Queda registrado en el historial de cada alumno.`,
      showCancelButton: true, confirmButtonText: 'Sí, egresar', cancelButtonText: 'Cancelar'
    });
    if (!confirm.isConfirmed) return;
    this.graduating = true;
    this.bulk.graduate([...this.selected], this.graduatedOn!, this.reason.trim()).subscribe({
      next: result => {
        this.graduateResult = result;
        this.graduating = false;
        this.loadStudents();
      },
      error: err => {
        this.errorMsg = err?.message || 'No se pudo registrar el egreso.';
        this.graduating = false;
        this.cdr.markForCheck();
      }
    });
  }

  studentName(id: number): string {
    return this.students.find(s => s.id === id)?.fullName ?? `#${id}`;
  }

  // ---------- Inscripción ----------
  loadDivisions(): void {
    this.divisionId = null;
    this.divisions = [];
    if (this.enrollCareerId == null) return;
    this.careerService.getDivisions(this.enrollCareerId).subscribe(divisions => {
      this.divisions = divisions.filter(d => d.isActive)
        .sort((a, b) => b.academicYear - a.academicYear || a.yearNumber - b.yearNumber || a.name.localeCompare(b.name));
      if (this.presetDivisionId && this.divisions.some(d => d.id === this.presetDivisionId)) this.divisionId = this.presetDivisionId;
      this.presetDivisionId = null;
      this.cdr.markForCheck();
    });
  }

  async enroll(): Promise<void> {
    const division = this.divisions.find(d => d.id === this.divisionId);
    if (!division) return;
    const confirm = await Swal.fire({
      icon: 'question',
      titleText: `¿Inscribir al curso ${division.code}?`,
      text: `Todos los alumnos asignados al curso quedan inscriptos en las materias de ${division.yearNumber}.º año `
        + `del ${this.semester === 1 ? '1.er cuatrimestre (y las anuales)' : '2.º cuatrimestre'} de ${division.academicYear}. Las inscripciones que ya existen no se duplican.`,
      showCancelButton: true, confirmButtonText: 'Inscribir', cancelButtonText: 'Cancelar'
    });
    if (!confirm.isConfirmed) return;
    this.enrolling = true;
    this.enrollResult = null;
    this.bulk.enrollDivision(division.id, this.semester).subscribe({
      next: result => {
        this.enrollResult = result;
        this.enrolling = false;
        this.cdr.markForCheck();
      },
      error: err => {
        this.errorMsg = err?.message || 'No se pudo inscribir al curso.';
        this.enrolling = false;
        this.cdr.markForCheck();
      }
    });
  }
}

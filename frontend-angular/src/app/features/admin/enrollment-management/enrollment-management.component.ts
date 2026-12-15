import { ChangeDetectorRef, Component, OnInit } from '@angular/core';
import { Router } from '@angular/router';
import { MatDialog } from '@angular/material/dialog';
import { forkJoin, of } from 'rxjs';
import { map, catchError, timeout } from 'rxjs/operators';
import { EnrollmentService, EnrollmentPeriodDto, OpenPeriodRequest, PeriodCommissionCoverageDto, CommissionCoverageGap} from '../../../core/services/enrollment. service';
import { CareerService, Career } from '../../../core/services/career.service';
import { SubjectService, StudyPlan } from '../../../core/services/subject.service';
import { CommissionService, UpsertCommissionRequest } from '../../../core/services/commission.service';
import { CommissionFormDialogComponent, CommissionFormDialogData} from '../commission-management/commission-form-dialog/commission-form-dialog.component';
import Swal from 'sweetalert2';

@Component({
  selector: 'app-enrollment-management',
  templateUrl: './enrollment-management.component.html',
  styleUrls: ['./enrollment-management.component.scss'],
  standalone: false
})
export class EnrollmentManagementComponent implements OnInit {
  periods: EnrollmentPeriodDto[] = [];
  careers: Career[] = [];
  studyPlans: StudyPlan[] = [];

  showOpenForm = false;
  openingForm: OpenPeriodRequest = {
    careerId: 0,
    studyPlanId: 0,
    academicYear: new Date().getFullYear(),
    semester: 1,
    quotasMorning: 30,
    quotasAfternoon: 0, // el turno tarde ya no se ofrece
    quotasEvening: 30
  };


  editingPeriod: EnrollmentPeriodDto | null = null;
  editQuotas = { quotasMorning: 0, quotasAfternoon: 0, quotasEvening: 0 };

  // Parte 11: cobertura de comisiones por período (aviso persistente). Solo se consultan los activos.
  coverageByPeriod: Record<number, CommissionCoverageGap[]> = {};
  // Años (del plan) tildados para el atajo "Crear automáticamente", por período.
  bulkYearsByPeriod: Record<number, Set<number>> = {};
  // Aviso de cursos faltantes: expandido/colapsado por período (colapsado por defecto).
  private readonly expandedWarnings = new Set<number>();
  private readonly shiftLabels: Record<string, string> = { 'Mañana': 'Mañana', 'Tarde': 'Tarde', 'Noche': 'Noche' };

  isSubmitting = false;
  loadingPeriods = false;
  errorMsg = '';
  successMsg = '';

  constructor(
    private readonly enrollmentService: EnrollmentService,
    private readonly careerService: CareerService,
    private readonly subjectService: SubjectService,
    private readonly commissionService: CommissionService,
    private readonly dialog: MatDialog,
    private readonly router: Router,
    private readonly cdr: ChangeDetectorRef
  ) {}

  ngOnInit(): void {
    this.loadPeriods();
    this.careerService.getCareers().subscribe({
      next: c => {
        this.careers = c;
        this.cdr.detectChanges();
      }
    });
  }

  loadPeriods(): void {
    this.loadingPeriods = true;
    this.enrollmentService.getAllPeriods().subscribe({
      next: res => {
        this.periods = res.data;
        this.loadingPeriods = false;
        this.cdr.detectChanges();
        // Aviso persistente: consultar cobertura de comisiones de cada período ACTIVO.
        this.coverageByPeriod = {};
        this.periods.filter(p => p.isActive).forEach(p => this.loadCoverage(p.id));
      },
      error: err => {
        console.error(err);
        this.loadingPeriods = false;
        this.cdr.detectChanges();
      }
    });
  }

  /** Consulta (read-only) qué comisiones faltan para un período y guarda los faltantes. */
  private loadCoverage(periodId: number): void {
    this.enrollmentService.getCommissionCoverage(periodId).subscribe({
      next: res => {
        this.coverageByPeriod[periodId] = res.data.gaps;
        // Todos los años con cursos faltantes vienen tildados: "Crear automáticamente (n)" muestra
        // lo que se va a crear (antes arrancaba en 0 y parecía no hacer nada).
        if (!this.bulkYearsByPeriod[periodId]?.size)
          this.bulkYearsByPeriod[periodId] = new Set(res.data.gaps.map(g => g.yearNumber));
        this.cdr.detectChanges();
      },
      error: () => { /* el aviso es best-effort; si falla, no rompe la pantalla */ }
    });
  }

  gapsFor(periodId: number): CommissionCoverageGap[] {
    return this.coverageByPeriod[periodId] ?? [];
  }

  isWarningExpanded(periodId: number): boolean {
    return this.expandedWarnings.has(periodId);
  }

  toggleWarning(periodId: number): void {
    if (this.expandedWarnings.has(periodId)) this.expandedWarnings.delete(periodId);
    else this.expandedWarnings.add(periodId);
  }

  shiftLabel(shift: string): string {
    return this.shiftLabels[shift] ?? shift;
  }

  /** Atajo al alta de comisiones (Parte 7), precargando carrera + año del período. */
  goToCreateCommission(period: EnrollmentPeriodDto): void {
    this.router.navigate(['/app/admin/commissions'], {
      queryParams: { careerId: period.careerId, academicYear: period.academicYear }
    });
  }

  /**
   * Parte 13: crear la comisión faltante SIN salir de la pantalla. Abre el mismo
   * CommissionFormDialogComponent como modal, precargando carrera+año del período y
   * año-del-plan+turno del gap puntual clickeado (un solo click para tapar ese hueco). Al
   * confirmar, crea la comisión y refresca la cobertura del período en el momento.
   */
  createCommissionForGap(period: EnrollmentPeriodDto, gap: CommissionCoverageGap): void {
    const data: CommissionFormDialogData = {
      commission: null,
      presetAcademicYear: period.academicYear,
      presetYearNumber: gap.yearNumber,
      presetShift: gap.shift
    };
    this.openCommissionDialog(period, data);
  }

  /** Crear una comisión para el período sin precargar un gap específico (desde el alta). */
  createCommissionForPeriod(period: EnrollmentPeriodDto): void {
    this.openCommissionDialog(period, { commission: null, presetAcademicYear: period.academicYear });
  }

  /**
   * Atajo en bloque: crea TODAS los cursos faltantes del período de una vez (una por gap),
   * con código/nombre por defecto ({CARRERA}-{AÑOPLAN}-{TURNO}-{CICLO}). No reemplaza el botón
   * manual por fila ni la pantalla "Gestionar cursos" (que siguen para editar/borrar/agregar).
   * Muestra una vista previa con confirm() antes de crear y refresca la cobertura al terminar.
   */
  /**
   * Atajo en bloque: crea los cursos faltantes del período POR AÑO del plan (el admin tilda
   * qué años crear — ej. solo 2°). Una request por gap de los años tildados, con código/nombre
   * por defecto ({CARRERA}-{AÑOPLAN}-{TURNO}-{CICLO}). No reemplaza el botón manual por fila ni la
   * pantalla "Gestionar cursos". Muestra vista previa con confirm() y refresca la cobertura.
   */

createAllMissingDivisions(period: EnrollmentPeriodDto): void {
  const selected = this.bulkYearsByPeriod[period.id];
  const gaps = this.gapsFor(period.id).filter(g => selected?.has(g.yearNumber));
  if (gaps.length === 0) return;

  const careerCode = this.careers.find(c => c.id === period.careerId)?.code ?? `C${period.careerId}`;
  const specs = gaps.map(g => ({
    gap: g,
    request: {
      code: this.autoDivisionCode(careerCode, g.yearNumber, g.shift, period.academicYear),
      name: `${careerCode} · ${g.yearNumber}° año · ${this.shiftLabel(g.shift)} · ${period.academicYear}`,
      academicYear: period.academicYear,
      yearNumber: g.yearNumber,
      shift: g.shift
    } as UpsertCommissionRequest
  }));

  // Generamos el HTML con la lista de cursos a crear
  const previewHtml = specs
    .map(s => `<li><b>${s.request.code}</b> (${s.gap.yearNumber}° año / ${this.shiftLabel(s.gap.shift)})</li>`)
    .join('');

  Swal.fire({
    title: '¿Confirmar creación de cursos?',
    html: `
      <p>Se van a crear <b>${specs.length}</b> curso(s) para <b>${period.careerName}</b>:</p>
      <ul style="text-align: left; max-height: 200px; overflow-y: auto; background: #f8f9fa; padding: 12px 28px; border-radius: 6px; font-size: 14px;">
        ${previewHtml}
      </ul>
      <p style="margin-top: 10px;">¿Deseas continuar?</p>
    `,
    icon: 'question',
    showCancelButton: true,
    confirmButtonColor: '#3085d6',
    cancelButtonColor: '#d33',
    confirmButtonText: 'Sí, crear',
    cancelButtonText: 'Cancelar',
    reverseButtons: true
  }).then((result) => {
    if (result.isConfirmed) {
      this.executeCreateCommissions(period, specs);
    }
  });
}

private executeCreateCommissions(period: EnrollmentPeriodDto, specs: any[]): void {
  this.isSubmitting = true;
  this.errorMsg = '';
  this.cdr.detectChanges();

  // Una request por curso. forkJoin espera a todas y no aborta el bloque si una falla.
  forkJoin(
    specs.map(s => this.commissionService.createCommission(period.careerId, s.request).pipe(
      map(() => ({ code: s.request.code, ok: true })),
      catchError(err => of({ code: s.request.code, ok: false, msg: err?.error?.msg || err?.message }))
    ))
  ).subscribe({
    next: results => {
      this.isSubmitting = false;
      const created = results.filter(r => r.ok).length;
      const failed = results.filter(r => !r.ok);
      
      this.successMsg = `${created}/${specs.length} curso(s) creado(s) para ${period.careerName}.`;
      if (failed.length > 0) {
        this.errorMsg = `No se pudieron crear: ${failed.map(f => f.code).join(', ')}.`;
      }
      setTimeout(() => { this.successMsg = ''; this.cdr.detectChanges(); }, 5000);

      // Limpiar la selección y refrescar cobertura: los gaps creados desaparecen del aviso.
      this.bulkYearsByPeriod[period.id] = new Set<number>();
      this.loadCoverage(period.id);
      this.cdr.detectChanges();
    },
    error: () => {
      this.isSubmitting = false;
      this.errorMsg = 'No se pudieron crear los cursos.';
      this.cdr.detectChanges();
    }
  });
}

  /** Años del plan que tienen huecos en este período (para el selector del atajo bulk). */
  gapYearsFor(periodId: number): number[] {
    return [...new Set(this.gapsFor(periodId).map(g => g.yearNumber))].sort((a, b) => a - b);
  }

  /** Cantidad de huecos (turnos) de un año puntual en el período. */
  gapCountForYear(periodId: number, yearNumber: number): number {
    return this.gapsFor(periodId).filter(g => g.yearNumber === yearNumber).length;
  }

  isBulkYearSelected(periodId: number, yearNumber: number): boolean {
    return this.bulkYearsByPeriod[periodId]?.has(yearNumber) ?? false;
  }

  toggleBulkYear(periodId: number, yearNumber: number, checked: boolean): void {
    const set = this.bulkYearsByPeriod[periodId] ??= new Set<number>();
    if (checked) set.add(yearNumber); else set.delete(yearNumber);
  }

  /** Total de cursos que se crearían con los años actualmente tildados. */
  bulkSelectedCount(periodId: number): number {
    const selected = this.bulkYearsByPeriod[periodId];
    if (!selected || selected.size === 0) return 0;
    return this.gapsFor(periodId).filter(g => selected.has(g.yearNumber)).length;
  }

  private autoDivisionCode(careerCode: string, yearNumber: number, shift: string, academicYear: number): string {
    const shiftAbbr: Record<string, string> = { 'Mañana': 'M', 'Tarde': 'T', 'Noche': 'N' };
    return `${careerCode}-${yearNumber}-${shiftAbbr[shift] ?? shift.charAt(0).toUpperCase()}-${academicYear}`;
  }

  private openCommissionDialog(period: EnrollmentPeriodDto, data: CommissionFormDialogData): void {
    const ref = this.dialog.open(CommissionFormDialogComponent, {
      width: '520px', maxWidth: '95vw', disableClose: true, data
    });
    ref.afterClosed().subscribe((request: UpsertCommissionRequest | null) => {
      if (!request) return;
      this.commissionService.createCommission(period.careerId, request).subscribe({
        next: () => {
          this.successMsg = `Curso "${request.code}" creado para ${period.careerName}.`;
          setTimeout(() => { this.successMsg = ''; this.cdr.detectChanges(); }, 4000);
          // Refrescar cobertura del período en el momento (sin recargar la página).
          this.loadCoverage(period.id);
          this.cdr.detectChanges();
        },
        error: (err) => {
          this.errorMsg = err.error?.msg || err.message || 'No se pudo crear el curso.';
          this.cdr.detectChanges();
        }
      });
    });
  }

  onCareerChange(): void {
    this.openingForm.studyPlanId = 0;
    this.studyPlans = [];
    if (!this.openingForm.careerId) return;
    this.subjectService.getStudyPlansByCareer(this.openingForm.careerId).subscribe({
      next: plans => {
        this.studyPlans = plans.filter(p => p.isActive);
        this.cdr.detectChanges();
      }
    });
  }

  canOpen(): boolean {
    return (
      this.openingForm.careerId > 0 &&
      this.openingForm.studyPlanId > 0 &&
      this.openingForm.academicYear > 2000 &&
      (this.openingForm.semester === 1 || this.openingForm.semester === 2) &&
      (this.openingForm.quotasAfternoon >= 0 && this.openingForm.quotasEvening >= 0)
    );
  }

  submitOpen(): void {
    if (!this.canOpen()) return;
    this.isSubmitting = true;
    this.enrollmentService.openPeriod(this.openingForm).subscribe({
      next: (res) => {
        this.showOpenForm = false;
        this.resetForm();
        this.isSubmitting = false;
        this.successMsg = '';
        this.errorMsg = '';
        this.loadPeriods();
        // Chequeo inmediato: confirma la apertura y avisa en el momento si ya faltan cursos.
        if (res?.data?.id) this.checkCoverageNow(res.data, true);
        else Swal.fire({ icon: 'success', titleText: 'Período abierto', text: 'El período de inscripción quedó activo.' });
        this.cdr.detectChanges();
      },
      error: err => {
        // El error se muestra en un diálogo y el formulario queda cargado para reintentar.
        const message = err.error?.msg || err.error?.title || 'No se pudo abrir el período.';
        this.isSubmitting = false;
        Swal.fire({ icon: 'error', titleText: 'No se pudo abrir el período', text: message });
        this.cdr.detectChanges();
      }
    });
  }

closePeriod(period: EnrollmentPeriodDto): void {
  Swal.fire({
    title: 'Cerrar inscripción',
    text: `¿Cerrar la inscripción de ${period.careerName}? Los alumnos ya no podrán inscribirse en este período.`,
    icon: 'warning',
    showCancelButton: true,
    confirmButtonColor: '#d33',
    cancelButtonColor: '#3085d6',
    confirmButtonText: 'Sí, cerrar inscripción',
    cancelButtonText: 'Cancelar'
  }).then((result) => {
    if (result.isConfirmed) {
      this.enrollmentService.closePeriod(period.id).subscribe({
        next: () => {
          const idx = this.periods.findIndex(p => p.id === period.id);
          if (idx > -1) this.periods[idx] = { ...this.periods[idx], isActive: false };
          this.cdr.detectChanges();
          
          Swal.fire('¡Cerrado!', 'El período ha sido cerrado correctamente.', 'success');
        },
        error: err => {
          Swal.fire('Error', err.error?.msg || 'No se pudo cerrar el período.', 'error');
        }
      });
    }
  });
}

  viewStudents(period: EnrollmentPeriodDto): void {
    this.router.navigate(['/app/admin/enrollments', period.id, 'students']);
  }

  viewReports(period: EnrollmentPeriodDto): void {
    this.router.navigate(['/app/admin/enrollments', period.id, 'reports']);
  }

activatePeriod(period: EnrollmentPeriodDto): void {
  Swal.fire({
    title: 'Reabrir inscripción',
    text: `¿Reabrir la inscripción de ${period.careerName}?`,
    icon: 'question',
    showCancelButton: true,
    confirmButtonColor: '#3085d6',
    cancelButtonColor: '#aaa',
    confirmButtonText: 'Sí, reabrir',
    cancelButtonText: 'Cancelar'
  }).then((result) => {
    if (result.isConfirmed) {
      this.enrollmentService.activatePeriod(period.id).subscribe({
        next: () => {
          const idx = this.periods.findIndex(p => p.id === period.id);
          if (idx > -1) this.periods[idx] = { ...this.periods[idx], isActive: true, endDate: null };
          this.loadCoverage(period.id);
          this.checkCoverageNow(period);
          this.cdr.detectChanges();

          Swal.fire('¡Activado!', 'El período ha sido reactivado correctamente.', 'success');
        },
        error: err => {
          Swal.fire('Error', err.message || 'No se pudo activar el período.', 'error');
        }
      });
    }
  });
}

  /**
   * Chequeo inmediato al abrir/activar: consulta la cobertura y, si faltan comisiones, muestra un
   * aviso puntual en el momento (además del banner persistente por período).
   */
private checkCoverageNow(period: EnrollmentPeriodDto, confirmWhenComplete = false): void {
  this.enrollmentService.getCommissionCoverage(period.id).pipe(timeout(8000)).subscribe({
    next: res => {
      const gaps = res?.data?.gaps ?? [];
      this.coverageByPeriod[period.id] = gaps;
      if (gaps.length > 0) {
        const detalle = gaps.map(g => `${g.yearNumber}° año / ${this.shiftLabel(g.shift)}`).join(', ');
        Swal.fire({
          icon: 'warning',
          titleText: 'Faltan cursos',
          text: `El período quedó activo, pero faltan cursos para: ${detalle}. Los alumnos que se inscriban en esos turnos quedarán sin curso hasta que se creen o se asignen a mano.`,
          confirmButtonText: 'Entendido'
        });
      } else if (confirmWhenComplete) {
        Swal.fire({ icon: 'success', titleText: 'Período abierto', text: 'El período de inscripción quedó activo.' });
      }
      this.cdr.detectChanges();
    },
    error: () => {
      // La apertura ya se hizo: solo falló la verificación de cursos.
      if (!confirmWhenComplete) return;
      Swal.fire({
        icon: 'warning',
        titleText: 'Período abierto',
        text: 'El período quedó activo, pero no se pudo verificar si faltan cursos. Revíselo en la lista de períodos.'
      });
    }
  });
}

  // Método para disparar SweetAlert2
  private showErrorDialog(message: string): void {
    Swal.fire({
      icon: 'warning',
      title: 'Advertencia',
      text: message,
      confirmButtonText: 'Aceptar',
      confirmButtonColor: '#3085d6',
    }).then(() => {
      this.errorMsg = '';
    });
  }

deletePeriod(period: EnrollmentPeriodDto): void {
  Swal.fire({
    title: 'Eliminar período',
    text: `¿Eliminar el período de inscripción de ${period.careerName} ${period.academicYear} ${this.semesterLabel(period.semester)}? Esta acción no se puede deshacer.`,
    icon: 'warning',
    showCancelButton: true,
    confirmButtonColor: '#d33',
    cancelButtonColor: '#3085d6',
    confirmButtonText: 'Sí, eliminar',
    cancelButtonText: 'Cancelar'
  }).then((result) => {
    if (result.isConfirmed) {
      this.enrollmentService.deletePeriod(period.id).subscribe({
        next: () => {
          this.periods = this.periods.filter(p => p.id !== period.id);
          this.cdr.detectChanges();

          Swal.fire('¡Eliminado!', 'El período ha sido eliminado.', 'success');
        },
        error: err => {
          Swal.fire('Error', err.message || 'No se pudo eliminar el período.', 'error');
        }
      });
    }
  });
}

  startEdit(period: EnrollmentPeriodDto): void {
    this.editingPeriod = period;
    this.editQuotas = {
      quotasMorning: period.quotasMorning,
      quotasAfternoon: 0, // el turno tarde ya no se ofrece: al guardar se pone en 0
      quotasEvening: period.quotasEvening
    };
  }

  cancelEdit(): void {
    this.editingPeriod = null;
  }

  saveQuotas(): void {
    if (!this.editingPeriod) return;
    this.enrollmentService.updateQuotas(
      this.editingPeriod.id,
      this.editQuotas.quotasMorning,
      this.editQuotas.quotasAfternoon,
      this.editQuotas.quotasEvening
    ).subscribe({
      next: res => {
        const idx = this.periods.findIndex(p => p.id === res.data.id);
        if (idx > -1) this.periods[idx] = res.data;
        this.editingPeriod = null;
        this.cdr.detectChanges();
      },
      error: err => alert(err.error?.msg || 'No se pudo actualizar los cupos.')
    });
  }

  resetForm(): void {
    this.openingForm = {
      careerId: 0,
      studyPlanId: 0,
      academicYear: new Date().getFullYear(),
      semester: 1,
      quotasMorning: 30,
      quotasAfternoon: 0, // el turno tarde ya no se ofrece
      quotasEvening: 30
    };
    this.studyPlans = [];
  }

  semesterLabel(s: number): string {
    return s === 1 ? '1.er cuatrimestre' : '2.º cuatrimestre';
  }
}

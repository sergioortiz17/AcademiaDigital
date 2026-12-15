import { CommonModule } from '@angular/common';
import { ChangeDetectorRef, Component, Inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import { firstValueFrom } from 'rxjs';
import { Career } from '../../../core/services/career.service';
import { GradebookDetail, GradebookService, GradebookStudent, SectionStudent } from '../../../core/services/gradebook.service';
import { TeachingPosition, TeachingPositionService } from '../../../core/services/teaching-position.service';
import { courseDisplayName } from '../../../core/utils/academic-labels';
import {
  careerMatches, CurrentGrade, describeGradeFile, FileStatus, GradeFileInfo, GradeImportError, GradeImportResult, Grid,
  mapGradeImport, PlannedEvaluation, planEvaluations, prepareGrades, readSpreadsheet, sameCourseName
} from '../../../core/utils/grades-import';
import { MaterialModule } from '../../../shared/material.module';
import { distributeWeights } from '../evaluation-setup-dialog/evaluation-setup-dialog.component';

export interface ImportGradebookDialogData {
  careers: Career[];
  /** Solo el rol Administrador puede asignar condiciones a mano. */
  canSetCondition: boolean;
  readError: (error: unknown, fallback: string) => string;
}

/** Comisión donde se cargaron las notas, para abrirla al cerrar el diálogo. */
export interface ImportGradebookDialogResult { section: TeachingPosition; }

type Student = SectionStudent | GradebookStudent;
interface Preview {
  detail: GradebookDetail | null;
  evaluations: PlannedEvaluation[];
  added: string[];
  result: GradeImportResult<Student>;
  prepared: ReturnType<typeof prepareGrades<Student>>;
  studentCount: number;
  /** Alumnos de la comisión que no figuran en el archivo. */
  missing: string[];
}

export const STATUS_NAMES: Record<FileStatus, string> = { Promoted: 'Promocionado', Regularized: 'Regular', Failed: 'Libre' };

/**
 * Importa la planilla de calificaciones que exporta la otra plataforma: lee del archivo la materia y
 * el ciclo, ubica la comisión, muestra qué se va a cargar y, al confirmar, crea o completa la
 * planilla y guarda las notas.
 */
@Component({
  selector: 'app-import-gradebook-dialog',
  standalone: true,
  imports: [CommonModule, FormsModule, MaterialModule],
  templateUrl: './import-gradebook-dialog.component.html',
  styleUrls: ['./import-gradebook-dialog.component.scss']
})
export class ImportGradebookDialogComponent {
  step: 'file' | 'review' | 'done' = 'file';
  busy = false;
  errorMsg = '';
  fileName = '';

  info: GradeFileInfo | null = null;
  sections: TeachingPosition[] = [];
  sectionId: number | null = null;
  /** La comisión se eligió sola a partir del archivo. */
  autoDetected = false;
  preview: Preview | null = null;

  savedCount = 0;
  savedStudents = 0;
  /** Alumnos cuya condición en el archivo no es la que calcula el sistema. */
  mismatches: { enrollmentId: number; name: string; file: FileStatus; current: string | null }[] = [];
  conditionsApplied = 0;
  private savedGradebookId: number | null = null;

  private grids: Grid[] = [];
  private previewRequest = 0;

  constructor(
    private readonly dialogRef: MatDialogRef<ImportGradebookDialogComponent, ImportGradebookDialogResult | null>,
    @Inject(MAT_DIALOG_DATA) public readonly data: ImportGradebookDialogData,
    private readonly gradebooks: GradebookService,
    private readonly positions: TeachingPositionService,
    private readonly cdr: ChangeDetectorRef
  ) {}

  get section(): TeachingPosition | undefined { return this.sections.find(s => s.id === this.sectionId); }

  get isClosed(): boolean { return this.preview?.detail?.gradebook.status === 'Closed'; }

  get replacedCount(): number { return this.preview?.prepared.ready.filter(g => g.replaces).length ?? 0; }

  get canImport(): boolean { return !this.busy && !this.isClosed && !!this.preview?.prepared.ready.length; }

  sectionLabel(s: TeachingPosition): string {
    return `${courseDisplayName(s.courseName, s.semester, s.isAnnual)} · ${s.divisionName} · ${s.academicYear}`;
  }

  statusName(status: string | null): string {
    return status ? STATUS_NAMES[status as FileStatus] ?? status : 'Pendiente';
  }

  async onFile(input: HTMLInputElement): Promise<void> {
    const file = input.files?.[0];
    input.value = '';
    if (file) await this.load(file, file.name);
  }

  async load(file: Blob, name: string): Promise<void> {
    await this.run('No se pudo leer el archivo.', async () => {
      this.preview = null;
      this.sectionId = null;
      this.step = 'file';
      this.grids = await readSpreadsheet(file);
      this.info = describeGradeFile(this.grids);
      this.fileName = name;
      if (this.info.columns.length === 0) throw new GradeImportError('El archivo no tiene ninguna nota cargada.');
      await this.findSection(this.info);
      this.step = 'review';
    });
    if (this.sectionId != null) await this.loadPreview();
  }

  /** Ubica la comisión por materia, ciclo y carrera; si hay varias, por la cantidad de alumnos que coinciden. */
  private async findSection(info: GradeFileInfo): Promise<void> {
    const all = (await firstValueFrom(this.positions.getTeachingPositions()))
      .filter(s => s.isActive && s.divisionId != null && (info.academicYear == null || s.academicYear === info.academicYear));
    const careerIds = new Set(this.data.careers.filter(c => careerMatches(info.career, c.name)).map(c => c.id));
    let candidates = all.filter(s => sameCourseName(info.course, s.courseName));
    if (careerIds.size > 0) candidates = candidates.filter(s => s.careerId == null || careerIds.has(s.careerId));

    const candidateIds = new Set(candidates.map(s => s.id));
    this.sections = [...all].sort((a, b) => Number(candidateIds.has(b.id)) - Number(candidateIds.has(a.id))
      || this.sectionLabel(a).localeCompare(this.sectionLabel(b)));

    let best: { id: number; matches: number } | null = null;
    let tie = false;
    if (candidates.length === 1) best = { id: candidates[0].id, matches: 1 };
    else {
      for (const candidate of candidates) {
        const students = await firstValueFrom(this.gradebooks.getSectionStudents(candidate.id));
        const matches = this.knownStudents(students);
        if (matches > (best?.matches ?? 0)) { best = { id: candidate.id, matches }; tie = false; }
        else if (best && matches === best.matches) tie = true;
      }
    }
    // Si dos comisiones coinciden igual, no se adivina: la elige el administrador.
    this.sectionId = tie ? null : best?.id ?? null;
    this.autoDetected = this.sectionId != null;
  }

  private knownStudents(students: SectionStudent[]): number {
    const { evaluations } = planEvaluations(this.info!.columns, [], true);
    return new Set(mapGradeImport(this.grids, evaluations, students).grades.map(g => g.student)).size;
  }

  async onSectionChange(): Promise<void> {
    this.autoDetected = false;
    await this.loadPreview();
  }

  private async loadPreview(): Promise<void> {
    const section = this.section;
    if (!section || !this.info) return;
    const request = ++this.previewRequest;
    this.preview = null;
    await this.run('No se pudo preparar la vista previa.', async () => {
      const existing = (await firstValueFrom(this.gradebooks.getGradebooks({
        courseId: section.courseId, divisionId: section.divisionId ?? undefined, academicYear: section.academicYear
      }))).find(g => g.courseSectionId === section.id);
      const detail = existing ? await firstValueFrom(this.gradebooks.getGradebook(existing.id)) : null;
      const students: Student[] = detail ? detail.students
        : await firstValueFrom(this.gradebooks.getSectionStudents(section.id));
      const preview = this.buildPreview(detail, students, section.isAnnual ?? true);
      if (request === this.previewRequest) this.preview = preview;
    });
  }

  private buildPreview(detail: GradebookDetail | null, students: Student[], isAnnual: boolean): Preview {
    const current = (detail?.evaluations ?? []).slice().sort((a, b) => a.displayOrder - b.displayOrder)
      .map(e => ({ id: e.id, name: e.name, isRecovery: e.isRecovery, maximumScore: e.maximumScore, evaluationDate: e.evaluationDate ?? null }));
    const { evaluations, added } = planEvaluations(this.info!.columns, current, isAnnual);
    const result = mapGradeImport(this.grids, evaluations, students);
    const inFile = new Set(result.grades.map(g => g.student).concat(result.statuses.map(s => s.student)));
    return {
      detail, evaluations, added, result,
      prepared: prepareGrades(result, evaluations, currentGrade),
      studentCount: inFile.size,
      missing: students.filter(s => !inFile.has(s)).map(s => s.studentName)
    };
  }

  /** Crea o completa la planilla y guarda las notas. */
  async confirm(): Promise<void> {
    const section = this.section;
    const preview = this.preview;
    if (!section || !preview || !this.canImport) return;
    await this.run('No se pudieron guardar las notas.', async () => {
      let detail = preview.detail;
      if (!detail) {
        const weights = distributeWeights(preview.evaluations.filter(e => !e.isRecovery).length);
        let next = 0;
        const created = await firstValueFrom(this.gradebooks.createGradebook(section.id, preview.evaluations.map(e => ({
          name: e.name, maximumScore: e.maximumScore, isRecovery: e.isRecovery, weightPercentage: e.isRecovery ? 0 : weights[next++]
        }))));
        detail = await firstValueFrom(this.gradebooks.getGradebook(created.id));
      } else if (preview.added.length > 0) {
        detail = await firstValueFrom(this.gradebooks.updateEvaluations(detail.gradebook.id, preview.evaluations.map(e => ({
          id: e.id > 0 ? e.id : null, name: e.name, maximumScore: e.maximumScore, isRecovery: e.isRecovery, evaluationDate: e.evaluationDate
        }))));
      }
      // Con las instancias ya creadas se vuelve a relacionar todo, ahora con los ids reales. Si falla
      // el guardado, la vista previa queda apuntando a la planilla creada y se puede reintentar.
      const final = this.buildPreview(detail, detail.students, section.isAnnual ?? true);
      this.preview = final;
      const saved = await firstValueFrom(this.gradebooks.saveGrades(detail.gradebook.id, final.prepared.ready.map(g => ({
        evaluationId: g.evaluationId,
        enrollmentId: g.student.enrollmentId,
        score: g.score,
        isAbsent: g.isAbsent,
        notes: 'grades' in g.student ? g.student.grades.find(x => x.evaluationId === g.evaluationId)?.notes ?? null : null
      }))));
      this.savedGradebookId = detail.gradebook.id;
      this.savedCount = final.prepared.ready.length;
      this.savedStudents = new Set(final.prepared.ready.map(g => g.student)).size;
      this.findMismatches(saved, final.result);
      this.step = 'done';
    });
  }

  private findMismatches(saved: GradebookDetail, result: GradeImportResult<Student>): void {
    const rows = new Map(saved.students.map(s => [s.enrollmentId, s]));
    this.mismatches = result.statuses
      .map(({ student, status }) => ({
        enrollmentId: student.enrollmentId, name: student.studentName, file: status,
        current: rows.get(student.enrollmentId)?.resultStatus ?? null
      }))
      .filter(m => m.current !== m.file);
  }

  /** Asigna la condición del archivo a quienes el sistema les calculó otra (queda en el historial). */
  async applyConditions(): Promise<void> {
    if (this.savedGradebookId == null || !this.data.canSetCondition) return;
    const id = this.savedGradebookId;
    await this.run('No se pudieron asignar todas las condiciones.', async () => {
      while (this.mismatches.length > 0) {
        const next = this.mismatches[0];
        await firstValueFrom(this.gradebooks.setCondition(id, next.enrollmentId, next.file,
          `Condición de la planilla importada (${this.fileName})`.slice(0, 1000)));
        this.mismatches = this.mismatches.slice(1);
        this.conditionsApplied++;
        this.cdr.detectChanges();
      }
    });
  }

  close(): void {
    this.dialogRef.close(this.step === 'done' && this.section ? { section: this.section } : null);
  }

  private async run(fallback: string, work: () => Promise<void>): Promise<void> {
    this.busy = true;
    this.errorMsg = '';
    this.cdr.detectChanges();
    try {
      await work();
    } catch (error) {
      this.errorMsg = error instanceof GradeImportError ? error.message : this.data.readError(error, fallback);
    } finally {
      this.busy = false;
      this.cdr.detectChanges();
    }
  }
}

function currentGrade(student: Student, evaluationId: number): CurrentGrade | null {
  if (!('grades' in student)) return null;
  const grade = student.grades.find(g => g.evaluationId === evaluationId);
  return grade ? { score: grade.score, isAbsent: grade.isAbsent ?? false } : null;
}

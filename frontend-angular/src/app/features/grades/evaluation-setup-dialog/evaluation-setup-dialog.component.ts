import { Component, ChangeDetectorRef, Inject, Optional } from '@angular/core';
import { MAT_DIALOG_DATA, MatDialogRef } from '@angular/material/dialog';
import {
  CreateGradebookEvaluationInput,
  GradebookEvaluation,
  GradebookEvaluationLayoutInput
} from '../../../core/services/gradebook.service';

interface EditableEvaluation {
  /** Id de una instancia existente (al editar el formato); null si es nueva. */
  id?: number | null;
  name: string;
  maximumScore: number;
  isRecovery: boolean;
  evaluationDate?: Date | null;
  /** Fecha guardada en la planilla: se acepta aunque ya haya pasado. */
  storedDate?: Date | null;
  /** Ya tiene notas: no se puede quitar. */
  hasGrades?: boolean;
}

/** Si viene, el diálogo edita el formato de una planilla existente en vez de crear una. */
export interface EvaluationSetupDialogData {
  /** Al editar el formato: las instancias actuales. Vacío o ausente = crear planilla nueva. */
  evaluations?: GradebookEvaluation[];
  evaluationIdsWithGrades?: number[];
  /** Materia anual (mínimo 4 instancias) o cuatrimestral (mínimo 2). */
  isAnnual?: boolean;
  /** Año lectivo de la planilla: las fechas van del 01/01 de ese año al 31/03 del siguiente. */
  academicYear?: number;
}

/** Instancias regulares mínimas según el nuevo esquema de evaluación. */
export const MINIMUM_INSTANCES = { annual: 4, semester: 2 };

/** Formato sugerido para una materia cuatrimestral. */
const SEMESTER_EVALUATIONS: EditableEvaluation[] = [
  { name: '1er Parcial', maximumScore: 10, isRecovery: false },
  { name: '2do Parcial', maximumScore: 10, isRecovery: false },
  { name: 'Recuperatorio', maximumScore: 10, isRecovery: true },
  { name: 'IEFI', maximumScore: 10, isRecovery: false }
];

const DEFAULT_EVALUATIONS: EditableEvaluation[] = [
  { name: '1era Instancia', maximumScore: 10, isRecovery: false },
  { name: '2da Instancia', maximumScore: 10, isRecovery: false },
  { name: '3era Instancia', maximumScore: 10, isRecovery: false },
  { name: 'Recuperación 1', maximumScore: 10, isRecovery: true },
  { name: 'Recuperación 2', maximumScore: 10, isRecovery: true },
  { name: 'IEFI', maximumScore: 10, isRecovery: false }
];

/**
 * Plantilla estándar lista para crear la planilla sin abrir el diálogo (la misma que propone el
 * diálogo): pesos iguales entre las instancias regulares y sin fechas. Después se puede editar.
 */
export function defaultGradebookEvaluations(isAnnual: boolean): CreateGradebookEvaluationInput[] {
  const template = isAnnual ? DEFAULT_EVALUATIONS : SEMESTER_EVALUATIONS;
  const weights = distributeWeights(template.filter(e => !e.isRecovery).length);
  let next = 0;
  return template.map(e => ({
    name: e.name,
    weightPercentage: e.isRecovery ? 0 : weights[next++],
    maximumScore: e.maximumScore,
    isRecovery: e.isRecovery
  }));
}

/**
 * Reparte el 100% en partes iguales entre las instancias regulares, con dos decimales.
 * Los centésimos que sobran van a las primeras instancias para que la suma dé 100 exacto.
 */
export function distributeWeights(regularCount: number): number[] {
  if (regularCount <= 0) return [];
  const totalCents = 10000;
  const base = Math.floor(totalCents / regularCount);
  const remainder = totalCents - base * regularCount;
  return Array.from({ length: regularCount }, (_, i) => (base + (i < remainder ? 1 : 0)) / 100);
}

function startOfToday(): Date {
  const now = new Date();
  return new Date(now.getFullYear(), now.getMonth(), now.getDate());
}

function sameDay(a: Date, b: Date): boolean {
  return a.getFullYear() === b.getFullYear() && a.getMonth() === b.getMonth() && a.getDate() === b.getDate();
}

@Component({
  selector: 'app-evaluation-setup-dialog',
  templateUrl: './evaluation-setup-dialog.component.html',
  styleUrls: ['./evaluation-setup-dialog.component.scss'],
  standalone: false
})
export class EvaluationSetupDialogComponent {
  evaluations: EditableEvaluation[] = DEFAULT_EVALUATIONS.map(e => ({ ...e }));
  readonly isEdit: boolean;
  readonly isAnnual: boolean;
  /** Rango del ciclo lectivo para las fechas (null si no se conoce el año). */
  readonly minDate: Date | null;
  readonly maxDate: Date | null;
  /** Hoy a las 00:00: una fecha nueva o cambiada no puede ser anterior. */
  readonly today: Date = startOfToday();

  constructor(
    public dialogRef: MatDialogRef<EvaluationSetupDialogComponent>,
    private readonly cdr: ChangeDetectorRef,
    @Optional() @Inject(MAT_DIALOG_DATA) data?: EvaluationSetupDialogData | null
  ) {
    this.isEdit = !!data?.evaluations?.length;
    // Sin dato se asume anual: es la regla más exigente.
    this.isAnnual = data?.isAnnual ?? true;
    const year = data?.academicYear;
    this.minDate = year ? new Date(year, 0, 1) : null;
    this.maxDate = year ? new Date(year + 1, 2, 31) : null;
    if (!this.isEdit && !this.isAnnual) this.evaluations = SEMESTER_EVALUATIONS.map(e => ({ ...e }));
    if (data?.evaluations && this.isEdit) {
      const withGrades = new Set(data.evaluationIdsWithGrades ?? []);
      this.evaluations = [...data.evaluations]
        .sort((a, b) => a.displayOrder - b.displayOrder)
        .map(e => ({
          id: e.id,
          name: e.name,
          maximumScore: e.maximumScore,
          isRecovery: e.isRecovery,
          evaluationDate: e.evaluationDate ? new Date(e.evaluationDate + 'T12:00:00') : null,
          storedDate: e.evaluationDate ? new Date(e.evaluationDate + 'T12:00:00') : null,
          hasGrades: withGrades.has(e.id)
        }));
    }
  }

  /** Peso que le toca a cada instancia (las recuperaciones no llevan peso propio). */
  get weights(): number[] {
    const regularWeights = distributeWeights(this.evaluations.filter(e => !e.isRecovery).length);
    let next = 0;
    return this.evaluations.map(e => (e.isRecovery ? 0 : regularWeights[next++]));
  }

  get regularCount(): number {
    return this.evaluations.filter(e => !e.isRecovery).length;
  }

  get summary(): string {
    const first = this.weights.find((_, i) => !this.evaluations[i].isRecovery) ?? 0;
    const each = this.regularCount === 1 ? 'vale el 100%' : `vale ${first.toLocaleString('es-AR')}%`;
    return `${this.regularCount} instancia(s) regular(es): cada una ${each} del promedio.`;
  }

  get validationMessage(): string | null {
    if (this.evaluations.length === 0) return 'Agregue al menos una instancia.';
    if (this.evaluations.length > 20) return 'Se permiten hasta 20 instancias.';
    if (this.regularCount === 0) return 'Debe haber al menos una instancia que no sea recuperación.';
    const minimum = this.isAnnual ? MINIMUM_INSTANCES.annual : MINIMUM_INSTANCES.semester;
    if (this.regularCount < minimum)
      return `Una materia ${this.isAnnual ? 'anual' : 'cuatrimestral'} necesita al menos ${minimum} instancias (sin contar recuperatorios).`;
    if (this.evaluations.some(e => !e.name.trim())) return 'Todas las instancias necesitan un nombre.';
    if (this.evaluations.some(e => !(Number(e.maximumScore) > 0) || Number(e.maximumScore) > 100))
      return 'La nota máxima debe ser mayor que 0 y hasta 100.';
    const names = this.evaluations.map(e => e.name.trim().toLowerCase());
    if (new Set(names).size !== names.length) return 'No puede haber dos instancias con el mismo nombre.';
    const outOfCycle = this.evaluations.find(e => e.evaluationDate && this.minDate && this.maxDate
      && (e.evaluationDate < this.minDate || e.evaluationDate > this.maxDate));
    if (outOfCycle)
      return `La fecha de «${outOfCycle.name}» está fuera del ciclo lectivo ${this.minDate!.getFullYear()} (del 01/01/${this.minDate!.getFullYear()} al 31/03/${this.maxDate!.getFullYear()}).`;
    const past = this.evaluations.find(e => this.isPastDate(e));
    if (past)
      return `La fecha de «${past.name || 'la instancia'}» no puede ser anterior a hoy.`;
    for (let i = 1; i < this.evaluations.length; i++) {
      const current = this.evaluations[i];
      const min = this.minDateFor(i);
      if (current.evaluationDate && min && current.evaluationDate < min && min !== this.minDate)
        return `La fecha de «${current.name || 'la instancia'}» no puede ser anterior a la de las instancias previas.`;
    }
    return null;
  }

  /** Fecha nueva o cambiada anterior a hoy (la que ya estaba guardada se respeta). */
  private isPastDate(e: EditableEvaluation): boolean {
    if (!e.evaluationDate || e.evaluationDate >= this.today) return false;
    return !(e.storedDate && sameDay(e.storedDate, e.evaluationDate));
  }

  /** Mínimo del calendario de la fila: hoy (salvo que conserve su fecha guardada) y no antes de las instancias previas. */
  minDateForPicker(index: number): Date | null {
    const min = this.minDateFor(index);
    const e = this.evaluations[index];
    if (e?.storedDate && e.storedDate < this.today) return min;
    return !min || min < this.today ? this.today : min;
  }

  /** Fecha mínima de la fila: no puede ser anterior a la última fecha cargada en las instancias previas. */
  minDateFor(index: number): Date | null {
    let min = this.minDate;
    for (let i = 0; i < index; i++) {
      const d = this.evaluations[i].evaluationDate;
      if (d && (!min || d > min)) min = d;
    }
    return min;
  }

  get isValid(): boolean {
    return this.validationMessage === null;
  }

  onRecoveryToggle(): void {
    this.cdr.detectChanges();
  }

  addEvaluation(): void {
    if (this.evaluations.length >= 20) return;
    this.evaluations.push({ id: null, name: '', maximumScore: 10, isRecovery: false, evaluationDate: null });
    this.cdr.detectChanges();
  }

  removeEvaluation(index: number): void {
    if (this.evaluations[index]?.hasGrades) return;
    this.evaluations.splice(index, 1);
    this.cdr.detectChanges();
  }

  cancel(): void {
    this.dialogRef.close(null);
  }

  confirm(): void {
    if (!this.isValid) return;
    if (this.isEdit) {
      const layout: GradebookEvaluationLayoutInput[] = this.evaluations.map(e => ({
        id: e.id ?? null,
        name: e.name.trim(),
        maximumScore: Number(e.maximumScore),
        isRecovery: e.isRecovery,
        evaluationDate: e.evaluationDate ? toDateOnly(e.evaluationDate) : null
      }));
      this.dialogRef.close(layout);
      return;
    }
    const weights = this.weights;
    const result: CreateGradebookEvaluationInput[] = this.evaluations.map((e, i) => ({
      name: e.name.trim(),
      weightPercentage: weights[i],
      maximumScore: Number(e.maximumScore),
      isRecovery: e.isRecovery
    }));
    this.dialogRef.close(result);
  }
}

function toDateOnly(date: Date): string {
  return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;
}

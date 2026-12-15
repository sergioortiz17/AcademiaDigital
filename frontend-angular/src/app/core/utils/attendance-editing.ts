import { Observable, concat, defer, from, of } from 'rxjs';
import { concatMap, last, map, switchMap, toArray } from 'rxjs/operators';
import {
  AttendanceRecordStatus,
  AttendanceService,
  AttendanceSession,
  AttendanceSessionDetail,
  SaveAttendanceRecordInput
} from '../services/attendance.service';

/**
 * Edición de la planilla de asistencia, compartida por la pantalla del docente y la de
 * Administración: ciclo de cada celda (con J), columna completa y guardado con justificaciones.
 */

/** Justificación cargada en la planilla que se envía al guardar. */
export interface PendingJustification {
  category: string;
  reason: string;
  evidenceUrl: string | null;
}

export interface EditableCell {
  recordId: number | null;
  status: AttendanceRecordStatus | null;
  /** Estado guardado en el servidor, para saber qué cambió. */
  saved: AttendanceRecordStatus | null;
  /** J nueva: se guarda como ausente (o el A/T que ya tenía) y después se justifica. */
  justification?: PendingJustification | null;
}

export interface EditableRow {
  enrollmentId: number;
  cells: Record<number, EditableCell>;
}

/** Estados que se pueden poner a toda una columna. */
export type ColumnStatus = 'Present' | 'Absent' | 'Late';

/** Orden al tocar una celda: vacía → P → A → T → J. Una celda guardada no vuelve a vacía. */
const CYCLE: (AttendanceRecordStatus | null)[] = [null, 'Present', 'Absent', 'Late', 'Justified'];

/** Una J ya guardada no se cambia desde la planilla (queda en el historial de justificaciones). */
export function isLocked(cell: EditableCell | undefined): boolean {
  return cell?.saved === 'Justified';
}

export function isChanged(cell: EditableCell | undefined): boolean {
  return !!cell && (cell.status !== cell.saved || !!cell.justification);
}

/** Estado siguiente al tocar la celda. Si es 'Justified', hay que pedir el motivo antes de aplicarlo. */
export function nextStatus(cell: EditableCell, skipJustified = false): AttendanceRecordStatus | null {
  let options = cell.saved != null ? CYCLE.filter(status => status != null) : CYCLE;
  if (skipJustified) options = options.filter(status => status !== 'Justified');
  const index = options.indexOf(cell.status);
  return options[(index + 1) % options.length];
}

/** Aplica un estado a la celda (P, A, T o vacía); quita una J pendiente. */
export function applyStatus(cell: EditableCell, status: AttendanceRecordStatus | null): void {
  cell.status = status;
  cell.justification = null;
}

/** Aplica una J con su motivo; se envía al guardar. */
export function applyJustification(cell: EditableCell, justification: PendingJustification): void {
  cell.status = 'Justified';
  cell.justification = justification;
}

/**
 * Pone el mismo estado a todos los alumnos de un día (después se corrigen de a uno).
 * Con onlyEmpty, solo completa los que todavía no tienen estado. Las J guardadas no se tocan.
 */
export function setColumn(rows: EditableRow[], sessionId: number, status: ColumnStatus, onlyEmpty = false): number {
  let changed = 0;
  for (const row of rows) {
    const cell = row.cells[sessionId] ??= { recordId: null, status: null, saved: null };
    if (isLocked(cell) || (onlyEmpty && cell.status != null)) continue;
    if (cell.status !== status || cell.justification) changed++;
    applyStatus(cell, status);
  }
  return changed;
}

export function countPending(rows: EditableRow[]): number {
  let count = 0;
  for (const row of rows) for (const cell of Object.values(row.cells)) if (isChanged(cell)) count++;
  return count;
}

/** Lo que se envía de un día: estados y, después, las justificaciones. */
export interface SessionSave {
  sessionId: number;
  records: SaveAttendanceRecordInput[];
  justifications: { enrollmentId: number; recordId: number | null; justification: PendingJustification }[];
}

/**
 * Arma el guardado de cada día editable. Una J nueva se guarda primero como ausente (si la celda
 * no tenía ya un A o T guardado) y después se justifica, porque solo una ausencia o una tardanza
 * pueden justificarse.
 */
export function buildSaves(rows: EditableRow[], editableSessionIds: number[]): SessionSave[] {
  const saves: SessionSave[] = [];
  for (const sessionId of editableSessionIds) {
    const save: SessionSave = { sessionId, records: [], justifications: [] };
    for (const row of rows) {
      const cell = row.cells[sessionId];
      if (!isChanged(cell) || isLocked(cell)) continue;
      if (cell.status === 'Justified' && cell.justification) {
        const keepsRecord = cell.recordId != null && (cell.saved === 'Absent' || cell.saved === 'Late');
        if (!keepsRecord) save.records.push({ enrollmentId: row.enrollmentId, status: 'Absent' });
        save.justifications.push({
          enrollmentId: row.enrollmentId,
          recordId: keepsRecord ? cell.recordId : null,
          justification: cell.justification
        });
      } else if (cell.status != null && cell.status !== 'Justified') {
        save.records.push({ enrollmentId: row.enrollmentId, status: cell.status });
      }
    }
    if (save.records.length || save.justifications.length) saves.push(save);
  }
  return saves;
}

/**
 * Guarda los días de a uno (en paralelo, las transacciones serializables chocaban) y después
 * justifica, con el id del registro que devuelve el guardado. Emite la cantidad de días guardados.
 */
export function runSaves(service: AttendanceService, saves: SessionSave[]): Observable<number> {
  if (saves.length === 0) return of(0);
  return from(saves).pipe(
    concatMap(save => {
      const saved$: Observable<AttendanceSessionDetail | null> =
        save.records.length ? service.saveRecords(save.sessionId, save.records) : of(null);
      return saved$.pipe(switchMap(detail => {
        if (!save.justifications.length) return of(true);
        const idByEnrollment = new Map((detail?.records ?? []).map(record => [record.enrollmentId, record.id]));
        const calls = save.justifications.map(item => defer(() => {
          const recordId = item.recordId ?? idByEnrollment.get(item.enrollmentId);
          if (recordId == null) throw new Error('No se encontró el registro a justificar.');
          return service.justifyRecord(recordId, item.justification.category, item.justification.reason, item.justification.evidenceUrl);
        }));
        return concat(...calls).pipe(last(), map(() => true));
      }));
    }),
    toArray(),
    map(results => results.length)
  );
}

/**
 * Un día se edita si está abierto. El docente, además, dentro de las 48 horas (o si
 * Administración lo reabrió); Administración, en cualquier momento.
 */
export function isSessionEditable(session: AttendanceSession, administration: boolean, now = new Date()): boolean {
  if (session.status !== 'Open') return false;
  if (administration || session.isAdministrativelyReopened) return true;
  return now <= new Date(session.editDeadlineUtc);
}

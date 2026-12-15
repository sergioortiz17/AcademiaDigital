import { describe, expect, it, vi } from 'vitest';
import { firstValueFrom, of } from 'rxjs';
import {
  EditableCell, EditableRow, applyJustification, buildSaves, countPending, isSessionEditable, nextStatus, runSaves, setColumn
} from './attendance-editing';
import { AttendanceService, AttendanceSession } from '../services/attendance.service';

const cell = (status: EditableCell['status'], saved: EditableCell['saved'] = null, recordId: number | null = null): EditableCell =>
  ({ recordId, status, saved });
const why = { category: 'Médica', reason: 'Certificado', evidenceUrl: null };

describe('ciclo de una celda', () => {
  it('va de vacía a P, A, T y J; una celda guardada no vuelve a vacía', () => {
    expect(nextStatus(cell(null))).toBe('Present');
    expect(nextStatus(cell('Late'))).toBe('Justified');
    expect(nextStatus(cell('Justified'))).toBeNull();
    expect(nextStatus(cell('Justified', 'Present', 1))).toBe('Present');
  });

  it('si se cancela el motivo, saltea la J', () => {
    expect(nextStatus(cell('Late'), true)).toBeNull();
    expect(nextStatus(cell('Late', 'Late', 1), true)).toBe('Present');
  });
});

describe('columna completa', () => {
  it('pone el estado a todos menos a las J guardadas; con onlyEmpty solo completa las vacías', () => {
    const rows: EditableRow[] = [
      { enrollmentId: 1, cells: { 9: cell('Absent', 'Absent', 1) } },
      { enrollmentId: 2, cells: { 9: cell('Justified', 'Justified', 2) } },
      { enrollmentId: 3, cells: {} }
    ];
    expect(setColumn(rows, 9, 'Present', true)).toBe(1);
    expect(rows[0].cells[9].status).toBe('Absent');
    expect(setColumn(rows, 9, 'Present')).toBe(1);
    expect(rows.map(r => r.cells[9].status)).toEqual(['Present', 'Justified', 'Present']);
    expect(countPending(rows)).toBe(2);
  });
});

describe('guardado con justificaciones', () => {
  it('una J nueva se guarda como ausente y se justifica; si ya era A o T guardada, solo se justifica', () => {
    const fresh = cell(null);
    applyJustification(fresh, why);
    const absent = cell('Absent', 'Absent', 50);
    applyJustification(absent, why);
    const rows: EditableRow[] = [
      { enrollmentId: 1, cells: { 9: fresh } },
      { enrollmentId: 2, cells: { 9: absent } },
      { enrollmentId: 3, cells: { 9: cell('Present') } }
    ];
    expect(buildSaves(rows, [9])).toEqual([{
      sessionId: 9,
      records: [{ enrollmentId: 1, status: 'Absent' }, { enrollmentId: 3, status: 'Present' }],
      justifications: [
        { enrollmentId: 1, recordId: null, justification: why },
        { enrollmentId: 2, recordId: 50, justification: why }
      ]
    }]);
    expect(buildSaves(rows, [])).toEqual([]);
  });

  it('justifica con el id que devuelve el guardado', async () => {
    const service = {
      saveRecords: vi.fn(() => of({ session: {}, records: [{ enrollmentId: 1, id: 77 }] })),
      justifyRecord: vi.fn(() => of({}))
    } as unknown as AttendanceService;
    const days = await firstValueFrom(runSaves(service, [{
      sessionId: 9, records: [{ enrollmentId: 1, status: 'Absent' }],
      justifications: [{ enrollmentId: 1, recordId: null, justification: why }]
    }]));
    expect(days).toBe(1);
    expect(service.justifyRecord).toHaveBeenCalledWith(77, 'Médica', 'Certificado', null);
  });
});

describe('isSessionEditable', () => {
  const session = (status: 'Open' | 'Closed', deadline: string) =>
    ({ status, editDeadlineUtc: deadline, isAdministrativelyReopened: false }) as AttendanceSession;
  const now = new Date('2026-12-15T12:00:00Z');

  it('el docente edita dentro de las 48 horas; Administración, cualquier día abierto', () => {
    expect(isSessionEditable(session('Open', '2026-12-01T00:00:00Z'), false, now)).toBe(false);
    expect(isSessionEditable(session('Open', '2026-12-01T00:00:00Z'), true, now)).toBe(true);
    expect(isSessionEditable(session('Closed', '2026-12-30T00:00:00Z'), true, now)).toBe(false);
  });
});

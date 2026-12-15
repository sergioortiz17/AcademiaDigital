import { describe, expect, it } from 'vitest';
import { attendancePercentage, AttendanceMark } from './attendance-math';

const marks = (statuses: AttendanceMark['status'][], from = 1): AttendanceMark[] =>
  statuses.map((status, i) => ({ status, units: 1, date: `2026-09-${String(from + i).padStart(2, '0')}` }));

describe('attendancePercentage', () => {
  it('sin regla usa 2 tardanzas por falta y la tardanza suelta no resta', () => {
    expect(attendancePercentage(marks(['Late', 'Present', 'Present', 'Present']), [])).toBe(100);
    expect(attendancePercentage(marks(['Late', 'Late', 'Present', 'Present']), [])).toBe(75);
  });

  it('con regla 3, 5 tardanzas restan 1 sola clase', () => {
    const result = attendancePercentage(
      marks(['Late', 'Late', 'Late', 'Late', 'Late', 'Present', 'Present', 'Present', 'Present', 'Present']),
      [{ effectiveFrom: '2026-01-01', latesPerAbsence: 3 }]);
    expect(result).toBe(90);
  });

  it('un cambio de regla solo vale desde su fecha', () => {
    // Regla 3 hasta el 10/09 y regla 2 desde el 10/09: 2 tardanzas antes no restan, 2 después restan 1.
    const result = attendancePercentage(
      [...marks(['Late', 'Late'], 1), ...marks(['Late', 'Late'], 15)],
      [{ effectiveFrom: '2026-03-01', latesPerAbsence: 3 }, { effectiveFrom: '2026-09-10', latesPerAbsence: 2 }]);
    expect(result).toBe(75);
  });

  it('justificadas no cuentan y sin clases no hay porcentaje', () => {
    expect(attendancePercentage(marks(['Justified']), [])).toBeNull();
    expect(attendancePercentage(marks(['Absent', 'Justified', 'Present']), [])).toBe(50);
  });
});

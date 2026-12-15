/** Regla de tardanzas de un docente: desde una fecha, cada N tardanzas completas valen una falta. */
export interface LatenessRule {
  effectiveFrom: string; // 'YYYY-MM-DD'
  latesPerAbsence: number;
}

/** Tardanzas por falta si el docente no configuró su regla (igual que el backend). */
export const DEFAULT_LATES_PER_ABSENCE = 2;

export interface AttendanceMark {
  status: 'Present' | 'Late' | 'Absent' | 'Justified' | null | undefined;
  units: number;
  date: string; // 'YYYY-MM-DD'
}

/**
 * Porcentaje de asistencia, igual que AttendancePolicy.Calculate del backend: presente y tarde
 * cuentan la clase, justificada no entra en la cuenta y cada grupo completo de N tardanzas resta
 * una clase, con N la regla vigente en la fecha de la clase (los grupos no cruzan un cambio de regla).
 */
export function attendancePercentage(marks: AttendanceMark[], rules: LatenessRule[]): number | null {
  const sorted = [...rules].sort((a, b) => a.effectiveFrom.localeCompare(b.effectiveFrom));
  let earned = 0;
  let possible = 0;
  const lateUnitsBySegment = new Map<string, { n: number; units: number }>();
  for (const mark of marks) {
    if (!mark.status || mark.status === 'Justified') continue;
    possible += mark.units;
    if (mark.status === 'Present' || mark.status === 'Late') earned += mark.units;
    if (mark.status !== 'Late') continue;
    const rule = [...sorted].reverse().find(r => r.effectiveFrom <= mark.date);
    const key = rule?.effectiveFrom ?? 'default';
    const segment = lateUnitsBySegment.get(key) ?? { n: rule?.latesPerAbsence ?? DEFAULT_LATES_PER_ABSENCE, units: 0 };
    segment.units += mark.units;
    lateUnitsBySegment.set(key, segment);
  }
  for (const { n, units } of lateUnitsBySegment.values()) earned -= Math.floor(units / n);
  return possible === 0 ? null : Math.round((earned / possible) * 100);
}

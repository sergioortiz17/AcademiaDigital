import { CourseSchedule, ScheduleBlock } from '../services/attendance.service';

/** Días de la semana empezando por lunes; `value` es el de Date.getDay() y el de la API. */
export const WEEKDAYS = [
  { value: 1, label: 'Lunes', short: 'Lun' },
  { value: 2, label: 'Martes', short: 'Mar' },
  { value: 3, label: 'Miércoles', short: 'Mié' },
  { value: 4, label: 'Jueves', short: 'Jue' },
  { value: 5, label: 'Viernes', short: 'Vie' },
  { value: 6, label: 'Sábado', short: 'Sáb' },
  { value: 0, label: 'Domingo', short: 'Dom' }
];

export const hhmm = (time: string | null | undefined): string => (time ?? '').slice(0, 5);

const shortDay = (value: number) => WEEKDAYS.find(d => d.value === value)?.short ?? '';
const blockTime = (b: ScheduleBlock) => `${hhmm(b.startTime)}–${hhmm(b.endTime)}`;
const ddmm = (day: string) => `${day.slice(8, 10)}/${day.slice(5, 7)}`;

/** Franjas que tocan en una fecha (AAAA-MM-DD), dentro del rango del horario. */
export function blocksOn(schedule: CourseSchedule | null | undefined, day: string): ScheduleBlock[] {
  if (!schedule?.startsOn || !schedule.endsOn || day < schedule.startsOn || day > schedule.endsOn) return [];
  const weekday = new Date(day + 'T00:00:00').getDay();
  return schedule.blocks.filter(b => b.dayOfWeek === weekday);
}

/** «Lun y Mié», sin repetir un día con dos franjas. */
export function scheduleDays(schedule: CourseSchedule | null | undefined): string {
  const days = [...new Set((schedule?.blocks ?? []).map(b => shortDay(b.dayOfWeek)))];
  return days.length > 1 ? `${days.slice(0, -1).join(', ')} y ${days[days.length - 1]}` : days[0] ?? '';
}

/** Una sola hora si todas las franjas coinciden; si no, cada día con la suya. */
export function scheduleTimes(schedule: CourseSchedule | null | undefined): string {
  const blocks = schedule?.blocks ?? [];
  const times = [...new Set(blocks.map(blockTime))];
  return times.length <= 1 ? times[0] ?? '' : blocks.map(b => `${shortDay(b.dayOfWeek)} ${blockTime(b)}`).join(' · ');
}

/** «Lun y Mié 18:00–19:20, del 08/03 al 09/07». */
export function scheduleSummary(schedule: CourseSchedule | null | undefined): string {
  if (!schedule?.blocks.length || !schedule.startsOn || !schedule.endsOn) return '';
  const times = scheduleTimes(schedule);
  const same = new Set(schedule.blocks.map(blockTime)).size === 1;
  return `${same ? scheduleDays(schedule) + ' ' : ''}${times}, del ${ddmm(schedule.startsOn)} al ${ddmm(schedule.endsOn)}`;
}

/** Por qué el horario no se puede guardar todavía, o null si está completo. */
export function scheduleProblem(startsOn: string | null, endsOn: string | null, year: number, blocks: ScheduleBlock[]): string | null {
  if (!startsOn || !endsOn) return 'Complete desde y hasta qué fecha rige el horario.';
  if (endsOn < startsOn) return 'La fecha hasta no puede ser anterior a la fecha desde.';
  if (!startsOn.startsWith(`${year}-`) || !endsOn.startsWith(`${year}-`)) return `Las fechas tienen que ser del ciclo ${year}.`;
  if (blocks.length === 0) return 'Agregue al menos un día.';
  if (blocks.some(b => !b.startTime || !b.endTime)) return 'Complete la hora de inicio y la de fin de cada día (24 horas, por ejemplo 18:30).';
  if (blocks.some(b => b.endTime <= b.startTime)) return 'La hora de fin tiene que ser posterior a la de inicio.';
  if (blocks.some(b => !Number.isInteger(b.units) || b.units < 1 || b.units > 12)) return 'Las unidades van de 1 a 12.';
  const overlap = blocks.some((a, i) => blocks.some((b, j) =>
    i < j && a.dayOfWeek === b.dayOfWeek && a.startTime < b.endTime && b.startTime < a.endTime));
  return overlap ? 'Hay dos horarios del mismo día que se superponen.' : null;
}

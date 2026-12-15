import { describe, expect, it } from 'vitest';
import { parseTime24 } from '../dates/time-input.directive';
import { CourseSchedule } from '../services/attendance.service';
import { blocksOn, scheduleProblem, scheduleSummary } from './class-schedule';

const block = (dayOfWeek: number, startTime = '18:00', endTime = '19:20', units = 2) => ({ dayOfWeek, startTime, endTime, units });
const schedule = (...blocks: CourseSchedule['blocks']): CourseSchedule =>
  ({ courseSectionId: 1, startsOn: '2026-03-09', endsOn: '2026-07-10', blocks });

describe('class schedule', () => {
  it('reads 24-hour times as people type them', () => {
    expect(['9', '930', '1830', '18:30', '9:5', '00:00'].map(parseTime24)).toEqual(['09:00', '09:30', '18:30', '18:30', '09:05', '00:00']);
    expect(['', '24:00', '18:60', '2575', 'abc'].map(parseTime24)).toEqual([null, null, null, null, null]);
  });

  it('applies only inside its dates and on its weekdays', () => {
    const s = schedule(block(1), block(3));
    expect(blocksOn(s, '2026-03-09')).toHaveLength(1); // lunes, primer día
    expect(blocksOn(s, '2026-03-10')).toHaveLength(0); // martes
    expect(blocksOn(s, '2026-03-02')).toHaveLength(0); // lunes anterior al rango
    expect(blocksOn(null, '2026-03-09')).toEqual([]);
  });

  it('summarizes equal and different times without seconds', () => {
    expect(scheduleSummary(schedule(block(1, '18:00:00', '19:20:00'), block(3, '18:00:00', '19:20:00'))))
      .toBe('Lun y Mié 18:00–19:20, del 09/03 al 10/07');
    expect(scheduleSummary(schedule(block(1), block(3, '20:00', '21:20'))))
      .toBe('Lun 18:00–19:20 · Mié 20:00–21:20, del 09/03 al 10/07');
  });

  it('explains what is missing before saving', () => {
    const check = (blocks: CourseSchedule['blocks'], from = '2026-03-09', to = '2026-07-10') => scheduleProblem(from, to, 2026, blocks);
    expect(check([block(1), block(1, '19:20', '20:40')])).toBeNull();
    expect(check([block(1), block(1, '19:00', '20:00')])).toContain('superponen');
    expect(check([block(1, '', '')])).toContain('24 horas');
    expect(check([block(1, '19:00', '18:00')])).toContain('posterior');
    expect(check([block(1)], '2026-07-10', '2026-03-09')).toContain('anterior');
    expect(check([block(1)], '2025-03-09')).toContain('2026');
    expect(check([])).toContain('al menos un día');
  });
});

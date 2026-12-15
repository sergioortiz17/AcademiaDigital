import { describe, expect, it } from 'vitest';
import { fileProblem } from './payment-reports.component';
import { shortDate } from '../../../core/services/payment-reports.service';

const file = (type: string, size: number) => ({ type, size, name: 'x' }) as File;

describe('fileProblem', () => {
  it('accepts PDF, JPG and PNG up to 5 MB, and no file at all', () => {
    expect(fileProblem(null)).toBeNull();
    expect(fileProblem(file('application/pdf', 1000))).toBeNull();
    expect(fileProblem(file('image/png', 5 * 1024 * 1024))).toBeNull();
  });

  it('rejects other types and bigger files', () => {
    expect(fileProblem(file('image/gif', 1000))).toContain('PDF');
    expect(fileProblem(file('application/pdf', 5 * 1024 * 1024 + 1))).toContain('5 MB');
  });
});

describe('shortDate', () => {
  it('formats dates and timestamps as DD/MM/AAAA', () => {
    expect(shortDate('2026-12-15')).toBe('15/12/2026');
    expect(shortDate('2026-03-02T10:00:00Z')).toBe('02/03/2026');
    expect(shortDate(null)).toBe('');
  });
});

import { describe, expect, it } from 'vitest';
import { fromIsoDate, isoDateMemo } from './ar-date-adapter';

describe('isoDateMemo', () => {
  it('devuelve la misma instancia mientras el texto no cambie', () => {
    const memo = isoDateMemo();
    const first = memo('2026-12-13');
    expect(first).toBeInstanceOf(Date);
    expect(memo('2026-12-13')).toBe(first);
    expect(memo('2026-12-13')).toBe(first);
  });

  it('devuelve otra instancia cuando el texto cambia, y vuelve a ser estable', () => {
    const memo = isoDateMemo();
    const first = memo('2026-12-13');
    const second = memo('2026-12-14');
    expect(second).not.toBe(first);
    expect(second?.getDate()).toBe(14);
    expect(memo('2026-12-14')).toBe(second);
  });

  it('devuelve null para vacío, null y undefined (y es estable)', () => {
    const memo = isoDateMemo();
    expect(memo(null)).toBeNull();
    expect(memo(undefined)).toBeNull();
    expect(memo('')).toBeNull();
    expect(memo(null)).toBeNull();
  });

  it('equivale a fromIsoDate en cada valor', () => {
    const memo = isoDateMemo();
    for (const value of ['2026-01-31', '1999-12-01', null, '2026-02-28']) {
      expect(memo(value)?.getTime()).toBe(fromIsoDate(value)?.getTime());
    }
  });

  it('cada memo tiene su propio estado', () => {
    const a = isoDateMemo();
    const b = isoDateMemo();
    expect(a('2026-12-13')).not.toBe(b('2026-12-13'));
  });
});

import { describe, expect, it } from 'vitest';
import { withQuery } from '../api/client';
import type { OrgSettings } from '../api/types';
import { ticks } from '../charts';
import { severityOf } from '../pages/parts';
import { readMappings } from '../pages/Template';
import { can } from '../session';

describe('logic', () => {
  it('scales an axis with whole, even steps', () => {
    for (const max of [0, 1, 2, 5, 7, 23, 99, 1000]) {
      const steps = ticks(max);
      expect(steps[0]).toBe(0);
      expect(steps.at(-1)).toBeGreaterThanOrEqual(Math.max(1, max));
      expect(steps.every(Number.isInteger)).toBe(true);
      expect(steps.length).toBeLessThanOrEqual(7);
      expect(new Set(steps.slice(1).map((step, i) => step - (steps[i] ?? 0))).size).toBe(1);
    }
  });

  it('reads framework mappings one per line', () => {
    expect(readMappings('NIST CSF 2.0: PR.AA-01\n\n ISO/IEC 27001:2022: A.5.15 ')).toEqual([
      { framework: 'NIST CSF 2.0', reference: 'PR.AA-01' },
      { framework: 'ISO/IEC 27001:2022', reference: 'A.5.15' },
    ]);
  });

  it('classifies a risk with the limits of the organisation', () => {
    const settings = { mediumFrom: 5, highFrom: 10, criticalFrom: 20 } as OrgSettings;
    expect([1, 4, 5, 9, 10, 19, 20, 25].map((score) => severityOf(score, settings))).toEqual(['low', 'low', 'medium', 'medium', 'high', 'high', 'critical', 'critical']);
  });

  it('shows each role what it can do', () => {
    expect(['viewer', 'contributor', 'auditor', 'orgAdmin'].map((role) => (['contribute', 'audit', 'manage'] as const).filter((p) => can(role as never, p)).length)).toEqual([0, 1, 2, 3]);
  });

  it('leaves empty filters out of an address', () => {
    expect(withQuery('risks', { search: 'a&b', status: '', owner: null, page: 2 })).toBe('risks?search=a%26b&page=2');
    expect(withQuery('risks', {})).toBe('risks');
  });
});

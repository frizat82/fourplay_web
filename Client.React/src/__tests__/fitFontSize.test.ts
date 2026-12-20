import { describe, it, expect } from 'vitest';
import { fitFontSize } from '../utils/fitFontSize';

// The font size that keeps a pick's line no wider than the team name above it: full size when it
// already fits, shrunk in proportion when it doesn't, never below a readable floor.
describe('fitFontSize', () => {
  it('keeps the base size when the text already fits', () => {
    expect(fitFontSize({ base: 11, widthAtBase: 24, maxWidth: 30, min: 8 })).toBe(11);
  });

  it('shrinks in proportion so the text is no wider than the max', () => {
    // 40px at 11px must become <= 30px: 11 * 30 / 40 = 8.25
    expect(fitFontSize({ base: 11, widthAtBase: 40, maxWidth: 30, min: 8 })).toBe(8.25);
  });

  it('never goes below the floor', () => {
    expect(fitFontSize({ base: 11, widthAtBase: 80, maxWidth: 20, min: 8 })).toBe(8);
  });

  it('keeps the base size when either width is unmeasured (0)', () => {
    expect(fitFontSize({ base: 11, widthAtBase: 0, maxWidth: 30, min: 8 })).toBe(11);
    expect(fitFontSize({ base: 11, widthAtBase: 40, maxWidth: 0, min: 8 })).toBe(11);
  });
});

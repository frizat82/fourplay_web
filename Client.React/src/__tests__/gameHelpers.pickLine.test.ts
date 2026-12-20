import { describe, it, expect } from 'vitest';
import { pickLine } from '../utils/gameHelpers';
import type { GameView } from '../services/sportAdapter';

// The line a pick is graded against, as the league teased it: the adapter's GameView already holds
// this league's juiced numbers, and teased spreads and juiced totals aren't mirror images, so
// every side reads its own field, never another side's negated.
const game: GameView = {
  id: 'g1', homeTeam: 'MIN', awayTeam: 'DET',
  homeSpread: 3.5, awaySpread: 16.5, overThreshold: 37.5, underThreshold: 57.5,
  homeScore: null, awayScore: null, gameStatus: 'scheduled', gameTime: '2026-12-20T18:00:00Z',
};

describe('pickLine', () => {
  it("shows the away team's own teased spread", () => {
    expect(pickLine(game, 'DET', 'Spread')).toEqual({ text: '+16.5' });
  });

  it("shows the home team's own teased spread, not the away side negated", () => {
    expect(pickLine(game, 'MIN', 'Spread')).toEqual({ text: '+3.5' });
  });

  it('shows a negative spread with its sign and a zero spread as PK', () => {
    expect(pickLine({ ...game, homeSpread: -6.5 }, 'MIN', 'Spread')).toEqual({ text: '-6.5' });
    expect(pickLine({ ...game, homeSpread: 0 }, 'MIN', 'Spread')).toEqual({ text: 'PK' });
  });

  it("shows an Over pick's own threshold and an Under pick's own threshold", () => {
    expect(pickLine(game, 'MIN', 'Over')).toEqual({ text: '▲ 37.5', spoken: 'Over 37.5' });
    expect(pickLine(game, 'MIN', 'Under')).toEqual({ text: '▼ 57.5', spoken: 'Under 57.5' });
  });

  it('returns null when the game or its line is missing', () => {
    expect(pickLine(undefined, 'DET', 'Spread')).toBeNull();
    expect(pickLine({ ...game, awaySpread: null }, 'DET', 'Spread')).toBeNull();
    expect(pickLine({ ...game, overThreshold: null }, 'MIN', 'Over')).toBeNull();
  });
});

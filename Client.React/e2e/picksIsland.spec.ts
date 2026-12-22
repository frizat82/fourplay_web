import { test, expect } from '@playwright/test';
import { mockAuth } from './helpers/auth';
import type { NflPickDto } from '../src/types/picks';

const pick = (team: string, p: NflPickDto['pick'], id: number): NflPickDto =>
  ({ id, leagueId: 1, userId: 'test-user-id-001', userName: 'TestUser', team, pick: p, nflWeek: 2, season: 2024, dateCreated: '' });

test.describe('Your Picks card', () => {
  test('tapping a pick opens the Scores page on that game', async ({ page }) => {
    await mockAuth(page, { navigateTo: '/', userPicks: [pick('MIA', 'Spread', 1), pick('DAL', 'Under', 2)], gameStarted: true });

    await page.getByTestId('picks-island').getByTestId('pick-name-MIA-Spread').click();

    await expect(page).toHaveURL(/\/scores\?team=MIA$/);
    await expect(page.locator('[data-focused="true"]')).toContainText('MIA');
  });
});

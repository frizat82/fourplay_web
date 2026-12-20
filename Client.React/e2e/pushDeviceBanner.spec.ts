import { test, expect } from '@playwright/test';
import { mockAuth } from './helpers/auth';

// A browser that could subscribe (permission not blocked) but hasn't: what a new phone looks like.
test.use({ permissions: ['notifications'] });

test.describe('"Notifications aren\'t on for this device" banner', () => {
  test('shows on the home page when alerts reach another device, and Turn on opens the settings', async ({ page }) => {
    await mockAuth(page, { navigateTo: '/', pushDeviceCount: 1 });

    const banner = page.getByTestId('push-device-banner');
    await expect(banner).toContainText("Notifications aren't on for this device");
    await banner.getByRole('link', { name: /turn on/i }).click();
    await expect(page).toHaveURL(/\/account\/manage\/notifications$/);
  });

  test('stays away for a user with notifications on no device', async ({ page }) => {
    await mockAuth(page, { navigateTo: '/', pushDeviceCount: 0 });

    await expect(page.getByTestId('picks-island')).toBeVisible();
    await expect(page.getByTestId('push-device-banner')).toHaveCount(0);
  });

  test('stays dismissed after a reload', async ({ page }) => {
    await mockAuth(page, { navigateTo: '/', pushDeviceCount: 1 });

    await page.getByTestId('push-device-banner').getByRole('button', { name: /dismiss/i }).click();
    await expect(page.getByTestId('push-device-banner')).toHaveCount(0);

    await page.reload();
    await expect(page.getByTestId('picks-island')).toBeVisible();
    await expect(page.getByTestId('push-device-banner')).toHaveCount(0);
  });
});

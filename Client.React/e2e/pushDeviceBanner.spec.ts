import { test, expect } from '@playwright/test';
import { mockAuth } from './helpers/auth';

// A device that could turn notifications on but never subscribed: what a new phone looks like.
// Set up in the page rather than taken from the test browser, whose Web Push support and default
// notification permission differ between builds (CI's headless shell vs a full Chromium), so the
// banner's own gating would otherwise decide these tests instead of the behavior under test.
test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => {
    const w = window as unknown as Record<string, unknown>;
    if (!('PushManager' in window)) w.PushManager = function PushManager() {};
    const FakeNotification = function Notification() {} as unknown as Record<string, unknown>;
    FakeNotification.permission = 'default';
    FakeNotification.requestPermission = async () => 'default';
    w.Notification = FakeNotification;
  });
});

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

import { test, expect, type Page } from '@playwright/test';
import { mockAuth } from './helpers/auth';

// Live incident (CFB home-screen app, 2026-11-14): reopening the app from the background showed a
// plain white page — no splash, no title, not even our own background colour. The resume
// handler for the iOS Dynamic Island bug (useSafeAreaRefresh) hid <html> with display:none on
// every resume; on iOS that can leave the bare white canvas on screen. These run in a real
// browser so the CSS that the hook depends on is actually applied.

/**
 * Fires the resume event and records <html>'s state at the forced layout inside the handler (its
 * offsetHeight read) — the moment the old code had the page hidden — plus before and after.
 */
async function resumeAndRecord(page: Page) {
  return page.evaluate(() => {
    const root = document.documentElement;
    const snapshot = () => {
      const cs = getComputedStyle(root);
      return {
        display: cs.display,
        visibility: cs.visibility,
        insetTop: cs.getPropertyValue('--safe-inset-top').trim(),
        cls: root.className,
        style: root.getAttribute('style') ?? '',
      };
    };
    const states: ReturnType<typeof snapshot>[] = [];
    const real = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'offsetHeight')!;
    Object.defineProperty(root, 'offsetHeight', {
      configurable: true,
      get() { states.push(snapshot()); return real.get!.call(this); },
    });
    const before = snapshot();
    try {
      document.dispatchEvent(new Event('visibilitychange'));
    } finally {
      delete (root as unknown as Record<string, unknown>).offsetHeight;
    }
    return { before, states, after: snapshot() };
  });
}

test.describe('Resuming the installed app', () => {
  test.beforeEach(async ({ page }) => {
    await mockAuth(page, { navigateTo: '/' });
    await expect(page.getByRole('banner')).toBeVisible();
  });

  test('never hides the page while refreshing the safe-area insets', async ({ page }) => {
    const { states } = await resumeAndRecord(page);

    expect(states.length).toBeGreaterThan(0); // the refresh forced a layout
    for (const s of states) {
      expect(s.display).not.toBe('none');
      expect(s.visibility).toBe('visible');
    }
  });

  test('changes the inset variables during the refresh, so everything using them is recomputed', async ({ page }) => {
    const { before, states } = await resumeAndRecord(page);

    expect(states.some(s => s.insetTop !== before.insetTop)).toBe(true);
  });

  test('leaves <html> exactly as it found it', async ({ page }) => {
    const { before, after } = await resumeAndRecord(page);

    expect(after).toEqual(before);
    await expect(page.getByRole('banner')).toBeVisible();
  });
});

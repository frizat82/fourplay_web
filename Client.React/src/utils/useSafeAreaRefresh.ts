import { useEffect } from 'react';

/** global.css gives every `--safe-inset-*` a different (equivalent) value while this is on <html>. */
export const SAFE_AREA_REFRESH_CLASS = 'safe-area-refresh';

/**
 * Works around an iOS WebKit bug where `env(safe-area-inset-*)` goes stale after an installed
 * standalone PWA regains foreground from a modal overlay — most reproducibly the Safari sheet
 * opened by a cross-origin link (see AppLayout's "Switch to CFB/NFL" control and utils/pwa.ts).
 * Content that depends on `--safe-inset-top` (the fixed AppBar) then renders under the Dynamic
 * Island/status bar again until something forces WebKit to recompute the env() values.
 *
 * On resume this briefly switches the inset variables to a different value (SAFE_AREA_REFRESH_CLASS
 * in global.css), forces a synchronous layout so everything using them is recomputed, then
 * switches back. It must never hide the page: the previous version toggled <html> to
 * `display: none` on every resume, and on iOS that left the home-screen app on a plain white
 * page — no splash, no title, not even our background colour (CFB app, 2026-11-14).
 */
export function useSafeAreaRefresh() {
  useEffect(() => {
    const handleVisibilityChange = () => {
      if (document.visibilityState !== 'visible') return;
      const root = document.documentElement;
      root.classList.add(SAFE_AREA_REFRESH_CLASS);
      void root.offsetHeight; // force synchronous layout while the variables differ
      root.classList.remove(SAFE_AREA_REFRESH_CLASS);
    };
    document.addEventListener('visibilitychange', handleVisibilityChange);
    return () => document.removeEventListener('visibilitychange', handleVisibilityChange);
  }, []);
}

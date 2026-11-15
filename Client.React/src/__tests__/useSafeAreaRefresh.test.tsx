import { renderHook } from '@testing-library/react';
import { SAFE_AREA_REFRESH_CLASS, useSafeAreaRefresh } from '../utils/useSafeAreaRefresh';

// Wiring only — jsdom applies no CSS. The rules (page never hidden, insets actually change,
// nothing left behind) are asserted in a real browser by e2e/resumeRefresh.spec.ts.

function setVisibilityState(state: DocumentVisibilityState) {
  Object.defineProperty(document, 'visibilityState', { value: state, configurable: true });
}

/** Records class changes on <html> and layout reads (offsetHeight) in the order they happen. */
function recordRefresh(): { events: string[]; restore: () => void } {
  const root = document.documentElement;
  const events: string[] = [];
  const add = vi.spyOn(root.classList, 'add').mockImplementation((...names) => { events.push(`add ${names.join(' ')}`); });
  const remove = vi.spyOn(root.classList, 'remove').mockImplementation((...names) => { events.push(`remove ${names.join(' ')}`); });
  const offsetHeight = vi.spyOn(root, 'offsetHeight', 'get').mockImplementation(() => { events.push('layout'); return 0; });
  return { events, restore: () => { add.mockRestore(); remove.mockRestore(); offsetHeight.mockRestore(); } };
}

describe('useSafeAreaRefresh', () => {
  afterEach(() => {
    setVisibilityState('visible');
    document.documentElement.className = '';
    document.documentElement.removeAttribute('style');
  });

  it('applies the refresh class, forces layout while it is applied, then removes it', () => {
    setVisibilityState('visible');
    renderHook(() => useSafeAreaRefresh());
    const { events, restore } = recordRefresh();
    try {
      document.dispatchEvent(new Event('visibilitychange'));
      expect(events).toEqual([`add ${SAFE_AREA_REFRESH_CLASS}`, 'layout', `remove ${SAFE_AREA_REFRESH_CLASS}`]);
    } finally {
      restore();
    }
  });

  it('never touches inline styles on <html> (the old display:none toggle blanked the iOS app)', () => {
    setVisibilityState('visible');
    renderHook(() => useSafeAreaRefresh());

    document.dispatchEvent(new Event('visibilitychange'));

    expect(document.documentElement.getAttribute('style')).toBeNull();
    expect(document.documentElement.classList.contains(SAFE_AREA_REFRESH_CLASS)).toBe(false);
  });

  it('does nothing when the document is not visible', () => {
    setVisibilityState('hidden');
    renderHook(() => useSafeAreaRefresh());
    const { events, restore } = recordRefresh();
    try {
      document.dispatchEvent(new Event('visibilitychange'));
      expect(events).toEqual([]);
    } finally {
      restore();
    }
  });

  it('removes the listener on unmount', () => {
    const removeSpy = vi.spyOn(document, 'removeEventListener');
    const { unmount } = renderHook(() => useSafeAreaRefresh());
    unmount();

    expect(removeSpy).toHaveBeenCalledWith('visibilitychange', expect.any(Function));
    removeSpy.mockRestore();
  });
});

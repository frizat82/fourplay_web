import { describe, it, expect } from 'vitest';
import { shouldShowPushDevicePrompt, type PushDevicePromptState } from '../utils/pushDevicePrompt';

// The new-phone case: alerts are on for this sport on some other device, but this device was
// never subscribed, so nothing arrives here and nothing says why.
const newPhone: PushDevicePromptState = {
  pushSupported: true,
  iosNotInstalled: false,
  permission: 'default',
  subscribedHere: false,
  otherDeviceCount: 1,
  dismissed: false,
};

describe('shouldShowPushDevicePrompt', () => {
  it('shows on a device with no subscription when alerts reach another device', () => {
    expect(shouldShowPushDevicePrompt(newPhone)).toBe(true);
  });

  it('shows when permission was already granted but this device never subscribed', () => {
    expect(shouldShowPushDevicePrompt({ ...newPhone, permission: 'granted' })).toBe(true);
  });

  it('hides when this device is already subscribed', () => {
    expect(shouldShowPushDevicePrompt({ ...newPhone, subscribedHere: true })).toBe(false);
  });

  it('hides when the user has notifications on no device at all (never opted in)', () => {
    expect(shouldShowPushDevicePrompt({ ...newPhone, otherDeviceCount: 0 })).toBe(false);
  });

  it('hides when the device count could not be loaded', () => {
    expect(shouldShowPushDevicePrompt({ ...newPhone, otherDeviceCount: null })).toBe(false);
  });

  it('hides when the user blocked notifications on this device', () => {
    expect(shouldShowPushDevicePrompt({ ...newPhone, permission: 'denied' })).toBe(false);
  });

  it('hides where push is unsupported, or on iOS before the app is added to the Home Screen', () => {
    expect(shouldShowPushDevicePrompt({ ...newPhone, pushSupported: false })).toBe(false);
    expect(shouldShowPushDevicePrompt({ ...newPhone, iosNotInstalled: true })).toBe(false);
  });

  it('hides once dismissed on this device', () => {
    expect(shouldShowPushDevicePrompt({ ...newPhone, dismissed: true })).toBe(false);
  });
});

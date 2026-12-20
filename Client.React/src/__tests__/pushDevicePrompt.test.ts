import { describe, it, expect } from 'vitest';
import { canPromptOnThisDevice, type PushDevicePromptState } from '../utils/pushDevicePrompt';

// What this device alone says about whether the "notifications aren't on for this device" prompt
// may show. The rest (no subscription here, alerts reaching another device) is the banner's
// own check, covered in PushDeviceBanner.test.tsx.
const newPhone: PushDevicePromptState = {
  pushSupported: true,
  iosNotInstalled: false,
  permission: 'default',
  dismissed: false,
};

describe('canPromptOnThisDevice', () => {
  it('allows a device that can turn notifications on', () => {
    expect(canPromptOnThisDevice(newPhone)).toBe(true);
  });

  it('allows a device where permission was granted but nothing subscribed', () => {
    expect(canPromptOnThisDevice({ ...newPhone, permission: 'granted' })).toBe(true);
  });

  it('refuses when the user blocked notifications on this device', () => {
    expect(canPromptOnThisDevice({ ...newPhone, permission: 'denied' })).toBe(false);
  });

  it('refuses where push is unsupported, or on iOS before the app is added to the Home Screen', () => {
    expect(canPromptOnThisDevice({ ...newPhone, pushSupported: false })).toBe(false);
    expect(canPromptOnThisDevice({ ...newPhone, iosNotInstalled: true })).toBe(false);
  });

  it('refuses once dismissed on this device', () => {
    expect(canPromptOnThisDevice({ ...newPhone, dismissed: true })).toBe(false);
  });
});

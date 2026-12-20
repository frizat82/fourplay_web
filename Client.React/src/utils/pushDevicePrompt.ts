// Whether this device alone allows the "notifications aren't on for this device" prompt: it can
// turn notifications on, the user hasn't blocked them here, and hasn't dismissed the prompt here.
// The banner shows it only if, beyond this, the device has no subscription and the user's alerts
// reach some other device (the new-phone case).
export interface PushDevicePromptState {
  pushSupported: boolean;
  /** iOS only delivers Web Push to the app once it's added to the Home Screen. */
  iosNotInstalled: boolean;
  permission: NotificationPermission;
  dismissed: boolean;
}

export function canPromptOnThisDevice(s: PushDevicePromptState): boolean {
  return s.pushSupported && !s.iosNotInstalled && s.permission !== 'denied' && !s.dismissed;
}

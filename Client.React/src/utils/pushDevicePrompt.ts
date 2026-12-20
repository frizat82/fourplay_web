// Whether to prompt "notifications aren't on for this phone": the user gets this sport's alerts
// on some other device, but the device in hand was never subscribed (a new phone, a reinstalled
// app), so nothing arrives here and nothing says why. Never shown to someone who hasn't opted in
// anywhere, who blocked notifications here, or where this device can't turn them on.
export interface PushDevicePromptState {
  pushSupported: boolean;
  /** iOS only delivers Web Push to the app once it's added to the Home Screen. */
  iosNotInstalled: boolean;
  permission: NotificationPermission;
  subscribedHere: boolean;
  /** Devices that get this sport's alerts; null while unknown or if it couldn't be loaded. */
  otherDeviceCount: number | null;
  dismissed: boolean;
}

export function shouldShowPushDevicePrompt(s: PushDevicePromptState): boolean {
  return s.pushSupported
    && !s.iosNotInstalled
    && s.permission !== 'denied'
    && !s.subscribedHere
    && !s.dismissed
    && (s.otherDeviceCount ?? 0) > 0;
}

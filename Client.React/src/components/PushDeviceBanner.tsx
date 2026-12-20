import { useEffect, useState } from 'react';
import { Link as RouterLink } from 'react-router-dom';
import { Alert, Box, Button, IconButton } from '@mui/material';
import CloseIcon from '@mui/icons-material/Close';
import { useSportContext } from '../services/sport';
import { getExistingPushSubscription, isInstalledPwa, isIos, isPushSupported } from '../services/push';
import { getPushDeviceCount } from '../api/notifications';
import { shouldShowPushDevicePrompt } from '../utils/pushDevicePrompt';

const dismissedKey = (sport: string) => `FourPlayWebApp.PushDevicePromptDismissed.${sport}`;

/**
 * "Notifications aren't on for this device": web push subscriptions belong to one browser install,
 * so on a new phone the user's alerts keep going to the old one and nothing says why. Shown only
 * when this sport's alerts reach some other device and this one could turn them on; dismissing it
 * hides it on this device for good. Turning them on happens on the settings page, the one place
 * that subscribes a device.
 */
export default function PushDeviceBanner() {
  const { sport } = useSportContext();
  const [show, setShow] = useState(false);

  useEffect(() => {
    let cancelled = false;
    (async () => {
      const pushSupported = isPushSupported();
      const base = {
        pushSupported,
        iosNotInstalled: isIos() && !isInstalledPwa(),
        permission: pushSupported ? Notification.permission : 'default' as NotificationPermission,
        dismissed: localStorage.getItem(dismissedKey(sport)) === '1',
        subscribedHere: false,
        otherDeviceCount: 1,
      };
      // Settle everything this device knows first, so the server is only asked when the answer
      // can change what's shown.
      if (!shouldShowPushDevicePrompt(base)) return;
      if (await getExistingPushSubscription()) return;
      let otherDeviceCount: number | null = null;
      try {
        otherDeviceCount = (await getPushDeviceCount(sport)).count;
      } catch {
        // Unknown: say nothing rather than nag on a guess.
      }
      if (!cancelled) setShow(shouldShowPushDevicePrompt({ ...base, otherDeviceCount }));
    })();
    return () => { cancelled = true; };
  }, [sport]);

  if (!show) return null;

  const dismiss = () => {
    localStorage.setItem(dismissedKey(sport), '1');
    setShow(false);
  };

  // Only the close button sits beside the text: the home page column is narrow on a phone, and a
  // second action there squeezes the message to a word per line. Both controls are 44px targets.
  return (
    <Alert
      severity="info"
      data-testid="push-device-banner"
      action={
        <IconButton color="inherit" aria-label="Dismiss" onClick={dismiss} sx={{ width: 44, height: 44 }}>
          <CloseIcon fontSize="small" />
        </IconButton>
      }
    >
      Notifications aren't on for this device.
      <Box sx={{ mt: 0.5 }}>
        <Button variant="outlined" color="inherit" component={RouterLink} to="/account/manage/notifications" sx={{ minHeight: 44 }}>
          Turn on
        </Button>
      </Box>
    </Alert>
  );
}

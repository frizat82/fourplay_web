import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router-dom';
import { vi } from 'vitest';
import PushDeviceBanner from '../components/PushDeviceBanner';

const sportContext = { sport: 'CFB' as const, isCfb: true, isNfl: false };
vi.mock('../services/sport', () => ({ useSportContext: () => sportContext }));

const pushState = { supported: true, ios: false, installed: true, subscription: null as PushSubscription | null };
vi.mock('../services/push', () => ({
  isPushSupported: () => pushState.supported,
  isIos: () => pushState.ios,
  isInstalledPwa: () => pushState.installed,
  getExistingPushSubscription: async () => pushState.subscription,
}));

vi.mock('../api/notifications', () => ({ getPushDeviceCount: vi.fn() }));
import { getPushDeviceCount } from '../api/notifications';
const mockedCount = vi.mocked(getPushDeviceCount);

const renderBanner = () => render(<MemoryRouter><PushDeviceBanner /></MemoryRouter>);

describe('PushDeviceBanner', () => {
  beforeEach(() => {
    localStorage.clear();
    Object.assign(pushState, { supported: true, ios: false, installed: true, subscription: null });
    mockedCount.mockReset();
    vi.stubGlobal('Notification', { permission: 'default' });
  });

  afterEach(() => vi.unstubAllGlobals());

  it("tells a user with alerts on another device that this one isn't on, and links to turning it on", async () => {
    mockedCount.mockResolvedValue({ count: 1 });
    renderBanner();

    expect(await screen.findByText(/notifications aren't on for this device/i)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: /turn on/i })).toHaveAttribute('href', '/account/manage/notifications');
    expect(mockedCount).toHaveBeenCalledWith('CFB');
  });

  it('shows nothing to a user with notifications on no device', async () => {
    mockedCount.mockResolvedValue({ count: 0 });
    const { container } = renderBanner();

    await waitFor(() => expect(mockedCount).toHaveBeenCalled());
    expect(container).toBeEmptyDOMElement();
  });

  it('shows nothing, and never asks the server, when this device is already subscribed', async () => {
    pushState.subscription = { endpoint: 'https://push.example/here' } as PushSubscription;
    mockedCount.mockResolvedValue({ count: 2 });
    const { container } = renderBanner();

    await new Promise(r => setTimeout(r, 0));
    expect(container).toBeEmptyDOMElement();
    expect(mockedCount).not.toHaveBeenCalled();
  });

  it('shows nothing when the device count fails to load', async () => {
    mockedCount.mockRejectedValue(new Error('network'));
    const { container } = renderBanner();

    await waitFor(() => expect(mockedCount).toHaveBeenCalled());
    expect(container).toBeEmptyDOMElement();
  });

  it('stays hidden after it is dismissed, on later visits too', async () => {
    mockedCount.mockResolvedValue({ count: 1 });
    const { unmount } = renderBanner();

    await userEvent.click(await screen.findByRole('button', { name: /dismiss/i }));
    expect(screen.queryByText(/notifications aren't on/i)).not.toBeInTheDocument();
    unmount();

    const { container } = renderBanner();
    await new Promise(r => setTimeout(r, 0));
    expect(container).toBeEmptyDOMElement();
  });
});

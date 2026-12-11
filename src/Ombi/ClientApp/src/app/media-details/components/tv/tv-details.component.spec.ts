import { beforeEach, describe, expect, it, vi } from 'vitest';
import { of } from 'rxjs';
import { TvDetailsComponent } from './tv-details.component';

function createComponent() {
  const mockSearchService = {
    getTvInfo: vi.fn().mockResolvedValue({
      id: 1396,
      requestId: 0,
      banner: null,
      posterPath: null,
      images: { original: null },
      seasonRequests: [],
    }),
  };
  const mockRoute = {
    params: of({ tvdbId: 1396 }),
  };
  const mockSanitizer = {
    bypassSecurityTrustStyle: vi.fn((value: string) => value),
  };
  const mockDialog = {
    open: vi.fn(),
  };
  const mockMessageService = {
    send: vi.fn(),
    sendRequestEngineResultError: vi.fn(),
  };
  const mockRequestService = {
    getChildRequests: vi.fn().mockReturnValue(of([])),
  };
  const mockRequestService2 = {
    isTvManagedForProfileSearch: vi.fn().mockReturnValue(of(false)),
    getTvProfileSearchScope: vi.fn().mockReturnValue(of([{ seasonNumber: 1, episodeNumber: 2, title: 'Episode' }])),
    searchManagedTv: vi.fn().mockReturnValue(of({ result: true, message: 'Accepted' })),
  };
  const mockAuth = {
    hasRole: vi.fn().mockReturnValue(false),
  };
  const mockSonarrService = {};
  const mockSonarrFacade = {
    isEnabled: vi.fn().mockReturnValue(false),
  };
  const mockSettingsState = {
    getIssue: vi.fn().mockReturnValue(false),
  };

  const component = new TvDetailsComponent(
    mockSearchService as any,
    mockRoute as any,
    mockSanitizer as any,
    mockDialog as any,
    mockMessageService as any,
    mockRequestService as any,
    mockRequestService2 as any,
    mockAuth as any,
    mockSonarrService as any,
    mockSonarrFacade as any,
    mockSettingsState as any,
  );

  return { component, mockSearchService, mockRequestService, mockAuth, mockRequestService2, mockDialog, mockMessageService };
}

describe('TvDetailsComponent', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it.each(['admin', 'poweruser'])('allows %s to select and retry TV profiles without an extra role', async (role) => {
    const { component, mockAuth } = createComponent();
    mockAuth.hasRole.mockImplementation((requested: string) => requested === role);
    await component.ngOnInit();
    expect(component.isAdmin).toBe(true);
    expect(component.canSelectQualityProfile).toBe(true);
  });

  it('allows a non-admin TV user with SelectQualityProfile', async () => {
    const { component, mockAuth } = createComponent();
    mockAuth.hasRole.mockImplementation((role: string) => role === 'SelectQualityProfile');
    await component.ngOnInit();
    expect(component.isAdmin).toBe(false);
    expect(component.canSelectQualityProfile).toBe(true);
  });

  it('offers header profile search on available TV with no request', async () => {
    const { component, mockRequestService2, mockDialog } = createComponent();
    component.canSelectQualityProfile = true;
    component.tv = { id: 1396, requestId: 0, fullyAvailable: true } as any;
    mockDialog.open.mockReturnValue({ afterClosed: () => of({ profileId: 7, seasonNumber: 1, episodeNumber: 2 }) });
    expect(component.canSearchTvProfile()).toBe(true);
    await component.searchTvWithProfile();
    expect(mockRequestService2.searchManagedTv).toHaveBeenCalledWith(1396, 7, 1, 2);
  });

  it('keeps the header action hidden for unauthorized or pending request cases', () => {
    const { component } = createComponent();
    component.tv = { id: 1396, requestId: 0, partlyAvailable: true } as any;
    expect(component.canSearchTvProfile()).toBe(false);
    component.canSelectQualityProfile = true;
    component.tv.requestId = 2;
    component.tvRequest = [{ approved: false }] as any;
    expect(component.canSearchTvProfile()).toBe(false);
  });

  it('reports an empty live Sonarr scope without submitting a search', async () => {
    const { component, mockRequestService2, mockDialog, mockMessageService } = createComponent();
    component.canSelectQualityProfile = true;
    component.tv = { id: 1396, requestId: 0, fullyAvailable: true } as any;
    mockRequestService2.getTvProfileSearchScope.mockReturnValue(of([]));
    await component.searchTvWithProfile();
    expect(mockDialog.open).not.toHaveBeenCalled();
    expect(mockRequestService2.searchManagedTv).not.toHaveBeenCalled();
    expect(mockMessageService.send).toHaveBeenCalled();
  });

  it('shows the unavailable metadata state when the TV lookup returns null', async () => {
    const { component, mockSearchService, mockRequestService } = createComponent();
    mockSearchService.getTvInfo.mockResolvedValue(null as any);

    await expect(component.ngOnInit()).resolves.toBeUndefined();

    expect(component.metadataUnavailable).toBe(true);
    expect(component.tv).toBeNull();
    expect(mockRequestService.getChildRequests).not.toHaveBeenCalled();
  });

  it('shows the unavailable metadata state when the TV lookup fails', async () => {
    const { component, mockSearchService, mockRequestService } = createComponent();
    mockSearchService.getTvInfo.mockRejectedValue(new Error('metadata provider unavailable'));

    await expect(component.ngOnInit()).resolves.toBeUndefined();

    expect(component.metadataUnavailable).toBe(true);
    expect(component.tv).toBeUndefined();
    expect(mockRequestService.getChildRequests).not.toHaveBeenCalled();
  });

  it('keeps the normal details flow for a valid TV result', async () => {
    const { component } = createComponent();

    await component.ngOnInit();

    expect(component.metadataUnavailable).toBe(false);
    expect(component.tv.id).toBe(1396);
    expect(component.tv.images.original).toBeNull();
  });

  it('uses the normal TMDB poster path when appended poster images are missing', async () => {
    const { component, mockSearchService } = createComponent();
    mockSearchService.getTvInfo.mockResolvedValue({
      id: 282223,
      requestId: 0,
      banner: '/backdrop.jpg',
      posterPath: '/yellow-horse-poster.jpg',
      images: { original: null },
      seasonRequests: [],
    });

    await component.ngOnInit();

    expect(component.tv.images.original).toBe('https://image.tmdb.org/t/p/w300/yellow-horse-poster.jpg');
  });
});

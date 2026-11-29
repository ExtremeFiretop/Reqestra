import { describe, it, expect, vi } from 'vitest';
import { UpdateComponent } from './update.component';
import { UntypedFormBuilder } from '@angular/forms';
import { of, throwError } from 'rxjs';

function createComponent() {
  const mockSettingsService = {
    getUpdateSettings: vi.fn().mockReturnValue(of({
      autoUpdateEnabled: false,
      username: '',
      password: '',
      processName: 'Ombi',
      useScript: false,
      scriptLocation: '',
      windowsService: false,
      windowsServiceName: '',
      isWindows: true,
      testMode: false,
      updateSchedule: '0 0 0/6 1/1 * ? *',
    })),
    saveUpdateSettings: vi.fn().mockReturnValue(of(true)),
    about: vi.fn().mockReturnValue(of({
      version: '4.58.3',
      branch: 'Stable',
    })),
  };
  const mockUpdateService = {
    checkForUpdate: vi.fn().mockReturnValue(of({
      updateAvailable: true,
      updateVersionString: '4.58.3',
      updateVersion: 0,
      updateDate: new Date(),
      changeLogs: '',
      downloads: [],
    })),
  };
  const mockJobService = { forceUpdate: vi.fn().mockReturnValue(of(true)) };
  const fb = new UntypedFormBuilder();
  const mockNotify = { error: vi.fn(), success: vi.fn() };

  const comp = new UpdateComponent(
    mockSettingsService as any,
    mockUpdateService as any,
    mockNotify as any,
    fb,
    mockJobService as any,
  );
  return { comp, mockSettingsService, mockUpdateService, mockNotify, mockJobService };
}

describe('UpdateComponent', () => {
  it.each([
    ['4.73.1', 'v4.73.1'],
    ['v4.73.1', 'v4.73.1'],
    ['V4.73.1', 'v4.73.1'],
    ['vv4.73.1', 'v4.73.1'],
  ])('should display version %s as %s with exactly one prefix', (input, expected) => {
    const { comp } = createComponent();
    expect(comp.formatVersion(input)).toBe(expected);
  });

  it('should not duplicate the prefix in the update check notification', () => {
    const { comp, mockNotify, mockUpdateService } = createComponent();
    comp.ngOnInit();
    mockUpdateService.checkForUpdate.mockReturnValueOnce(of({
      updateAvailable: true,
      updateVersionString: 'v4.73.1',
    }));
    comp.checkForUpdate();
    expect(mockNotify.success).toHaveBeenCalledWith('Update available: v4.73.1');
  });

  it('should not duplicate the prefix in installation confirmation or success', () => {
    const { comp, mockNotify } = createComponent();
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    try {
      comp.ngOnInit();
      comp.updateStatus.updateVersionString = 'v4.73.1';
      comp.installUpdate();
      expect(window.confirm).toHaveBeenCalledWith(expect.stringContaining('Install Reqestra v4.73.1 now?'));
      expect(mockNotify.success).toHaveBeenCalledWith(
        'Update to v4.73.1 requested. Reqestra may disconnect while installing.'
      );
    } finally {
      vi.restoreAllMocks();
    }
  });
  it('should show the install action only when a new release is available', () => {
    const { comp, mockUpdateService } = createComponent();
    comp.ngOnInit();
    expect(comp.canInstallUpdate).toBe(true);
    mockUpdateService.checkForUpdate.mockReturnValueOnce(of({ updateAvailable: false }));
    comp.checkForUpdate();
    expect(comp.canInstallUpdate).toBe(false);
  });

  it('should queue a manual install even when scheduled auto-update is off', () => {
    const { comp, mockJobService, mockNotify } = createComponent();
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    comp.ngOnInit();
    expect(comp.form.get('autoUpdateEnabled').value).toBe(false);
    comp.installUpdate();
    expect(mockJobService.forceUpdate).toHaveBeenCalledTimes(1);
    expect(comp.updateRequested).toBe(true);
    expect(comp.canInstallUpdate).toBe(false);
    expect(mockNotify.success).toHaveBeenCalledWith(
      'Update to v4.58.3 requested. Reqestra may disconnect while installing.'
    );
    vi.restoreAllMocks();
  });

  it('should not queue an install when confirmation is declined', () => {
    const { comp, mockJobService } = createComponent();
    vi.spyOn(window, 'confirm').mockReturnValue(false);
    comp.ngOnInit();
    comp.installUpdate();
    expect(mockJobService.forceUpdate).not.toHaveBeenCalled();
    expect(comp.updateRequested).toBe(false);
    vi.restoreAllMocks();
  });

  it('should reject installation when settings are unsaved or Test Mode is on', () => {
    const { comp, mockJobService } = createComponent();
    comp.ngOnInit();
    const processName = comp.form.get('processName');
    processName.setValue('Changed-but-unsaved');
    // setValue() does not mark controls dirty; template user input does.
    processName.markAsDirty();
    expect(comp.form.dirty).toBe(true);
    expect(comp.canInstallUpdate).toBe(false);
    comp.installUpdate();
    comp.form.markAsPristine();
    comp.form.get('testMode').setValue(true);
    expect(comp.canInstallUpdate).toBe(false);
    comp.installUpdate();
    expect(mockJobService.forceUpdate).not.toHaveBeenCalled();
  });

  it('should display a failure when the server rejects or cannot queue the install', () => {
    const { comp, mockJobService, mockNotify } = createComponent();
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    comp.ngOnInit();
    mockJobService.forceUpdate.mockReturnValueOnce(of(false));
    comp.installUpdate();
    expect(comp.updateRequested).toBe(false);
    expect(mockNotify.error).toHaveBeenCalledWith(
      'The update was not queued (it may already be running).'
    );
    mockJobService.forceUpdate.mockReturnValueOnce(throwError(() => new Error('offline')));
    comp.installUpdate();
    expect(mockNotify.error).toHaveBeenCalledWith(
      'Connection interrupted or request failed; check Reqestra logs before retrying.'
    );
    expect(comp.updateRequested).toBe(false);
    vi.restoreAllMocks();
  });

  it('should load update settings and build form', () => {
    const { comp } = createComponent();
    comp.ngOnInit();
    expect(comp.form).toBeDefined();
    expect(comp.form.controls['autoUpdateEnabled'].value).toBe(false);
    expect(comp.form.controls['updateSchedule'].value).toBe('0 0 0/6 1/1 * ? *');
    expect(comp.form.controls['processName'].value).toBe('Ombi');
  });

  it('should load update status from update check', () => {
    const { comp } = createComponent();
    comp.ngOnInit();
    expect(comp.updateStatus).toBeDefined();
    expect(comp.updateStatus.updateAvailable).toBe(true);
    expect(comp.updateStatus.updateVersionString).toBe('4.58.3');
  });

  it('should check for update and notify when available', () => {
    const { comp, mockNotify } = createComponent();
    comp.ngOnInit();
    comp.checkForUpdate();
    expect(comp.updateStatus).toBeDefined();
    expect(comp.updateStatus.updateAvailable).toBe(true);
    expect(mockNotify.success).toHaveBeenCalledWith('Update available: v4.58.3');
  });

  it('should notify when already on latest version', () => {
    const { comp, mockNotify, mockUpdateService } = createComponent();
    mockUpdateService.checkForUpdate.mockReturnValue(of({
      updateAvailable: false,
      updateVersionString: '4.53.4',
      updateVersion: 0,
      updateDate: new Date(),
      changeLogs: '',
      downloads: [],
    }));
    comp.ngOnInit();
    comp.checkForUpdate();
    expect(mockNotify.success).toHaveBeenCalledWith('You are running the latest version.');
  });

  it('should save settings and notify success', () => {
    const { comp, mockNotify } = createComponent();
    comp.ngOnInit();
    comp.onSubmit(comp.form);
    expect(mockNotify.success).toHaveBeenCalledWith('Successfully saved Update settings');
  });

  it('should notify error on save failure', () => {
    const { comp, mockNotify, mockSettingsService } = createComponent();
    mockSettingsService.saveUpdateSettings.mockReturnValue(of(false));
    comp.ngOnInit();
    comp.onSubmit(comp.form);
    expect(mockNotify.error).toHaveBeenCalledWith('There was an error when saving the Update settings');
  });

  it('should not submit when form is invalid', () => {
    const { comp, mockNotify, mockSettingsService } = createComponent();
    comp.ngOnInit();
    // Force form invalid
    Object.defineProperty(comp.form, 'invalid', { get: () => true });
    comp.onSubmit(comp.form);
    expect(mockNotify.error).toHaveBeenCalledWith('Please check your entered values');
    expect(mockSettingsService.saveUpdateSettings).not.toHaveBeenCalled();
  });
});

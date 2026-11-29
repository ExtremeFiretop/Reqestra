import { Component, OnInit } from "@angular/core";
import { UntypedFormBuilder, UntypedFormGroup, ReactiveFormsModule, Validators } from "@angular/forms";
import { CommonModule } from "@angular/common";
import { RouterModule } from "@angular/router";
import { MatButtonModule } from "@angular/material/button";
import { MatFormFieldModule } from "@angular/material/form-field";
import { MatInputModule } from "@angular/material/input";
import { MatSelectModule } from "@angular/material/select";
import { MatSlideToggleModule } from "@angular/material/slide-toggle";
import { MatTooltipModule } from "@angular/material/tooltip";
import { TranslateModule } from "@ngx-translate/core";
import { finalize } from "rxjs/operators";

import { IUpdateSettings, IUpdateModel, IAbout } from "../../interfaces";
import { JobService, NotificationService, SettingsService } from "../../services";
import { UpdateService } from "../../services/update.service";

@Component({
    standalone: true,
    imports: [
        CommonModule,
        RouterModule,
        ReactiveFormsModule,
        MatButtonModule,
        MatFormFieldModule,
        MatInputModule,
        MatSelectModule,
        MatSlideToggleModule,
        MatTooltipModule,
        TranslateModule,
    ],
    templateUrl: "./update.component.html",
    styleUrls: ["./update.component.scss"],
})
export class UpdateComponent implements OnInit {

    public form: UntypedFormGroup;
    public updateStatus: IUpdateModel;
    public about: IAbout;
    public checkingForUpdate = false;
    public installingUpdate = false;
    public updateRequested = false;
    private settings: IUpdateSettings;

    // API versions may already start with "v". Add exactly one display prefix.
    public formatVersion(version: string): string {
        const normalized = (version ?? "").trim().replace(/^v+/i, "");
        return normalized ? `v${normalized}` : "";
    }

    public scheduleOptions = [
        { label: "Every 6 Hours", value: "0 0 0/6 1/1 * ? *" },
        { label: "Every 12 Hours", value: "0 0 0/12 1/1 * ? *" },
        { label: "Daily", value: "0 0 3 1/1 * ? *" },
        { label: "Weekly", value: "0 0 3 ? * MON *" },
    ];

    constructor(
        private settingsService: SettingsService,
        private updateService: UpdateService,
        private notificationService: NotificationService,
        private fb: UntypedFormBuilder,
        private jobService: JobService
    ) {}

    public ngOnInit() {
        this.settingsService.getUpdateSettings().subscribe(x => {
            this.settings = x;
            this.form = this.fb.group({
                autoUpdateEnabled: [x.autoUpdateEnabled],
                updateSchedule: [x.updateSchedule || this.scheduleOptions[0].value],
                processName: [x.processName || 'Ombi'],
                useScript: [x.useScript],
                scriptLocation: [x.scriptLocation, x.useScript ? Validators.required : []],
                windowsService: [x.windowsService],
                windowsServiceName: [x.windowsServiceName],
                testMode: [x.testMode],
                isWindows: [{ value: x.isWindows, disabled: true }],
            });

            this.form.get("useScript").valueChanges.subscribe(useScript => {
                const scriptLocation = this.form.get("scriptLocation");
                if (useScript) {
                    scriptLocation.setValidators(Validators.required);
                } else {
                    scriptLocation.clearValidators();
                }
                scriptLocation.updateValueAndValidity();
            });
        });

        this.updateService.checkForUpdate().subscribe(x => {
            this.updateStatus = x;
        });

        this.settingsService.about().subscribe(x => {
            this.about = x;
        });
    }

    // Manual installation does not require the scheduled auto-update setting.
    // Never submit while the user has unsaved settings or a request is pending.
    public get canInstallUpdate(): boolean {
        return !!this.updateStatus?.updateAvailable
            && !!this.form
            && this.form.valid
            && !this.form.dirty
            && !this.form.get("testMode")?.value
            && !this.checkingForUpdate
            && !this.installingUpdate
            && !this.updateRequested;
    }

    public installUpdate(): void {
        if (!this.canInstallUpdate) {
            return;
        }

        const version = this.formatVersion(this.updateStatus.updateVersionString);
        if (!window.confirm(
            `Install Reqestra ${version} now? The application will disconnect and restart. ` +
            "Ensure you have a current backup before proceeding."
        )) {
            return;
        }

        // The endpoint queues a Quartz job. A positive response means that the
        // request was accepted, not that the installation has finished.
        this.installingUpdate = true;
        this.jobService.forceUpdate().pipe(
            finalize(() => this.installingUpdate = false)
        ).subscribe({
            next: accepted => {
                if (accepted) {
                    this.updateRequested = true;
                    this.notificationService.success(
                        `Update to ${version} requested. Reqestra may disconnect while installing.`
                    );
                } else {
                    this.notificationService.error(
                        "The update was not queued (it may already be running)."
                    );
                }
            },
            error: () => {
                this.notificationService.error(
                    "Connection interrupted or request failed; check Reqestra logs before retrying."
                );
            }
        });
    }

    public onAutoUpdateToggle() {
        this.saveSettings();
    }

    public checkForUpdate() {
        this.checkingForUpdate = true;
        this.updateService.checkForUpdate().pipe(
            finalize(() => this.checkingForUpdate = false)
        ).subscribe({
            next: x => {
                this.updateStatus = x;
                if (x.updateAvailable) {
                    this.notificationService.success(`Update available: ${this.formatVersion(x.updateVersionString)}`);
                } else {
                    this.notificationService.success("You are running the latest version.");
                }
            },
            error: () => {
                this.notificationService.error("Unable to check for updates right now.");
            }
        });
    }

    private saveSettings() {
        this.form.get("scriptLocation").markAsTouched();
        if (this.form.invalid) {
            this.notificationService.error("Please fix validation errors before saving.");
            return;
        }
        const merged = { ...this.settings, ...this.form.value };
        this.settingsService.saveUpdateSettings(merged).subscribe(result => {
            if (result) {
                this.settings = merged;
                this.form.markAsPristine();
                this.notificationService.success("Successfully saved Update settings");
            } else {
                this.notificationService.error("There was an error when saving the Update settings");
            }
        });
    }

    public onSubmit(form: UntypedFormGroup) {
        if (form.invalid) {
            this.notificationService.error("Please check your entered values");
            return;
        }

        this.saveSettings();
    }
}

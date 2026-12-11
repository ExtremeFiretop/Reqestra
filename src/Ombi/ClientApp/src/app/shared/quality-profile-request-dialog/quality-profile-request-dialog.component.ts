import { CommonModule } from "@angular/common";
import { Component, Inject, OnInit } from "@angular/core";
import { FormsModule } from "@angular/forms";
import { MatButtonModule } from "@angular/material/button";
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from "@angular/material/dialog";
import { MatFormFieldModule } from "@angular/material/form-field";
import { MatProgressSpinnerModule } from "@angular/material/progress-spinner";
import { MatSelectModule } from "@angular/material/select";
import { firstValueFrom } from "rxjs";
import { IQualityProfileOption, IQualityProfileRequestDialogResult, RequestType } from "../../interfaces";
import { RadarrService, SonarrService } from "../../services";

export interface QualityProfileRequestDialogData {
    type: RequestType;
    is4K?: boolean;
    initialProfileId?: number;
    requireExplicitSelection?: boolean;
    mediaLevel?: boolean;
    tvScope?: { seasonNumber: number; episodeNumber: number; title: string }[];
}

@Component({
    standalone: true,
    selector: "quality-profile-request-dialog",
    imports: [
        CommonModule,
        FormsModule,
        MatButtonModule,
        MatDialogModule,
        MatFormFieldModule,
        MatProgressSpinnerModule,
        MatSelectModule,
    ],
    template: `
        <h2 mat-dialog-title>Quality Profile</h2>
        <mat-dialog-content>
            <p class="quality-profile-help" *ngIf="!data.mediaLevel">Choose the profile for this request. For an existing TV series, selecting a profile applies it to the whole series.</p>
            <p class="quality-profile-help" *ngIf="data.mediaLevel">Change the profile in the configured media manager and search again. The configured default is the manager's Reqestra default. For TV, the profile applies to the whole series, even when searching selected episodes. Only monitored items are eligible.</p>
            <ng-container *ngIf="data.tvScope?.length">
                <mat-form-field appearance="fill" class="quality-profile-field">
                    <mat-label>Sonarr search scope</mat-label>
                    <mat-select [(ngModel)]="seasonNumber" (selectionChange)="episodeNumber = undefined">
                        <mat-option [value]="undefined">All monitored episodes</mat-option>
                        <mat-option *ngFor="let season of scopeSeasons" [value]="season">Season {{ season }}</mat-option>
                    </mat-select>
                </mat-form-field>
                <mat-form-field appearance="fill" class="quality-profile-field" *ngIf="seasonNumber != null">
                    <mat-label>Episode</mat-label>
                    <mat-select [(ngModel)]="episodeNumber">
                        <mat-option [value]="undefined">All monitored episodes in season</mat-option>
                        <mat-option *ngFor="let episode of scopeEpisodes" [value]="episode.episodeNumber">{{ episode.episodeNumber }} — {{ episode.title }}</mat-option>
                    </mat-select>
                </mat-form-field>
            </ng-container>

            <div class="quality-profile-loading" *ngIf="loading">
                <mat-spinner diameter="32"></mat-spinner>
            </div>

            <mat-form-field appearance="fill" class="quality-profile-field" *ngIf="!loading">
                <mat-label>Profile</mat-label>
                <mat-select [(ngModel)]="selectedProfileId">
                    <mat-option [value]="0">Use configured default</mat-option>
                    <mat-option *ngFor="let profile of profiles" [value]="profile.id">
                        {{ profile.name }}
                    </mat-option>
                </mat-select>
            </mat-form-field>

            <p class="quality-profile-error" *ngIf="errorMessage">{{ errorMessage }}</p>
        </mat-dialog-content>
        <mat-dialog-actions align="end">
            <button mat-button (click)="cancel()">Cancel</button>
            <button mat-raised-button color="primary" [disabled]="loading" (click)="confirm()">
                {{ data.mediaLevel ? "Change Profile & Search Again" : data.requireExplicitSelection ? "Retry Request" : "Continue" }}
            </button>
        </mat-dialog-actions>
    `,
    styles: [`
        .quality-profile-help { margin: 0 0 1rem; }
        .quality-profile-field { width: 100%; min-width: 320px; }
        .quality-profile-loading { display: flex; justify-content: center; padding: 1.5rem 0; }
        .quality-profile-error { color: #c62828; margin: .5rem 0 0; }
    `]
})
export class QualityProfileRequestDialogComponent implements OnInit {
    public profiles: IQualityProfileOption[] = [];
    public selectedProfileId = 0;
    public loading = true;
    public seasonNumber?: number;
    public episodeNumber?: number;
    public get scopeSeasons(): number[] {
        return [...new Set((this.data.tvScope ?? []).map(episode => episode.seasonNumber))].sort((a, b) => a - b);
    }
    public get scopeEpisodes() {
        return (this.data.tvScope ?? []).filter(episode => episode.seasonNumber === this.seasonNumber)
            .sort((a, b) => a.episodeNumber - b.episodeNumber);
    }
    public errorMessage = "";

    constructor(
        @Inject(MAT_DIALOG_DATA) public data: QualityProfileRequestDialogData,
        private readonly dialogRef: MatDialogRef<QualityProfileRequestDialogComponent, IQualityProfileRequestDialogResult>,
        private readonly radarrService: RadarrService,
        private readonly sonarrService: SonarrService,
    ) {}

    public async ngOnInit(): Promise<void> {
        this.selectedProfileId = this.data.initialProfileId && this.data.initialProfileId > 0
            ? this.data.initialProfileId
            : 0;
        try {
            this.profiles = this.data.type === RequestType.movie
                ? await firstValueFrom(this.radarrService.getSelectableQualityProfiles(!!this.data.is4K))
                : await firstValueFrom(this.sonarrService.getSelectableQualityProfiles());
            if (this.selectedProfileId > 0 && !this.profiles.some(profile => profile.id === this.selectedProfileId)) {
                this.selectedProfileId = 0;
            }
        } catch {
            if (this.data.requireExplicitSelection) {
                // The configured-default option does not require the Arr profile list. If the
                // list cannot be loaded, fall back to that safe explicit retry choice rather
                // than accidentally submitting a stale initial profile id.
                this.selectedProfileId = 0;
            }
            this.errorMessage = this.data.requireExplicitSelection
                ? "Quality profiles could not be loaded. You can still retry using the configured default."
                : "Quality profiles could not be loaded. You can continue without a request-level override.";
            this.profiles = [];
        } finally {
            this.loading = false;
        }
    }

    public cancel(): void {
        this.dialogRef.close();
    }

    public confirm(): void {
        this.dialogRef.close(this.data.mediaLevel
            ? { profileId: this.selectedProfileId, seasonNumber: this.seasonNumber, episodeNumber: this.episodeNumber }
            : { profileId: this.selectedProfileId });
    }
}

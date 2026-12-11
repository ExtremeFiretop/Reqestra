import { describe, expect, it, vi } from "vitest";
import { of } from "rxjs";
import { RequestType } from "../../../../../interfaces";
import { TvRequestsPanelComponent } from "./tv-requests-panel.component";

function createComponent() {
    const requestService = {};
    const requestService2 = {
        reprocessRequest: vi.fn().mockReturnValue(of({ result: true })),
    };
    const messageService = {
        send: vi.fn(),
        sendRequestEngineResultError: vi.fn(),
    };
    const dialog = {
        open: vi.fn().mockReturnValue({ afterClosed: () => of({ profileId: 9 }) }),
    };
    const translateService = {
        instant: vi.fn((key: string) => key),
    };
    const component = new TvRequestsPanelComponent(
        requestService as any,
        requestService2 as any,
        messageService as any,
        dialog as any,
        translateService as any,
    );
    component.canSelectQualityProfile = true;

    return { component, requestService2, messageService, dialog };
}

describe("TvRequestsPanelComponent profile-aware retry", () => {
    it("uses queued importing and standby status classes for Arr queue states", () => {
        const { component } = createComponent();
        expect(component.getRequestStatusClass({ queued: true } as any)).toBe("queued");
        expect(component.getRequestStatusClass({ importing: true } as any)).toBe("importing");
        expect(component.getRequestStatusClass({ standby: true } as any)).toBe("standby");
    });

    it("uses searching and completed status classes for Arr lifecycle states", () => {
        const { component } = createComponent();
        expect(component.getRequestStatusClass({ searching: true } as any)).toBe("searching");
        expect(component.getRequestStatusClass({ completed: true } as any)).toBe("completed");
    });

    it("uses lifecycle-aware status classes for episodes", () => {
        const { component } = createComponent();
        const request = { approved: true, denied: false } as any;

        expect(component.getEpisodeStatusClass({ downloading: true } as any, request)).toBe("downloading");
        expect(component.getEpisodeStatusClass({ importing: true } as any, request)).toBe("importing");
        expect(component.getEpisodeStatusClass({ standby: true } as any, request)).toBe("standby");
        expect(component.getEpisodeStatusClass({ queued: true } as any, request)).toBe("queued");
        expect(component.getEpisodeStatusClass({ searching: true } as any, request)).toBe("searching");
        expect(component.getEpisodeStatusClass({ completed: true } as any, request)).toBe("completed");
    });
    it("reprocesses an owned available downloading request with the selected profile", async () => {
        const { component, requestService2 } = createComponent();
        const request = {
            id: 51,
            approved: true,
            available: true,
            downloading: true,
            denied: false,
            qualityOverride: 3,
            requestedUser: { userName: "owner" },
            parentRequest: { qualityOverride: 3 },
        } as any;

        expect(component.canRetryWithProfile(request)).toBe(true);
        await component.reProcessRequestWithProfile(request);

        expect(requestService2.reprocessRequest).toHaveBeenCalledWith(51, RequestType.tvShow, false, 9);
        expect(request.qualityOverride).toBe(9);
        expect(request.parentRequest.qualityOverride).toBe(9);
    });

    it("allows configured-default zero for an owned profile retry", async () => {
        const { component, requestService2, dialog } = createComponent();
        dialog.open.mockReturnValue({ afterClosed: () => of({ profileId: 0 }) });
        const request = {
            id: 58,
            approved: true,
            available: false,
            denied: false,
            qualityOverride: 9,
            requestedUser: { userName: "owner" },
            parentRequest: { qualityOverride: 9 },
        } as any;

        await component.reProcessRequestWithProfile(request);

        expect(requestService2.reprocessRequest).toHaveBeenCalledWith(58, RequestType.tvShow, false, 0);
        expect(request.qualityOverride).toBe(0);
        expect(request.parentRequest.qualityOverride).toBe(0);
    });

    it("lets a selector retry someone else's approved TV request", async () => {
        const { component, requestService2 } = createComponent();
        const request = {
            id: 63,
            approved: true,
            available: true,
            denied: false,
            qualityOverride: 3,
            requestedUser: { userName: "other-user" },
            parentRequest: { qualityOverride: 3 },
        } as any;

        expect(component.canRetryWithProfile(request)).toBe(true);
        await component.reProcessRequestWithProfile(request);
        expect(requestService2.reprocessRequest).toHaveBeenCalledWith(63, RequestType.tvShow, false, 9);
        expect(request.qualityOverride).toBe(9);
    });

    it("does not offer profile retry without SelectQualityProfile or a privileged role", () => {
        const { component } = createComponent();
        component.canSelectQualityProfile = false;
        expect(component.canRetryWithProfile({ approved: true, denied: false } as any)).toBe(false);
    });

    it("does not offer profile retry while pending or denied", () => {
        const { component } = createComponent();
        const request = {
            approved: false,
            available: false,
            denied: false,
            requestedUser: { userName: "owner" },
        } as any;

        expect(component.canRetryWithProfile(request)).toBe(false);

        request.approved = true;
        request.denied = true;
        expect(component.canRetryWithProfile(request)).toBe(false);
    });
});

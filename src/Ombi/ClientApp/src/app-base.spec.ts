import { describe, expect, it } from "vitest";
import { readAppBase } from "./app-base";

describe("SPA base path", () => {
    it.each([
        ["/", ""], ["/requests/", "/requests"], ["/requests", "/requests"],
        ["/media/requests/", "/media/requests"], ["/a&b/", "/a&b"]
    ])("reads %s independently of the current route", (href, expected) => {
        const doc = document.implementation.createHTMLDocument();
        const base = doc.createElement("base");
        base.setAttribute("href", href);
        doc.head.appendChild(base);
        expect(readAppBase(doc)).toBe(expected);
    });

    it.each(["//example.invalid/", "https://example.invalid/", "/\\example.invalid/"])(
        "rejects non-local base %s", href => {
            const doc = document.implementation.createHTMLDocument();
            const base = doc.createElement("base");
            base.setAttribute("href", href);
            doc.head.appendChild(base);
            expect(() => readAppBase(doc)).toThrow();
        }
    );
});

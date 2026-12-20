// The server writes a directory URL. API services append their own leading slash.
export function readAppBase(doc: Document): string {
    const href = doc.querySelector("base[href]")?.getAttribute("href") ?? "/";
    if (!href.startsWith("/") || href.startsWith("//") || /[\\?#\u0000-\u001f]/.test(href)) {
        throw new Error("Expected a local application base path");
    }
    return href.replace(/\/+$/, "");
}

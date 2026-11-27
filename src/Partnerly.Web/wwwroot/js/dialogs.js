// Progressive enhancement of <details class="ui-dialog">: without JavaScript the form opens inline and posts normally.
// With JavaScript the same form moves into a modal <dialog> (the prototype's open()): focus stays inside, Esc and the
// backdrop close it, and focus returns to the trigger. The form, its antiforgery token and its action are unchanged.
"use strict";
const focusable = 'a[href],button:not([disabled]),input:not([disabled]):not([type="hidden"]),select:not([disabled]),textarea:not([disabled]),[tabindex]:not([tabindex="-1"])';

for (const details of document.querySelectorAll("details.ui-dialog")) {
    const summary = details.querySelector(":scope > summary");
    const body = details.querySelector(":scope > .ui-dialog-body");
    if (!summary || !body || typeof HTMLDialogElement !== "function") continue;

    const dialog = document.createElement("dialog");
    const heading = body.querySelector("h2");
    if (heading) {
        heading.id ||= "dialog-" + Math.random().toString(36).slice(2);
        dialog.setAttribute("aria-labelledby", heading.id);
    }
    const close = document.createElement("button");
    close.type = "button";
    close.className = "btn secondary dialog-close";
    close.setAttribute("aria-label", "Close");
    close.textContent = "×";
    (body.querySelector(":scope > .row.between") || body).append(close);

    const trigger = document.createElement("button");
    trigger.type = "button";
    trigger.className = summary.className;
    trigger.textContent = summary.textContent;
    trigger.setAttribute("aria-haspopup", "dialog");

    const startOpen = details.open;
    dialog.append(body);
    details.replaceWith(trigger);
    trigger.after(dialog);

    const show = () => {
        dialog.showModal();
        (dialog.querySelector("input:not([type=hidden]),select,textarea") || close).focus();
    };
    trigger.addEventListener("click", show);
    close.addEventListener("click", () => dialog.close());
    dialog.addEventListener("close", () => trigger.focus());
    dialog.addEventListener("click", event => {
        if (event.target === dialog) dialog.close();
    });
    // Keep Tab / Shift+Tab inside the dialog.
    dialog.addEventListener("keydown", event => {
        if (event.key !== "Tab") return;
        const items = [...dialog.querySelectorAll(focusable)].filter(el => el.offsetParent !== null);
        if (items.length === 0) return;
        const first = items[0], last = items[items.length - 1];
        if (event.shiftKey && document.activeElement === first) {
            event.preventDefault();
            last.focus();
        } else if (!event.shiftKey && document.activeElement === last) {
            event.preventDefault();
            first.focus();
        }
    });
    if (startOpen) show();
}

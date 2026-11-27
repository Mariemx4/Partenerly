// Frame behaviour from the prototype's responsive layer: off-canvas menu under 800px, public menu toggle, avatar menu,
// workspace switcher. Every destination is a real link or a normal POST form, so the pages also work without JavaScript.
// No markup is built from data here: elements are created with createElement/textContent only.
"use strict";
document.documentElement.classList.add("js");

const mobile = () => window.matchMedia("(max-width:800px)").matches;
const side = document.querySelector(".layout>aside");
const scrim = document.querySelector(".rsp-scrim");
const menuToggle = document.querySelector('[data-rsp="menu"]');
const publicToggle = document.querySelector('[data-rsp="public"]');
const publicLinks = document.getElementById("public-menu");
let drawer = false;

function syncInert() {
    if (side) side.inert = mobile() && !drawer;
}

function openDrawer() {
    drawer = true;
    syncInert();
    side?.classList.add("rsp-open");
    scrim?.classList.add("rsp-open");
    menuToggle?.setAttribute("aria-expanded", "true");
    // Focus once the drawer is rendered (it was visibility:hidden and inert a frame ago).
    setTimeout(() => side?.querySelector(".rsp-close")?.focus(), 30);
}

function closeAll(returnFocus) {
    const wasOpen = drawer || publicLinks?.classList.contains("rsp-open");
    drawer = false;
    for (const el of document.querySelectorAll(".rsp-open")) el.classList.remove("rsp-open");
    menuToggle?.setAttribute("aria-expanded", "false");
    publicToggle?.setAttribute("aria-expanded", "false");
    syncInert();
    if (returnFocus && wasOpen) (menuToggle || publicToggle)?.focus();
}

document.addEventListener("click", event => {
    const control = event.target.closest("[data-rsp]");
    if (control) {
        event.preventDefault();
        const kind = control.dataset.rsp;
        if (kind === "menu") drawer ? closeAll(true) : openDrawer();
        else if (kind === "close") closeAll(true);
        else if (kind === "public") {
            const open = !publicLinks.classList.contains("rsp-open");
            publicLinks.classList.toggle("rsp-open", open);
            control.setAttribute("aria-expanded", String(open));
            if (open) publicLinks.querySelector("a")?.focus();
        }
        return;
    }
    // Clicking outside an open menu (avatar menu, public menu) closes it.
    for (const menu of document.querySelectorAll("details.menu[open]")) {
        if (!menu.contains(event.target)) menu.open = false;
    }
    if (publicLinks?.classList.contains("rsp-open") && !publicLinks.contains(event.target)) closeAll(false);
});

document.addEventListener("keydown", event => {
    if (event.key !== "Escape") return;
    const menu = document.querySelector("details.menu[open]");
    if (menu) {
        menu.open = false;
        menu.querySelector("summary")?.focus();
        return;
    }
    if (drawer || publicLinks?.classList.contains("rsp-open")) closeAll(true);
});

window.addEventListener("resize", () => {
    if (!mobile() && drawer) closeAll(false);
    syncInert();
});
syncInert();

// The switcher is a normal POST form with a Switch button; with JavaScript it submits on change.
for (const select of document.querySelectorAll("select[data-autosubmit]")) {
    select.addEventListener("change", () => select.form.requestSubmit());
}

// Pointer-driven highlight of the .spot card (prototype pointermove). CSSOM custom properties are allowed by the CSP.
if (window.matchMedia("(hover:hover) and (prefers-reduced-motion:no-preference)").matches) {
    document.addEventListener("pointermove", event => {
        const spot = event.target.closest?.(".spot");
        if (!spot) return;
        const r = spot.getBoundingClientRect();
        spot.style.setProperty("--px", ((event.clientX - r.left) / r.width) * 100 + "%");
        spot.style.setProperty("--py", ((event.clientY - r.top) / r.height) * 100 + "%");
    });
}

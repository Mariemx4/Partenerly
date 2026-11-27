// Both menus retain ordinary links so every destination supports refresh and browser history.
const toggles = document.querySelectorAll("[data-toggle]");

function setMenu(id, open) {
    const menu = document.getElementById(id);
    if (!menu) return;
    menu.classList.toggle("rsp-open", open);
    for (const toggle of toggles) {
        if (toggle.dataset.toggle === id) toggle.setAttribute("aria-expanded", String(open));
    }
}

for (const toggle of toggles) {
    toggle.addEventListener("click", () => {
        const menu = document.getElementById(toggle.dataset.toggle);
        const open = !menu.classList.contains("rsp-open");
        setMenu(menu.id, open);
        if (menu.id === "workspace-menu") {
            if (open) menu.querySelector("button").focus();
            else document.querySelector(".rsp-menu-toggle").focus();
        }
    });
}

document.addEventListener("keydown", event => {
    if (event.key !== "Escape") return;
    const openMenu = document.querySelector(".rsp-open");
    if (!openMenu) return;
    setMenu(openMenu.id, false);
    document.querySelector('[aria-controls="' + openMenu.id + '"]')?.focus();
});

document.addEventListener("click", event => {
    const openMenu = document.querySelector(".rsp-open");
    if (openMenu && !openMenu.contains(event.target) && !event.target.closest("[data-toggle]")) {
        setMenu(openMenu.id, false);
    }
});

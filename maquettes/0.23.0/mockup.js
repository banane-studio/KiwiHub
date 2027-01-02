/* KiwiHub 0.23.0 — maquettes visuelles (prototype isolé, données fictives, aucun réseau) */
(function () {
  "use strict";

  /* ------------------------------------------------------------------ */
  /* Icônes SVG inline (aucune dépendance, aucun appel réseau)           */
  /* ------------------------------------------------------------------ */

  const ICONS = `
<svg xmlns="http://www.w3.org/2000/svg" style="position:absolute;width:0;height:0;overflow:hidden" aria-hidden="true" focusable="false">
  <symbol id="i-compass" viewBox="0 0 24 24"><circle cx="12" cy="12" r="10"/><polygon points="16.24 7.76 14.12 14.12 7.76 16.24 9.88 9.88 16.24 7.76"/></symbol>
  <symbol id="i-gamepad" viewBox="0 0 24 24"><line x1="6" x2="10" y1="11" y2="11"/><line x1="8" x2="8" y1="9" y2="13"/><line x1="15" x2="15.01" y1="12" y2="12"/><line x1="18" x2="18.01" y1="10" y2="10"/><rect x="2" y="6" width="20" height="12" rx="2"/></symbol>
  <symbol id="i-tag" viewBox="0 0 24 24"><path d="M12.586 2.586A2 2 0 0 0 11.172 2H4a2 2 0 0 0-2 2v7.172a2 2 0 0 0 .586 1.414l8.704 8.704a2.426 2.426 0 0 0 3.42 0l6.58-6.58a2.426 2.426 0 0 0 0-3.42z"/><circle cx="7.5" cy="7.5" r=".6" fill="currentColor" stroke="none"/></symbol>
  <symbol id="i-library" viewBox="0 0 24 24"><path d="m16 6 4 14"/><path d="M12 6v14"/><path d="M8 8v12"/><path d="M4 4v16"/></symbol>
  <symbol id="i-package" viewBox="0 0 24 24"><path d="M11 21.73a2 2 0 0 0 2 0l7-4A2 2 0 0 0 21 16V8a2 2 0 0 0-1-1.73l-7-4a2 2 0 0 0-2 0l-7 4A2 2 0 0 0 3 8v8a2 2 0 0 0 1 1.73z"/><path d="M12 22V12"/><path d="m3.3 7 8.7 5 8.7-5"/><path d="m7.5 4.27 9 5.15"/></symbol>
  <symbol id="i-layers" viewBox="0 0 24 24"><path d="M12.83 2.18a2 2 0 0 0-1.66 0L2.6 6.08a1 1 0 0 0 0 1.83l8.58 3.91a2 2 0 0 0 1.66 0l8.58-3.9a1 1 0 0 0 0-1.83z"/><path d="m22 17.65-9.17 4.16a2 2 0 0 1-1.66 0L2 17.65"/><path d="m22 12.65-9.17 4.16a2 2 0 0 1-1.66 0L2 12.65"/></symbol>
  <symbol id="i-folder" viewBox="0 0 24 24"><path d="M20 20a2 2 0 0 0 2-2V8a2 2 0 0 0-2-2h-7.9a2 2 0 0 1-1.69-.9L9.6 3.9A2 2 0 0 0 7.93 3H4a2 2 0 0 0-2 2v13a2 2 0 0 0 2 2Z"/></symbol>
  <symbol id="i-folder-open" viewBox="0 0 24 24"><path d="m6 14 1.5-2.9A2 2 0 0 1 9.24 10H20a2 2 0 0 1 1.94 2.5l-1.54 6a2 2 0 0 1-1.95 1.5H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h3.9a2 2 0 0 1 1.69.9l.81 1.2a2 2 0 0 0 1.67.9H18a2 2 0 0 1 2 2v2"/></symbol>
  <symbol id="i-coffee" viewBox="0 0 24 24"><path d="M10 2v2"/><path d="M14 2v2"/><path d="M16 8a1 1 0 0 1 1 1v8a4 4 0 0 1-4 4H7a4 4 0 0 1-4-4V9a1 1 0 0 1 1-1h14a4 4 0 1 1 0 8h-1"/><path d="M6 2v2"/></symbol>
  <symbol id="i-book-open" viewBox="0 0 24 24"><path d="M12 7v14"/><path d="M3 18a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1h5a4 4 0 0 1 4 4 4 4 0 0 1 4-4h5a1 1 0 0 1 1 1v13a1 1 0 0 1-1 1h-6a3 3 0 0 0-3 3 3 3 0 0 0-3-3z"/></symbol>
  <symbol id="i-globe" viewBox="0 0 24 24"><circle cx="12" cy="12" r="10"/><path d="M12 2a14.5 14.5 0 0 0 0 20 14.5 14.5 0 0 0 0-20"/><path d="M2 12h20"/></symbol>
  <symbol id="i-settings" viewBox="0 0 24 24"><path d="M12.22 2h-.44a2 2 0 0 0-2 2v.18a2 2 0 0 1-1 1.73l-.43.25a2 2 0 0 1-2 0l-.15-.08a2 2 0 0 0-2.73.73l-.22.38a2 2 0 0 0 .73 2.73l.15.1a2 2 0 0 1 1 1.72v.51a2 2 0 0 1-1 1.74l-.15.09a2 2 0 0 0-.73 2.73l.22.38a2 2 0 0 0 2.73.73l.15-.08a2 2 0 0 1 2 0l.43.25a2 2 0 0 1 1 1.73V20a2 2 0 0 0 2 2h.44a2 2 0 0 0 2-2v-.18a2 2 0 0 1 1-1.73l.43-.25a2 2 0 0 1 2 0l.15.08a2 2 0 0 0 2.73-.73l.22-.39a2 2 0 0 0-.73-2.73l-.15-.08a2 2 0 0 1-1-1.74v-.5a2 2 0 0 1 1-1.74l.15-.09a2 2 0 0 0 .73-2.73l-.22-.38a2 2 0 0 0-2.73-.73l-.15.08a2 2 0 0 1-2 0l-.43-.25a2 2 0 0 1-1-1.73V4a2 2 0 0 0-2-2z"/><circle cx="12" cy="12" r="3"/></symbol>
  <symbol id="i-search" viewBox="0 0 24 24"><circle cx="11" cy="11" r="8"/><path d="m21 21-4.3-4.3"/></symbol>
  <symbol id="i-command" viewBox="0 0 24 24"><path d="M15 6v12a3 3 0 1 0 3-3H6a3 3 0 1 0 3 3V6a3 3 0 1 0-3 3h12a3 3 0 1 0-3-3"/></symbol>
  <symbol id="i-chevron-down" viewBox="0 0 24 24"><path d="m6 9 6 6 6-6"/></symbol>
  <symbol id="i-chevron-left" viewBox="0 0 24 24"><path d="m15 18-6-6 6-6"/></symbol>
  <symbol id="i-chevron-right" viewBox="0 0 24 24"><path d="m9 18 6-6-6-6"/></symbol>
  <symbol id="i-play" viewBox="0 0 24 24"><polygon points="6 3 20 12 6 21 6 3" fill="currentColor" stroke="none"/></symbol>
  <symbol id="i-refresh" viewBox="0 0 24 24"><path d="M3 12a9 9 0 0 1 9-9 9.75 9.75 0 0 1 6.74 2.74L21 8"/><path d="M21 3v5h-5"/><path d="M21 12a9 9 0 0 1-9 9 9.75 9.75 0 0 1-6.74-2.74L3 16"/><path d="M8 16H3v5"/></symbol>
  <symbol id="i-external" viewBox="0 0 24 24"><path d="M15 3h6v6"/><path d="M10 14 21 3"/><path d="M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6"/></symbol>
  <symbol id="i-star" viewBox="0 0 24 24"><polygon points="12 2 15.09 8.26 22 9.27 17 14.14 18.18 21.02 12 17.77 5.82 21.02 7 14.14 2 9.27 8.91 8.26 12 2"/></symbol>
  <symbol id="i-check" viewBox="0 0 24 24"><path d="M20 6 9 17l-5-5"/></symbol>
  <symbol id="i-check-circle" viewBox="0 0 24 24"><circle cx="12" cy="12" r="10"/><path d="m9 12 2 2 4-4"/></symbol>
  <symbol id="i-alert-triangle" viewBox="0 0 24 24"><path d="m21.73 18-8-14a2 2 0 0 0-3.48 0l-8 14A2 2 0 0 0 4 21h16a2 2 0 0 0 1.73-3"/><path d="M12 9v4"/><path d="M12 17h.01"/></symbol>
  <symbol id="i-circle-alert" viewBox="0 0 24 24"><circle cx="12" cy="12" r="10"/><line x1="12" x2="12" y1="8" y2="12"/><line x1="12" x2="12.01" y1="16" y2="16"/></symbol>
  <symbol id="i-info" viewBox="0 0 24 24"><circle cx="12" cy="12" r="10"/><path d="M12 16v-4"/><path d="M12 8h.01"/></symbol>
  <symbol id="i-clock" viewBox="0 0 24 24"><circle cx="12" cy="12" r="10"/><polyline points="12 6 12 12 16 14"/></symbol>
  <symbol id="i-shield-check" viewBox="0 0 24 24"><path d="M20 13c0 5-3.5 7.5-7.66 8.95a1 1 0 0 1-.67-.01C7.5 20.5 4 18 4 13V6a1 1 0 0 1 1-1c2 0 4.5-1.2 6.24-2.72a1.17 1.17 0 0 1 1.52 0C14.51 3.81 17 5 19 5a1 1 0 0 1 1 1z"/><path d="m9 12 2 2 4-4"/></symbol>
  <symbol id="i-sliders" viewBox="0 0 24 24"><line x1="21" x2="14" y1="4" y2="4"/><line x1="10" x2="3" y1="4" y2="4"/><line x1="21" x2="12" y1="12" y2="12"/><line x1="8" x2="3" y1="12" y2="12"/><line x1="21" x2="16" y1="20" y2="20"/><line x1="12" x2="3" y1="20" y2="20"/><line x1="14" x2="14" y1="2" y2="6"/><line x1="8" x2="8" y1="10" y2="14"/><line x1="16" x2="16" y1="18" y2="22"/></symbol>
  <symbol id="i-x" viewBox="0 0 24 24"><path d="M18 6 6 18"/><path d="m6 6 12 12"/></symbol>
  <symbol id="i-bookmark" viewBox="0 0 24 24"><path d="m19 21-7-4-7 4V5a2 2 0 0 1 2-2h10a2 2 0 0 1 2 2v16z"/></symbol>
  <symbol id="i-trash" viewBox="0 0 24 24"><path d="M3 6h18"/><path d="M19 6v14c0 1-1 2-2 2H7c-1 0-2-1-2-2V6"/><path d="M8 6V4c0-1 1-2 2-2h4c1 0 2 1 2 2v2"/><line x1="10" x2="10" y1="11" y2="17"/><line x1="14" x2="14" y1="11" y2="17"/></symbol>
  <symbol id="i-store" viewBox="0 0 24 24"><path d="M3.5 9 5 4h14l1.5 5"/><path d="M4 9v11h16V9"/><path d="M3 9a3 3 0 0 0 4.5 2.2A3 3 0 0 0 12 11.5a3 3 0 0 0 4.5-.3A3 3 0 0 0 21 9"/><path d="M9.5 20v-5.5h5V20"/></symbol>
  <symbol id="i-download" viewBox="0 0 24 24"><path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/><polyline points="7 10 12 15 17 10"/><line x1="12" x2="12" y1="15" y2="3"/></symbol>
  <symbol id="i-sparkles" viewBox="0 0 24 24"><path d="M9.937 15.5A2 2 0 0 0 8.5 14.063l-6.135-1.582a.5.5 0 0 1 0-.962L8.5 9.936A2 2 0 0 0 9.937 8.5l1.582-6.135a.5.5 0 0 1 .963 0L14.063 8.5A2 2 0 0 0 15.5 9.937l6.135 1.581a.5.5 0 0 1 0 .964L15.5 14.063a2 2 0 0 0-1.437 1.437l-1.582 6.135a.5.5 0 0 1-.963 0z"/><path d="M20 3v4"/><path d="M22 5h-4"/><path d="M4 17v2"/><path d="M5 18H3"/></symbol>
  <symbol id="i-trending-down" viewBox="0 0 24 24"><polyline points="22 17 13.5 8.5 8.5 13.5 2 7"/><polyline points="16 17 22 17 22 11"/></symbol>
  <symbol id="i-file-text" viewBox="0 0 24 24"><path d="M15 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V7Z"/><path d="M14 2v4a2 2 0 0 0 2 2h4"/><path d="M10 9H8"/><path d="M16 13H8"/><path d="M16 17H8"/></symbol>
  <symbol id="i-rocket" viewBox="0 0 24 24"><path d="M4.5 16.5c-1.5 1.26-2 5-2 5s3.74-.5 5-2c.71-.84.7-2.13-.09-2.91a2.18 2.18 0 0 0-2.91-.09z"/><path d="m12 15-3-3a22 22 0 0 1 2-3.95A12.88 12.88 0 0 1 22 2c0 2.72-.78 7.5-6 11a22.35 22.35 0 0 1-4 2z"/><path d="M9 12H4s.55-3.03 2-4c1.62-1.08 5 0 5 0"/><path d="M12 15v5s3.03-.55 4-2c1.08-1.62 0-5 0-5"/></symbol>
  <symbol id="i-circle-help" viewBox="0 0 24 24"><circle cx="12" cy="12" r="10"/><path d="M9.09 9a3 3 0 0 1 5.83 1c0 2-3 3-3 3"/><path d="M12 17h.01"/></symbol>
  <symbol id="i-wifi-off" viewBox="0 0 24 24"><path d="M12 20h.01"/><path d="M8.5 16.43a5 5 0 0 1 7 0"/><path d="M2 8.82a15 15 0 0 1 4.17-2.65"/><path d="M10.66 5c4.01-.36 8.14.9 11.34 3.76"/><path d="M16.85 11.25a10 10 0 0 1 2.22 1.68"/><path d="M5 13a10 10 0 0 1 5.24-2.76"/><path d="m2 2 20 20"/></symbol>
  <symbol id="i-arrow-right" viewBox="0 0 24 24"><path d="M5 12h14"/><path d="m12 5 7 7-7 7"/></symbol>
  <symbol id="i-minus" viewBox="0 0 24 24"><path d="M5 12h14"/></symbol>
  <symbol id="i-monitor" viewBox="0 0 24 24"><rect width="20" height="14" x="2" y="3" rx="2"/><line x1="8" x2="16" y1="21" y2="21"/><line x1="12" x2="12" y1="17" y2="21"/></symbol>
</svg>`;

  function icon(name, cls) {
    return `<svg class="ico${cls ? " " + cls : ""}" aria-hidden="true" focusable="false"><use href="#i-${name}"></use></svg>`;
  }

  function injectIcons() {
    if (!document.getElementById("kh-icon-sprite")) {
      const holder = document.createElement("div");
      holder.id = "kh-icon-sprite";
      holder.innerHTML = ICONS;
      document.body.prepend(holder.firstElementChild);
    }
  }

  /* ------------------------------------------------------------------ */
  /* Illustrations fictives générées localement (SVG, aucune image réelle) */
  /* ------------------------------------------------------------------ */

  const THEMES = {
    aube: { bg: ["#10261f", "#54402a"], glow: "#ffc66d", far: "#234f3c", mid: "#183d2e", near: "#0c221b", accent: "#9be66e", motif: "forest" },
    derive: { bg: ["#110f2b", "#3d1752"], glow: "#ff69c9", far: "#2b2470", mid: "#1c2a62", near: "#0b1035", accent: "#54e3ff", motif: "city" },
    jardins: { bg: ["#0b272a", "#1f5350"], glow: "#c8ffe4", far: "#28645b", mid: "#1b4e49", near: "#0b2b2a", accent: "#9be66e", motif: "garden" },
    forge: { bg: ["#28120f", "#522418"], glow: "#ffb057", far: "#4b2218", mid: "#341711", near: "#1b0c0a", accent: "#ff7a4d", motif: "forge" },
    sel: { bg: ["#0f2330", "#416572"], glow: "#ffe0ad", far: "#365a68", mid: "#244756", near: "#102a39", accent: "#9be66e", motif: "peaks" },
    miroir: { bg: ["#0b1428", "#1e3361"], glow: "#a8ccff", far: "#243f78", mid: "#172b57", near: "#0a132b", accent: "#8fb7ff", motif: "station" },
    abysses: { bg: ["#061a24", "#0b4254"], glow: "#5ff0dc", far: "#0e4a5a", mid: "#0a3546", near: "#041a25", accent: "#64f1d0", motif: "abyss" },
    papier: { bg: ["#251f18", "#644c33"], glow: "#ffe2a8", far: "#5c452e", mid: "#3e2f21", near: "#1c1611", accent: "#ffd23f", motif: "paper" },
    sentiers: { bg: ["#1b1f13", "#615529"], glow: "#ffe27e", far: "#4b4f25", mid: "#343a1e", near: "#151a0e", accent: "#d7e37a", motif: "trails" },
    cuivre: { bg: ["#1d1510", "#643722"], glow: "#ffb46b", far: "#5b3321", mid: "#3f2418", near: "#1c110c", accent: "#e8a15c", motif: "fort" }
  };

  function artUrl(id, shape) {
    const t = THEMES[id] || THEMES.aube;
    const W = 800;
    const H = shape === "wide" ? 450 : 500;
    const hz = H * 0.64;
    const h = H;
    let motif = "";

    if (t.motif === "forest") {
      motif += `<path d="M0 ${hz + 12} Q 190 ${hz - 62} 390 ${hz - 6} T 800 ${hz - 26} V ${h} H0Z" fill="${t.far}"/>`;
      let pines = "";
      for (let i = 0; i < 10; i++) {
        const x = 20 + i * 82 + ((i * 37) % 23);
        const ph = 52 + ((i * 29) % 34);
        const base = hz + 48 + ((i * 17) % 18);
        pines += `<polygon points="${x},${base} ${x + 21},${base - ph} ${x + 42},${base}" fill="${t.mid}"/>`;
      }
      motif += pines;
      motif += `<path d="M0 ${hz + 74} Q 180 ${hz + 34} 360 ${hz + 68} T 800 ${hz + 44} V ${h} H0Z" fill="${t.mid}"/>`;
      for (let i = 0; i < 8; i++) {
        const x = 18 + i * 104 + ((i * 41) % 28);
        const ph = 74 + ((i * 31) % 38);
        const base = hz + 108 + ((i * 13) % 22);
        motif += `<polygon points="${x},${base} ${x + 28},${base - ph} ${x + 56},${base}" fill="${t.near}"/>`;
      }
      motif += `<path d="M0 ${hz + 132} Q 240 ${hz + 100} 500 ${hz + 126} T 800 ${hz + 110} V ${h} H0Z" fill="${t.near}"/>`;
      for (let i = 0; i < 9; i++) {
        motif += `<circle cx="${90 + ((i * 97) % 640)}" cy="${hz - 20 + ((i * 23) % 125)}" r="${1.7 + (i % 3)}" fill="${t.accent}" opacity=".65"/>`;
      }
    } else if (t.motif === "city") {
      let bld = "";
      for (let i = 0; i < 13; i++) {
        const bw = 44 + ((i * 13) % 26);
        const bh = 72 + ((i * 47) % 128);
        const x = i * 64 - 6;
        const y = hz + 36 - bh;
        const col = i % 3 === 0 ? t.far : i % 3 === 1 ? t.mid : t.near;
        bld += `<rect x="${x}" y="${y}" width="${bw}" height="${bh + 80}" fill="${col}"/>`;
        for (let wy = y + 12; wy < hz + 24; wy += 17) {
          for (let wx = x + 8; wx < x + bw - 7; wx += 13) {
            if ((wx + wy + i) % 3 === 0) bld += `<rect x="${wx}" y="${wy}" width="5" height="7" fill="${i % 2 ? t.accent : t.glow}" opacity=".62"/>`;
          }
        }
      }
      motif += bld;
      motif += `<path d="M0 ${hz + 75} L 800 ${hz + 45} V ${h} H0Z" fill="${t.near}"/>`;
      for (let i = 0; i < 4; i++) {
        motif += `<path d="M ${120 + i * 150} ${h} L ${300 + i * 145} ${hz + 68}" stroke="${t.accent}" stroke-width="${5 - i}" opacity="${0.5 - i * 0.08}"/>`;
      }
    } else if (t.motif === "garden") {
      motif += `<path d="M0 ${hz + 38} Q 200 ${hz - 25} 400 ${hz + 20} T 800 ${hz - 4} V ${h} H0Z" fill="${t.far}"/>`;
      for (let i = 0; i < 4; i++) {
        const x = 110 + i * 190;
        motif += `<path d="M ${x} ${hz + 40} C ${x} ${hz - 120}, ${x + 165} ${hz - 120}, ${x + 165} ${hz + 40} Z" fill="${t.mid}" opacity=".92"/>`;
        motif += `<path d="M ${x + 12} ${hz + 32} C ${x + 24} ${hz - 74}, ${x + 142} ${hz - 74}, ${x + 154} ${hz + 32}" fill="none" stroke="${t.accent}" stroke-width="3" opacity=".32"/>`;
        motif += `<line x1="${x + 82}" y1="${hz + 40}" x2="${x + 82}" y2="${hz - 56}" stroke="${t.far}" stroke-width="3"/>`;
      }
      motif += `<path d="M0 ${hz + 92} Q 250 ${hz + 42} 500 ${hz + 86} T 800 ${hz + 66} V ${h} H0Z" fill="${t.mid}"/>`;
      for (let i = 0; i < 7; i++) {
        const x = 60 + i * 118;
        const y = hz + 110 + ((i * 21) % 28);
        motif += `<path d="M ${x} ${y} q -30 -52 -4 -82 q 26 34 4 82 Z" fill="${t.near}"/><path d="M ${x} ${y} q 30 -42 52 -58 q -2 38 -52 58 Z" fill="${t.near}"/>`;
      }
      motif += `<path d="M0 ${hz + 140} Q 260 ${hz + 110} 520 ${hz + 142} T 800 ${hz + 124} V ${h} H0Z" fill="${t.near}"/>`;
    } else if (t.motif === "forge") {
      motif += `<path d="M0 ${hz + 10} L 180 ${hz - 38} L 310 ${hz - 8} L 500 ${hz - 68} L 650 ${hz - 24} L 800 ${hz - 48} V ${h} H0Z" fill="${t.far}"/>`;
      motif += `<path d="M0 ${hz + 76} L 230 ${hz + 28} L 420 ${hz + 66} L 610 ${hz + 20} L 800 ${hz + 58} V ${h} H0Z" fill="${t.mid}"/>`;
      motif += `<polygon points="300,${hz + 80} 500,${hz + 80} 552,${hz + 124} 250,${hz + 124}" fill="${t.near}"/>`;
      motif += `<path d="M332 ${hz + 80} L 470 ${hz + 80} L 504 ${hz + 106} L 300 ${hz + 106} Z" fill="${t.glow}" opacity=".55"/>`;
      motif += `<path d="M330 ${hz + 124} L 300 ${h} M 500 ${hz + 124} L 560 ${h}" stroke="${t.near}" stroke-width="26"/>`;
      motif += `<path d="M250 ${hz + 132} Q 400 ${hz + 112} 550 ${hz + 132} T 800 ${hz + 120} V ${h} H0Z" fill="${t.near}"/>`;
      for (let i = 0; i < 4; i++) {
        motif += `<path d="M ${120 + i * 170} ${h} L ${240 + i * 160} ${hz + 126}" stroke="${t.glow}" stroke-width="6" opacity="${0.42 - i * 0.07}"/>`;
      }
      for (let i = 0; i < 15; i++) {
        motif += `<circle cx="${260 + ((i * 67) % 330)}" cy="${hz - 20 + ((i * 31) % 118)}" r="${1.5 + (i % 3)}" fill="${t.glow}" opacity=".75"/>`;
      }
    } else if (t.motif === "peaks") {
      motif += `<polygon points="-40,${h} 150,${hz - 86} 360,${h}" fill="${t.far}"/>`;
      motif += `<polygon points="190,${h} 430,${hz - 132} 690,${h}" fill="${t.mid}"/>`;
      motif += `<polygon points="500,${h} 690,${hz - 76} 860,${h}" fill="${t.far}"/>`;
      motif += `<polygon points="352,${hz - 66} 430,${hz - 132} 506,${hz - 66} 458,${hz - 52} 432,${hz - 78} 400,${hz - 48}" fill="${t.glow}" opacity=".88"/>`;
      motif += `<polygon points="86,${hz - 38} 150,${hz - 86} 218,${hz - 38} 180,${hz - 28} 152,${hz - 50} 122,${hz - 26}" fill="${t.glow}" opacity=".62"/>`;
      motif += `<path d="M0 ${hz + 66} Q 220 ${hz + 42} 440 ${hz + 62} T 800 ${hz + 54} V ${h} H0Z" fill="${t.near}"/>`;
      motif += `<path d="M0 ${hz + 92} Q 230 ${hz + 80} 480 ${hz + 94} T 800 ${hz + 86}" fill="none" stroke="${t.glow}" stroke-width="3" opacity=".25"/>`;
      motif += `<path d="M110 ${hz + 128} Q 280 ${hz + 118} 430 ${hz + 132} T 760 ${hz + 124}" fill="none" stroke="${t.glow}" stroke-width="2" opacity=".16"/>`;
    } else if (t.motif === "station") {
      motif += `<circle cx="582" cy="${h * 0.31}" r="78" fill="${t.far}"/>`;
      motif += `<circle cx="562" cy="${h * 0.28}" r="76" fill="${t.bg[0]}" opacity=".72"/>`;
      motif += `<ellipse cx="582" cy="${h * 0.31}" rx="128" ry="26" fill="none" stroke="${t.accent}" stroke-width="5" opacity=".5" transform="rotate(-18 582 ${h * 0.31})"/>`;
      for (let i = 0; i < 26; i++) {
        motif += `<circle cx="${40 + ((i * 113) % 730)}" cy="${20 + ((i * 59) % 175)}" r="${i % 4 === 0 ? 2.1 : 1.2}" fill="#fff" opacity="${0.28 + (i % 3) * 0.16}"/>`;
      }
      motif += `<rect x="78" y="${hz - 24}" width="150" height="56" rx="12" fill="${t.mid}"/>`;
      motif += `<rect x="104" y="${hz - 46}" width="98" height="26" rx="8" fill="${t.far}"/>`;
      motif += `<rect x="112" y="${hz - 34}" width="42" height="15" rx="4" fill="${t.accent}" opacity=".55"/><rect x="160" y="${hz - 34}" width="32" height="15" rx="4" fill="${t.glow}" opacity=".35"/>`;
      motif += `<line x1="228" y1="${hz + 4}" x2="420" y2="${hz + 4}" stroke="${t.far}" stroke-width="8"/>`;
      motif += `<rect x="420" y="${hz - 52}" width="36" height="112" rx="10" fill="${t.far}"/><circle cx="438" cy="${hz + 4}" r="9" fill="${t.accent}" opacity=".8"/>`;
      motif += `<path d="M0 ${hz + 110} Q 280 ${hz + 82} 530 ${hz + 106} T 800 ${hz + 94} V ${h} H0Z" fill="${t.near}"/>`;
      motif += `<path d="M0 ${hz + 134} Q 280 ${hz + 112} 530 ${hz + 134} T 800 ${hz + 124}" fill="none" stroke="${t.accent}" stroke-width="2" opacity=".25"/>`;
    } else if (t.motif === "abyss") {
      motif += `<path d="M0 ${hz - 8} Q 180 ${hz - 64} 360 ${hz - 14} T 800 ${hz - 38} V ${h} H0Z" fill="${t.far}" opacity=".75"/>`;
      motif += `<path d="M0 ${hz + 40} Q 220 ${hz - 10} 440 ${hz + 44} T 800 ${hz + 18} V ${h} H0Z" fill="${t.mid}" opacity=".9"/>`;
      motif += `<path d="M0 ${hz + 86} Q 250 ${hz + 34} 500 ${hz + 92} T 800 ${hz + 66} V ${h} H0Z" fill="${t.near}"/>`;
      for (let i = 0; i < 5; i++) {
        const x = 120 + i * 136;
        const y = hz - 44 + ((i * 37) % 110);
        motif += `<circle cx="${x}" cy="${y}" r="${13 + (i % 3) * 4}" fill="${t.glow}" opacity=".5"/><circle cx="${x}" cy="${y}" r="${5 + (i % 2) * 2}" fill="${t.glow}" opacity=".85"/>`;
        motif += `<path d="M ${x - 9} ${y + 16} q -8 22 2 40 M ${x + 9} ${y + 16} q 8 26 -2 48 M ${x} ${y + 18} q 2 26 0 54" fill="none" stroke="${t.glow}" stroke-width="3.5" opacity=".5" stroke-linecap="round"/>`;
      }
      for (let i = 0; i < 11; i++) {
        motif += `<circle cx="${60 + ((i * 91) % 690)}" cy="${hz + 60 + ((i * 27) % 120)}" r="${2 + (i % 3)}" fill="${t.accent}" opacity=".38"/>`;
      }
    } else if (t.motif === "paper") {
      motif += `<polygon points="0,${h} 0,${hz + 34} 190,${hz - 30} 350,${hz + 58} 500,${hz - 12} 660,${hz + 54} 800,${hz + 10} 800,${h}" fill="${t.far}"/>`;
      motif += `<polygon points="0,${h} 0,${hz + 92} 240,${hz + 42} 420,${hz + 104} 600,${hz + 38} 800,${hz + 84} 800,${h}" fill="${t.mid}"/>`;
      motif += `<polygon points="500,${hz - 40} 612,${hz - 108} 584,${hz - 28} 500,${hz - 40}" fill="${t.glow}" opacity=".82"/>`;
      motif += `<polygon points="500,${hz - 40} 584,${hz - 28} 560,${hz - 58}" fill="${t.bg[1]}" opacity=".4"/>`;
      motif += `<path d="M 120 ${hz - 46} L 210 ${hz - 70} L 186 ${hz - 38} L 120 ${hz - 46} Z" fill="${t.glow}" opacity=".6"/>`;
      motif += `<path d="M 126 ${hz - 46} L 186 ${hz - 38}" stroke="${t.bg[1]}" stroke-width="2" opacity=".5"/>`;
      motif += `<path d="M0 ${hz + 132} Q 240 ${hz + 102} 500 ${hz + 136} T 800 ${hz + 122} V ${h} H0Z" fill="${t.near}"/>`;
      for (let i = 0; i < 5; i++) {
        motif += `<rect x="${70 + i * 145}" y="${hz + 140 + (i % 2) * 18}" width="82" height="6" rx="3" fill="${t.glow}" opacity=".15" transform="rotate(${i % 2 ? 2 : -2} ${70 + i * 145} ${hz + 140})"/>`;
      }
    } else if (t.motif === "trails") {
      motif += `<path d="M0 ${hz + 14} Q 190 ${hz - 58} 380 ${hz + 4} T 800 ${hz - 18} V ${h} H0Z" fill="${t.far}"/>`;
      motif += `<path d="M0 ${hz + 62} Q 220 ${hz + 6} 430 ${hz + 68} T 800 ${hz + 42} V ${h} H0Z" fill="${t.mid}"/>`;
      motif += `<path d="M0 ${hz + 118} Q 260 ${hz + 72} 520 ${hz + 122} T 800 ${hz + 102} V ${h} H0Z" fill="${t.near}"/>`;
      motif += `<path d="M 366 ${h} C 330 ${h - 66}, 480 ${h - 86}, 420 ${h - 134} S 390 ${hz + 40}, 442 ${hz + 4}" fill="none" stroke="${t.glow}" stroke-width="26" opacity=".25" stroke-linecap="round"/>`;
      motif += `<path d="M 366 ${h} C 330 ${h - 66}, 480 ${h - 86}, 420 ${h - 134} S 390 ${hz + 40}, 442 ${hz + 4}" fill="none" stroke="${t.accent}" stroke-width="7" opacity=".7" stroke-linecap="round" stroke-dasharray="1 15"/>`;
      for (let i = 0; i < 8; i++) {
        const x = 60 + i * 96 + ((i * 31) % 28);
        const y = hz + 76 + ((i * 19) % 28);
        motif += `<path d="M ${x} ${y} l -13 -25 l 26 0 Z" fill="${t.near}"/><rect x="${x - 2}" y="${y}" width="4" height="12" fill="${t.near}"/>`;
      }
    } else {
      motif += `<path d="M0 ${hz + 28} Q 200 ${hz - 30} 420 ${hz + 22} T 800 ${hz - 2} V ${h} H0Z" fill="${t.far}"/>`;
      motif += `<rect x="250" y="${hz - 42}" width="300" height="88" fill="${t.mid}"/>`;
      for (let i = 0; i < 6; i++) motif += `<rect x="${250 + i * 54}" y="${hz - 60}" width="30" height="20" fill="${t.mid}"/>`;
      motif += `<rect x="360" y="${hz - 112}" width="80" height="72" fill="${t.mid}"/><rect x="352" y="${hz - 126}" width="20" height="18" fill="${t.mid}"/><rect x="386" y="${hz - 126}" width="20" height="18" fill="${t.mid}"/><rect x="420" y="${hz - 126}" width="20" height="18" fill="${t.mid}"/>`;
      motif += `<rect x="390" y="${hz - 48}" width="20" height="34" rx="10" fill="${t.near}"/>`;
      motif += `<rect x="282" y="${hz - 16}" width="22" height="34" fill="${t.glow}" opacity=".42"/><rect x="496" y="${hz - 16}" width="22" height="34" fill="${t.glow}" opacity=".42"/>`;
      motif += `<circle cx="400" cy="${hz - 92}" r="10" fill="${t.glow}" opacity=".8"/>`;
      motif += `<path d="M0 ${hz + 90} Q 240 ${hz + 56} 500 ${hz + 96} T 800 ${hz + 76} V ${h} H0Z" fill="${t.near}"/>`;
      for (let i = 0; i < 4; i++) {
        motif += `<path d="M ${110 + i * 180} ${h} L ${250 + i * 150} ${hz + 96}" stroke="${t.accent}" stroke-width="5" opacity="${0.34 - i * 0.06}"/>`;
      }
    }

    motif += `<rect x="0" y="${h - 96}" width="800" height="96" fill="url(#fade)"/>`;
    motif += `<rect x="9" y="9" width="782" height="${h - 18}" rx="20" fill="none" stroke="#fff" stroke-opacity=".055"/>`;

    const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ${W} ${h}" role="img">
<defs>
<linearGradient id="sky-${id}" x1="0" y1="0" x2="0.25" y2="1"><stop offset="0" stop-color="${t.bg[0]}"/><stop offset="1" stop-color="${t.bg[1]}"/></linearGradient>
<radialGradient id="glow-${id}" cx="50%" cy="50%" r="50%"><stop offset="0" stop-color="${t.glow}" stop-opacity=".88"/><stop offset=".5" stop-color="${t.glow}" stop-opacity=".26"/><stop offset="1" stop-color="${t.glow}" stop-opacity="0"/></radialGradient>
<linearGradient id="fade" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#000" stop-opacity="0"/><stop offset="1" stop-color="#000" stop-opacity=".38"/></linearGradient>
</defs>
<rect width="${W}" height="${h}" fill="url(#sky-${id})"/>
<circle cx="${W * 0.71}" cy="${h * 0.27}" r="${h * 0.34}" fill="url(#glow-${id})"/>
<circle cx="${W * 0.71}" cy="${h * 0.27}" r="${h * 0.08}" fill="${t.glow}" opacity=".92"/>
${motif}
</svg>`;
    return "data:image/svg+xml;charset=utf-8," + encodeURIComponent(svg);
  }

  /* ------------------------------------------------------------------ */
  /* Utilitaires                                                         */
  /* ------------------------------------------------------------------ */

  function $(sel, root) {
    return (root || document).querySelector(sel);
  }

  function $all(sel, root) {
    return Array.from((root || document).querySelectorAll(sel));
  }

  function escapeHtml(value) {
    return String(value == null ? "" : value)
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;")
      .replace(/'/g, "&#39;");
  }

  function normalizeText(value) {
    return String(value || "")
      .normalize("NFD")
      .replace(/[\u0300-\u036f]/g, "")
      .toLowerCase()
      .trim();
  }

  function formatUsd(value) {
    const n = Number(value);
    if (!isFinite(n)) return "—";
    return n.toLocaleString("fr-FR", { minimumFractionDigits: 2, maximumFractionDigits: 2 }) + " $US";
  }

  function formatDiscount(percent) {
    return "\u2212" + Math.round(percent) + " %";
  }

  function round2(value) {
    return Math.round(Number(value) * 100) / 100;
  }

  function plural(count, singular, pluralForm) {
    return count + " " + (count > 1 ? (pluralForm || singular + "s") : singular);
  }

  const toastState = { timer: null };

  function showToast(message, iconName) {
    let toast = $("#kh-toast");
    if (!toast) {
      toast = document.createElement("div");
      toast.id = "kh-toast";
      toast.className = "toast";
      toast.setAttribute("role", "status");
      toast.setAttribute("aria-live", "polite");
      document.body.appendChild(toast);
    }
    toast.innerHTML = icon(iconName || "info") + "<span>" + escapeHtml(message) + "</span>";
    toast.classList.add("is-visible");
    window.clearTimeout(toastState.timer);
    toastState.timer = window.setTimeout(function () {
      toast.classList.remove("is-visible");
    }, 3200);
  }

  function detectDemoState() {
    try {
      const params = new URLSearchParams(window.location.search);
      return (params.get("etat") || "").trim().toLowerCase();
    } catch (_e) {
      return "";
    }
  }

  function reloadClean() {
    window.location.href = window.location.pathname;
  }

  function bindSharedControls() {
    document.addEventListener("click", function (event) {
      const demo = event.target.closest("[data-demo]");
      if (!demo) return;
      const label = demo.getAttribute("data-demo") || "cette action";
      showToast("Maquette : « " + label + " » reste inchangé(e) dans cette phase.");
    });
  }

  /* ------------------------------------------------------------------ */
  /* Données fictives — Bibliothèque                                     */
  /* ------------------------------------------------------------------ */

  const PLATFORMS = {
    steam: { label: "Steam", color: "#66c0f4" },
    epic: { label: "Epic Games", color: "#c3c7d4" },
    gog: { label: "GOG", color: "#c07ff2" },
    ubisoft: { label: "Ubisoft Connect", color: "#6cb6ff" },
    itch: { label: "itch.io", color: "#fa6b6b" },
    ea: { label: "EA", color: "#ff9166" },
    xbox: { label: "Xbox / Microsoft", color: "#7ed957" }
  };

  const GAME_STATES = {
    ready: { label: "Prêt", icon: "check-circle", cls: "state-ready" },
    "not-configured": { label: "Non configuré", icon: "alert-triangle", cls: "state-warn" },
    "not-installed": { label: "Non installé", icon: "alert-triangle", cls: "state-warn" },
    unsupported: { label: "Non pris en charge", icon: "circle-alert", cls: "state-danger" }
  };

  const GAMES = [
    {
      id: "aube", title: "Aube Sauvage", platform: "steam", state: "ready", configured: true, mods: 12,
      profile: "Survie", favorite: true, canLaunch: true, canInstall: false, canOpenInLauncher: true,
      canOpenFolder: true, launchReason: ""
    },
    {
      id: "derive", title: "Dérive Néon", platform: "steam", state: "ready", configured: true, mods: 4,
      profile: "Arcade", favorite: false, canLaunch: true, canInstall: false, canOpenInLauncher: true,
      canOpenFolder: true, launchReason: ""
    },
    {
      id: "jardins", title: "Les Jardins de Verre", platform: "epic", state: "not-configured", configured: false, mods: 0,
      profile: "", favorite: false, canLaunch: false, canInstall: false, canOpenInLauncher: false,
      canOpenFolder: true, launchReason: "Lancement indisponible : ce jeu détecté n’est pas configuré dans KiwiHub."
    },
    {
      id: "forge", title: "La Forge des Cendres", platform: "gog", state: "ready", configured: true, mods: 3,
      profile: "Terminé", favorite: false, canLaunch: true, canInstall: false, canOpenInLauncher: false,
      canOpenFolder: true, launchReason: ""
    },
    {
      id: "sel", title: "Royaume de Sel", platform: "ubisoft", state: "ready", configured: true, mods: 0,
      profile: "Standard", favorite: false, canLaunch: true, canInstall: false, canOpenInLauncher: true,
      canOpenFolder: true, launchReason: ""
    },
    {
      id: "miroir", title: "Station Miroir", platform: "steam", state: "not-installed", configured: true, mods: 0,
      profile: "", favorite: true, canLaunch: false, canInstall: true, canOpenInLauncher: true,
      canOpenFolder: false, launchReason: "Lancement indisponible : le jeu n’est pas installé."
    },
    {
      id: "abysses", title: "Lueur des Abysses", platform: "epic", state: "not-configured", configured: false, mods: 0,
      profile: "", favorite: false, canLaunch: false, canInstall: false, canOpenInLauncher: false,
      canOpenFolder: true, launchReason: "Lancement indisponible : ce jeu détecté n’est pas configuré dans KiwiHub."
    },
    {
      id: "papier", title: "Chroniques de Papier", platform: "itch", state: "ready", configured: true, mods: 0,
      profile: "Lecture", favorite: false, canLaunch: true, canInstall: false, canOpenInLauncher: false,
      canOpenFolder: true, launchReason: ""
    },
    {
      id: "sentiers", title: "Les Sentiers Oubliés", platform: "ea", state: "unsupported", configured: false, mods: 0,
      profile: "", favorite: false, canLaunch: false, canInstall: false, canOpenInLauncher: false,
      canOpenFolder: true, launchReason: "Lancement indisponible : exécutable introuvable dans l’installation détectée."
    },
    {
      id: "cuivre", title: "Bastion de Cuivre", platform: "xbox", state: "ready", configured: true, mods: 2,
      profile: "Standard", favorite: false, canLaunch: true, canInstall: false, canOpenInLauncher: false,
      canOpenFolder: true, launchReason: ""
    }
  ];

  function findGame(id) {
    return GAMES.find(function (g) { return g.id === id; }) || null;
  }

  /* ------------------------------------------------------------------ */
  /* Bibliothèque — rendu et interactions                                */
  /* ------------------------------------------------------------------ */

  function initLibrary() {
    const view = $("#library-view");
    if (!view) return;

    const forcedState = detectDemoState();
    const contentNodes = ["#selected-panel", "#library-toolbar", "#library-grid", "#library-footnote"].map(function (sel) { return $(sel); });
    const stateHost = $("#library-state");

    if (forcedState === "chargement" || forcedState === "erreur" || forcedState === "vide") {
      contentNodes.forEach(function (node) { if (node) node.hidden = true; });
      stateHost.hidden = false;
      if (forcedState === "chargement") {
        stateHost.innerHTML =
          '<div class="state-panel loading-state" role="status" aria-live="polite">' +
          '<div class="spinner" aria-hidden="true"></div>' +
          '<h2 class="state-title">Lecture de la bibliothèque…</h2>' +
          '<p class="state-text">Détection en lecture seule des jeux installés sur ce PC. Aucune sauvegarde ni configuration n’est modifiée.</p>' +
          "</div>";
      } else if (forcedState === "erreur") {
        stateHost.innerHTML =
          '<div class="state-panel" role="alert">' +
          '<div class="state-art"><img src="./assets/char-question.png" alt=""></div>' +
          '<h2 class="state-title">Bibliothèque indisponible</h2>' +
          '<p class="state-text">La détection locale n’a pas répondu. Vos jeux, profils et sauvegardes ne sont pas modifiés.</p>' +
          '<div class="state-actions"><button class="btn btn-primary" type="button" id="library-retry">' + icon("refresh") + "Réessayer</button></div>" +
          "</div>";
        const retry = $("#library-retry");
        if (retry) retry.addEventListener("click", reloadClean);
      } else {
        stateHost.innerHTML =
          '<div class="state-panel">' +
          '<div class="state-art"><img src="./assets/char-salut.png" alt=""></div>' +
          '<h2 class="state-title">Aucun jeu détecté</h2>' +
          '<p class="state-text">Aucun jeu n’a été trouvé sur vos lanceurs pour le moment. Lancez une détection depuis KiwiHub, puis revenez ici.</p>' +
          '<div class="state-actions"><button class="btn btn-primary" type="button" id="library-refresh-empty">' + icon("refresh") + "Actualiser</button></div>" +
          "</div>";
        const refresh = $("#library-refresh-empty");
        if (refresh) {
          refresh.addEventListener("click", function () {
            showToast("Maquette : nouvelle lecture simulée de la bibliothèque.");
            reloadClean();
          });
        }
      }
      return;
    }

    const state = {
      selectedId: "aube",
      query: "",
      platform: "",
      sort: "name"
    };

    const grid = $("#library-grid");
    const gridEmpty = $("#library-grid-empty");
    const searchInput = $("#library-search");
    const sortSelect = $("#library-sort");
    const refreshBtn = $("#library-refresh");
    const pillsHost = $("#library-pills");
    const countHost = $("#library-count");
    const panel = $("#selected-panel");

    /* Pills de plateformes */
    function renderPills() {
      const counts = {};
      GAMES.forEach(function (g) { counts[g.platform] = (counts[g.platform] || 0) + 1; });
      let html = '<button class="filter-pill" type="button" data-platform="" aria-pressed="' +
        (state.platform === "" ? "true" : "false") + '">Tous <span class="pill-count">' + GAMES.length + "</span></button>";
      Object.keys(PLATFORMS).forEach(function (key) {
        if (!counts[key]) return;
        html += '<button class="filter-pill" type="button" data-platform="' + key + '" aria-pressed="' +
          (state.platform === key ? "true" : "false") + '">' + escapeHtml(PLATFORMS[key].label) +
          ' <span class="pill-count">' + counts[key] + "</span></button>";
      });
      pillsHost.innerHTML = html;
    }

    function filteredGames() {
      const q = normalizeText(state.query);
      const result = GAMES.filter(function (g) {
        if (state.platform && g.platform !== state.platform) return false;
        if (q && !normalizeText(g.title).includes(q)) return false;
        return true;
      });
      const platformOrder = Object.keys(PLATFORMS);
      const stateOrder = ["ready", "not-installed", "not-configured", "unsupported"];
      result.sort(function (a, b) {
        if (state.sort === "platform") {
          const cmp = platformOrder.indexOf(a.platform) - platformOrder.indexOf(b.platform);
          if (cmp !== 0) return cmp;
          return a.title.localeCompare(b.title, "fr");
        }
        if (state.sort === "state") {
          const cmp = stateOrder.indexOf(a.state) - stateOrder.indexOf(b.state);
          if (cmp !== 0) return cmp;
          return a.title.localeCompare(b.title, "fr");
        }
        if (state.sort === "mods") {
          if (b.mods !== a.mods) return b.mods - a.mods;
          return a.title.localeCompare(b.title, "fr");
        }
        return a.title.localeCompare(b.title, "fr");
      });
      return result;
    }

    function cardHtml(game) {
      const platform = PLATFORMS[game.platform];
      const st = GAME_STATES[game.state];
      const selected = game.id === state.selectedId;
      return (
        '<button class="game-card' + (selected ? " is-selected" : "") + '" type="button" data-game-id="' + game.id +
        '" aria-pressed="' + (selected ? "true" : "false") + '" aria-label="Sélectionner ' + escapeHtml(game.title) + " — " + escapeHtml(platform.label) + " — " + escapeHtml(st.label) + '">' +
        '<span class="game-card-media">' +
        '<img src="' + artUrl(game.id, "card") + '" alt="" draggable="false">' +
        (selected ? '<span class="selected-flag">' + icon("check") + "Sélectionné</span>" : "") +
        (game.favorite ? '<span class="fav-flag" title="Favori">' + icon("star", "ico-fill") + "</span>" : "") +
        "</span>" +
        '<span class="game-card-body">' +
        '<span class="game-card-title" title="' + escapeHtml(game.title) + '">' + escapeHtml(game.title) + "</span>" +
        '<span class="game-card-meta">' +
        '<span class="platform-tag"><span class="platform-dot" style="background:' + platform.color + '"></span>' + escapeHtml(platform.label) + "</span>" +
        '<span class="state-tag ' + st.cls + '">' + icon(st.icon) + escapeHtml(st.label) + "</span>" +
        "</span></span></button>"
      );
    }

    function renderGrid() {
      const list = filteredGames();
      grid.innerHTML = list.map(cardHtml).join("");
      grid.hidden = list.length === 0;
      gridEmpty.hidden = list.length !== 0;
      countHost.textContent = plural(list.length, "jeu affiché", "jeux affichés");
      if (list.length === 0) {
        gridEmpty.innerHTML =
          '<div class="state-panel is-compact">' +
          '<div class="state-art is-small"><img src="./assets/emote-reflexion.png" alt=""></div>' +
          '<h2 class="state-title">Aucun jeu ne correspond</h2>' +
          '<p class="state-text">Modifiez votre recherche ou choisissez une autre plateforme.</p>' +
          '<div class="state-actions"><button class="btn btn-soft" type="button" data-library-reset>' + icon("refresh") + "Réinitialiser les filtres</button></div>" +
          "</div>";
      }
    }

    function syncSelectionDom() {
      $all(".game-card", grid).forEach(function (card) {
        const id = card.getAttribute("data-game-id");
        const isSel = id === state.selectedId;
        card.classList.toggle("is-selected", isSel);
        card.setAttribute("aria-pressed", isSel ? "true" : "false");
        const media = $(".game-card-media", card);
        const flag = $(".selected-flag", media);
        if (isSel && !flag) {
          media.insertAdjacentHTML("afterbegin", '<span class="selected-flag">' + icon("check") + "Sélectionné</span>");
        } else if (!isSel && flag) {
          flag.remove();
        }
        const game = findGame(id);
        const fav = $(".fav-flag", media);
        if (game && game.favorite && !fav) {
          media.insertAdjacentHTML("beforeend", '<span class="fav-flag" title="Favori">' + icon("star", "ico-fill") + "</span>");
        } else if (game && !game.favorite && fav) {
          fav.remove();
        }
      });
    }

    function selectedPanelHtml(game) {
      const platform = PLATFORMS[game.platform];
      const st = GAME_STATES[game.state];
      const metaParts = [];
      if (game.profile) metaParts.push("Profil actif : <strong>" + escapeHtml(game.profile) + "</strong>");
      if (game.mods > 0) metaParts.push("<strong>" + game.mods + "</strong> mod" + (game.mods > 1 ? "s" : ""));
      if (game.canLaunch) metaParts.push("Lancement via " + escapeHtml(platform.label));

      let html =
        '<div class="selected-media"><img src="' + artUrl(game.id, "card") + '" alt="Illustration de ' + escapeHtml(game.title) + '"></div>' +
        '<div class="selected-info">' +
        '<div class="selected-eyebrow">' + icon("check-circle") + "Jeu sélectionné</div>" +
        '<h2 class="selected-title" id="selected-title">' + escapeHtml(game.title) + "</h2>" +
        '<div class="selected-chips">' +
        '<span class="chip"><span class="platform-dot" style="background:' + platform.color + '"></span>' + escapeHtml(platform.label) + "</span>" +
        '<span class="chip ' + (st.cls === "state-ready" ? "chip-ready" : st.cls === "state-warn" ? "chip-warn" : "chip-danger") + '">' + icon(st.icon) + escapeHtml(st.label) + "</span>" +
        (game.configured ? '<span class="chip chip-kira">' + icon("sparkles") + "Configuré KiwiHub</span>" : "") +
        "</div>" +
        (metaParts.length ? '<div class="selected-meta">' + metaParts.join('<span class="dot-sep"></span>') + "</div>" : "");
      if (!game.canLaunch) {
        html +=
          '<div class="launch-reason' + (game.state === "unsupported" ? " is-danger" : "") + '" id="launch-reason">' +
          icon(game.state === "unsupported" ? "circle-alert" : "alert-triangle") +
          "<span>" + escapeHtml(game.launchReason || "Lancement indisponible pour ce jeu.") + "</span></div>";
      }

      html += '<div class="selected-actions" role="group" aria-label="Actions pour ' + escapeHtml(game.title) + '">';
      html +=
        '<button class="btn btn-primary btn-launch" type="button" data-action="launch"' +
        (game.canLaunch ? "" : ' disabled aria-describedby="launch-reason"') + ">" +
        icon("play") + "Lancer</button>";

      if (game.canInstall) {
        html += '<div class="selected-actions-row"><button class="btn btn-soft" type="button" data-action="install">' +
          icon("download") + "Installer</button></div>";
      } else if (game.canOpenInLauncher) {
        html += '<div class="selected-actions-row"><button class="btn btn-soft" type="button" data-action="launcher">' +
          icon("rocket") + "Ouvrir dans le lanceur</button></div>";
      }

      html += '<div class="selected-actions-row">';
      if (game.canOpenFolder) {
        html += '<button class="btn btn-soft" type="button" data-action="folder" title="Ouvrir le dossier d’installation">' +
          icon("folder-open") + "Dossier</button>";
      }
      html +=
        '<button class="btn btn-soft btn-icon btn-fav" type="button" data-action="favorite" aria-pressed="' + (game.favorite ? "true" : "false") +
        '" aria-label="' + (game.favorite ? "Retirer des favoris" : "Ajouter aux favoris") + '" title="' +
        (game.favorite ? "Retirer des favoris" : "Ajouter aux favoris") + '">' + icon("star", game.favorite ? "ico-fill" : "") + "</button>" +
        '<button class="btn btn-soft" type="button" data-action="price" title="Afficher le prix et les offres">' +
        icon("tag") + "Prix</button>";
      html += "</div></div></div>";
      return html;
    }

    function renderSelected(focusAction) {
      const game = findGame(state.selectedId) || GAMES[0];
      panel.innerHTML = selectedPanelHtml(game);
      if (focusAction) {
        const target = panel.querySelector('[data-action="' + focusAction + '"]');
        if (target && !target.disabled) target.focus();
      }
    }

    function selectGame(id) {
      if (!findGame(id) || state.selectedId === id) return;
      state.selectedId = id;
      syncSelectionDom();
      renderSelected();
    }

    function resetLibraryFilters() {
      state.query = "";
      state.platform = "";
      state.sort = "name";
      searchInput.value = "";
      sortSelect.value = "name";
      renderPills();
      renderGrid();
    }

    /* Événements toolbar */
    searchInput.addEventListener("input", function () {
      state.query = searchInput.value.slice(0, 80);
      renderGrid();
    });
    sortSelect.addEventListener("change", function () {
      state.sort = sortSelect.value;
      renderGrid();
    });
    refreshBtn.addEventListener("click", function () {
      showToast("Maquette : lecture de la bibliothèque simulée, aucune détection réelle relancée.");
    });
    pillsHost.addEventListener("click", function (event) {
      const pill = event.target.closest("[data-platform]");
      if (!pill) return;
      state.platform = pill.getAttribute("data-platform") || "";
      renderPills();
      renderGrid();
    });
    grid.addEventListener("click", function (event) {
      const card = event.target.closest(".game-card");
      if (!card) return;
      selectGame(card.getAttribute("data-game-id"));
    });
    gridEmpty.addEventListener("click", function (event) {
      if (event.target.closest("[data-library-reset]")) resetLibraryFilters();
    });

    panel.addEventListener("click", function (event) {
      const btn = event.target.closest("[data-action]");
      if (!btn || btn.disabled) return;
      const game = findGame(state.selectedId);
      if (!game) return;
      const action = btn.getAttribute("data-action");
      if (action === "launch") {
        showToast("Aperçu de maquette : le lancement réel n’est pas déclenché. Le mécanisme existant serait réutilisé.", "play");
      } else if (action === "favorite") {
        game.favorite = !game.favorite;
        syncSelectionDom();
        renderSelected("favorite");
        showToast(game.favorite ? "Maquette : ajouté aux favoris (démonstration)." : "Maquette : retiré des favoris (démonstration).", "star");
      } else if (action === "install") {
        showToast("Maquette : « Installer » réutiliserait l’action existante. Aucun téléchargement réel.", "download");
      } else if (action === "launcher") {
        showToast("Maquette : « Ouvrir dans le lanceur » réutiliserait l’action existante. Aucune application ouverte.", "rocket");
      } else if (action === "folder") {
        showToast("Maquette : « Dossier » ouvrirait le dossier d’installation existant. Aucun accès réel.", "folder-open");
      } else if (action === "price") {
        showToast("Maquette : le panneau de prix existant s’afficherait ici pour ce jeu.", "tag");
      }
    });

    renderPills();
    renderSelected();
    renderGrid();
    sortSelect.value = state.sort;
  }

  /* ------------------------------------------------------------------ */
  /* Données fictives — Promotions                                       */
  /* ------------------------------------------------------------------ */

  const DEALS = [
    { id: "aube", title: "Aube Sauvage", store: "Steam", price: 23.99, regular: 39.99, discount: 40, rating: 8.2, popularity: 1, recent: 3, inLibrary: true, launchOk: true },
    { id: "jardins", title: "Les Jardins de Verre", store: "Fanatical", price: 8.99, regular: 29.99, discount: 70, rating: 7.9, popularity: 2, recent: 4, inLibrary: false, launchOk: false },
    { id: "derive", title: "Dérive Néon", store: "Humble Bundle", price: 19.99, regular: 49.99, discount: 60, rating: 8.4, popularity: 3, recent: 2, inLibrary: true, launchOk: true },
    { id: "forge", title: "La Forge des Cendres", store: "WinGameStore", price: 9.99, regular: 24.99, discount: 60, rating: 7.6, popularity: 4, recent: 5, inLibrary: false, launchOk: false },
    { id: "sel", title: "Royaume de Sel", store: "GOG", price: 17.49, regular: 34.99, discount: 50, rating: 8.8, popularity: 5, recent: 6, inLibrary: false, launchOk: false },
    { id: "abysses", title: "Lueur des Abysses", store: "GamesPlanet UK", price: 6.49, regular: 19.99, discount: 67, rating: 7.8, popularity: 6, recent: 7, inLibrary: false, launchOk: false },
    { id: "papier", title: "Chroniques de Papier", store: "Fanatical", price: 4.99, regular: 14.99, discount: 67, rating: 7.2, popularity: 7, recent: 8, inLibrary: false, launchOk: false },
    { id: "sentiers", title: "Les Sentiers Oubliés", store: "Green Man Gaming", price: 11.99, regular: 29.99, discount: 60, rating: 8.0, popularity: 8, recent: 9, inLibrary: false, launchOk: false },
    { id: "cuivre", title: "Bastion de Cuivre", store: "Steam", price: 3.49, regular: 9.99, discount: 65, rating: 7.9, popularity: 9, recent: 1, inLibrary: false, launchOk: false },
    { id: "miroir", title: "Station Miroir", store: "GamesPlanet FR", price: 14.99, regular: 29.99, discount: 50, rating: 8.6, popularity: 10, recent: 10, inLibrary: false, launchOk: false }
  ];

  let WATCH = [
    { dealId: "aube", target: 25, added: "02/01/2027", lastCheck: "aujourd’hui, 14:20" },
    { dealId: "forge", target: 8, added: "30/12/2026", lastCheck: "aujourd’hui, 14:20" },
    { dealId: "papier", target: 6, added: "28/12/2026", lastCheck: "aujourd’hui, 14:20" }
  ];

  function findDeal(id) {
    return DEALS.find(function (d) { return d.id === id; }) || null;
  }

  function watchForDeal(id) {
    return WATCH.find(function (w) { return w.dealId === id; }) || null;
  }

  function watchCounts() {
    let below = 0;
    WATCH.forEach(function (w) {
      const deal = findDeal(w.dealId);
      if (deal && deal.price <= w.target) below += 1;
    });
    return { total: WATCH.length, below: below };
  }

  function syncWatchBadges() {
    const counts = watchCounts();
    $all("[data-watch-count]").forEach(function (el) { el.textContent = String(counts.total); });
    $all("[data-watch-count-wrap]").forEach(function (el) { el.hidden = counts.total === 0; });
    $all("[data-watch-nav-badge]").forEach(function (el) {
      el.textContent = String(counts.total);
      el.hidden = counts.total === 0;
    });
    $all("[data-below-count]").forEach(function (el) {
      el.hidden = counts.below === 0;
      const textHost = el.querySelector("[data-below-text]");
      if (textHost) textHost.textContent = counts.below + " sous cible";
    });
  }

  function offersFor(deal) {
    const altPool = ["Steam", "GOG", "Fanatical", "Humble Bundle", "GamesPlanet FR", "WinGameStore"];
    const alts = altPool.filter(function (s) { return s !== deal.store; }).slice(0, 2);
    const rows = [
      { store: deal.store, price: deal.price, regular: deal.regular },
      { store: alts[0], price: Math.min(deal.regular, round2(deal.price * 1.07)), regular: deal.regular },
      { store: alts[1], price: Math.min(deal.regular, round2(deal.price * 1.14)), regular: deal.regular }
    ];
    return rows.map(function (row) {
      row.discount = Math.round((1 - row.price / row.regular) * 100);
      row.url = true;
      return row;
    });
  }

  /* ------------------------------------------------------------------ */
  /* Promotions — rendu et interactions                                  */
  /* ------------------------------------------------------------------ */

  function initPromotions() {
    const view = $("#promo-view");
    if (!view) return;

    const forcedState = detectDemoState();
    const stateHost = $("#promo-state");
    const topline = $("#promo-topline");
    const dealsPanel = $("#panel-deals");
    const watchPanel = $("#panel-watch");

    function hideMainForState() {
      topline.hidden = true;
      dealsPanel.hidden = true;
      watchPanel.hidden = true;
      stateHost.hidden = false;
    }

    if (forcedState === "chargement") {
      hideMainForState();
      stateHost.innerHTML =
        '<div class="state-panel loading-state" role="status" aria-live="polite">' +
        '<div class="spinner" aria-hidden="true"></div>' +
        '<h2 class="state-title">Chargement des promotions…</h2>' +
        '<p class="state-text">Lecture du cache local et des offres fournies par CheapShark, en USD et sans conversion.</p>' +
        "</div>";
      syncWatchBadges();
      return;
    }
    if (forcedState === "erreur") {
      hideMainForState();
      stateHost.innerHTML =
        '<div class="state-panel" role="alert">' +
        '<div class="state-art"><img src="./assets/pose-06.png" alt=""></div>' +
        '<h2 class="state-title">Promotions indisponibles</h2>' +
        '<p class="state-text">Impossible de charger les offres pour le moment. La dernière liste en cache reste inchangée. Aucun achat n’est effectué dans KiwiHub.</p>' +
        '<div class="state-actions"><button class="btn btn-primary" type="button" id="promo-retry">' + icon("refresh") + "Réessayer</button></div>" +
        "</div>";
      const retry = $("#promo-retry");
      if (retry) retry.addEventListener("click", reloadClean);
      syncWatchBadges();
      return;
    }
    if (forcedState === "desactive") {
      hideMainForState();
      stateHost.innerHTML =
        '<div class="state-panel">' +
        '<div class="state-art"><img src="./assets/pose-03.png" alt=""></div>' +
        '<h2 class="state-title">Prix et promotions désactivés</h2>' +
        '<p class="state-text">Activez le suivi des prix dans les réglages pour afficher les offres et la liste de suivi. Aucune requête n’est effectuée tant que l’option est désactivée.</p>' +
        '<div class="state-actions"><button class="btn btn-soft" type="button" data-demo="Ouvrir les réglages">' + icon("settings") + "Ouvrir les réglages</button></div>" +
        "</div>";
      syncWatchBadges();
      return;
    }

    if (forcedState === "suivi-vide") {
      WATCH = [];
    }

    const state = {
      tab: forcedState === "suivi-vide" ? "watch" : "deals",
      query: "",
      storeId: "",
      sort: "popularity",
      maxPrice: "",
      minDiscount: "",
      minRating: "",
      forceEmpty: forcedState === "vide"
    };

    const tabs = {
      deals: $("#tab-deals"),
      watch: $("#tab-watch")
    };
    const panels = {
      deals: dealsPanel,
      watch: watchPanel
    };
    const searchInput = $("#promo-search");
    const storeSelect = $("#promo-store");
    const sortSelect = $("#promo-sort");
    const maxInput = $("#promo-max");
    const minDiscountInput = $("#promo-min-discount");
    const minRatingInput = $("#promo-min-rating");
    const resetBtn = $("#promo-reset");
    const refreshBtn = $("#promo-refresh");
    const grid = $("#deals-grid");
    const emptyHost = $("#deals-empty");
    const countHost = $("#deals-count");
    const pagination = $("#deals-pagination");
    const gridWrap = $("#deals-grid-wrap");

    /* Remplit les boutiques */
    (function fillStores() {
      const stores = Array.from(new Set(DEALS.map(function (d) { return d.store; }))).sort(function (a, b) {
        return a.localeCompare(b, "fr");
      });
      stores.forEach(function (name) {
        const opt = document.createElement("option");
        opt.value = name;
        opt.textContent = name;
        storeSelect.appendChild(opt);
      });
    })();

    function filtersActive() {
      return !!(state.query || state.storeId || state.maxPrice !== "" || state.minDiscount !== "" || state.minRating !== "");
    }

    function currentDeals() {
      let list = DEALS.slice();
      if (state.forceEmpty) return [];
      const q = normalizeText(state.query);
      if (q) list = list.filter(function (d) { return normalizeText(d.title).includes(q) || normalizeText(d.store).includes(q); });
      if (state.storeId) list = list.filter(function (d) { return d.store === state.storeId; });
      const max = parseFloat(state.maxPrice);
      if (isFinite(max)) list = list.filter(function (d) { return d.price <= max; });
      const minDisc = parseFloat(state.minDiscount);
      if (isFinite(minDisc)) list = list.filter(function (d) { return d.discount >= minDisc; });
      const minRating = parseFloat(state.minRating);
      if (isFinite(minRating)) list = list.filter(function (d) { return d.rating >= minRating; });

      if (state.sort === "price") list.sort(function (a, b) { return a.price - b.price; });
      else if (state.sort === "discount") list.sort(function (a, b) { return b.discount - a.discount; });
      else if (state.sort === "recent") list.sort(function (a, b) { return b.recent - a.recent; });
      else list.sort(function (a, b) { return a.popularity - b.popularity; });
      return list;
    }

    function dealCardHtml(deal) {
      const owned = !!deal.inLibrary;
      return (
        '<article class="deal-card' + (owned ? " is-owned" : "") + '" data-deal-id="' + deal.id + '">' +
        '<div class="deal-media">' +
        '<button class="deal-media-open" type="button" data-detail="' + deal.id + '" aria-label="Voir la fiche de ' + escapeHtml(deal.title) + '">' +
        '<img src="' + artUrl(deal.id, "wide") + '" alt="" draggable="false"></button>' +
        '<span class="discount-badge">' + formatDiscount(deal.discount) + "</span>" +
        (owned ? '<span class="owned-chip">' + icon("library") + "Dans votre bibliothèque</span>" : "") +
        "</div>" +
        '<div class="deal-body">' +
        '<button class="deal-title" type="button" data-detail="' + deal.id + '">' + escapeHtml(deal.title) + "</button>" +
        '<div class="deal-meta">' +
        '<span class="store-tag">' + icon("store") + escapeHtml(deal.store) + "</span>" +
        '<span class="rating-tag" title="Note sur 10">' + icon("star", "ico-fill") + deal.rating.toFixed(1) + " <small>/ 10</small></span>" +
        "</div>" +
        '<div class="deal-price-row">' +
        '<span class="price-now">' + formatUsd(deal.price) + "</span>" +
        '<span class="price-old" aria-label="Prix habituel ' + formatUsd(deal.regular) + '">' + formatUsd(deal.regular) + "</span>" +
        "</div>" +
        '<div class="deal-actions">' +
        (owned
          ? '<button class="btn btn-primary btn-grow" type="button" data-launch="' + deal.id + '" aria-label="Lancer ' + escapeHtml(deal.title) + ' depuis la bibliothèque">' + icon("play") + "Lancer</button>" +
            '<button class="btn btn-offer btn-grow" type="button" data-offer="' + deal.id + '" aria-label="Voir l’offre externe pour ' + escapeHtml(deal.title) + '">' + icon("external") + "Voir l’offre</button>"
          : '<button class="btn btn-offer btn-grow" type="button" data-offer="' + deal.id + '" aria-label="Voir l’offre externe pour ' + escapeHtml(deal.title) + '">' + icon("external") + "Voir l’offre</button>") +
        '<button class="btn btn-ghost btn-icon" type="button" data-detail="' + deal.id + '" aria-label="Voir la fiche de ' + escapeHtml(deal.title) + '" title="Voir la fiche">' + icon("file-text") + "</button>" +
        "</div></div></article>"
      );
    }

    function updateCounts(count) {
      countHost.textContent = state.forceEmpty || filtersActive()
        ? count + " offre" + (count > 1 ? "s" : "") + " sur " + DEALS.length
        : plural(count, "offre");
      pagination.hidden = count === 0;
    }

    function renderDeals() {
      const list = currentDeals();
      if (list.length === 0) {
        grid.hidden = true;
        emptyHost.hidden = false;
        emptyHost.innerHTML =
          '<div class="state-panel is-compact">' +
          '<div class="state-art is-small"><img src="./assets/pose-04.png" alt=""></div>' +
          '<h2 class="state-title">Aucune promotion trouvée</h2>' +
          '<p class="state-text">Aucune offre ne correspond à ces filtres. Élargissez la recherche ou réinitialisez les filtres.</p>' +
          '<div class="state-actions"><button class="btn btn-soft" type="button" data-promo-reset>' + icon("refresh") + "Réinitialiser les filtres</button></div>" +
          "</div>";
      } else {
        emptyHost.hidden = true;
        grid.hidden = false;
        grid.innerHTML = list.map(dealCardHtml).join("");
      }
      updateCounts(list.length);
    }

    function resetPromoFilters() {
      state.query = "";
      state.storeId = "";
      state.sort = "popularity";
      state.maxPrice = "";
      state.minDiscount = "";
      state.minRating = "";
      state.forceEmpty = false;
      searchInput.value = "";
      storeSelect.value = "";
      sortSelect.value = "popularity";
      maxInput.value = "";
      minDiscountInput.value = "";
      minRatingInput.value = "";
      renderDeals();
    }

    function renderWatch() {
      const host = $("#watch-list");
      const empty = $("#watch-empty");
      const intro = $("#watch-intro");
      const list = WATCH.slice().sort(function (a, b) {
        const da = findDeal(a.dealId), db = findDeal(b.dealId);
        if (!da || !db) return 0;
        return (db.price <= b.target ? 1 : 0) - (da.price <= a.target ? 1 : 0);
      });
      if (list.length === 0) {
        host.hidden = true;
        intro.hidden = true;
        empty.hidden = false;
        empty.innerHTML =
          '<div class="state-panel">' +
          '<div class="state-art"><img src="./assets/pose-04.png" alt=""></div>' +
          '<h2 class="state-title">Votre liste de suivi est vide</h2>' +
          '<p class="state-text">Ajoutez un prix cible depuis une fiche d’offre. La vérification se fait à l’ouverture de KiwiHub, au maximum toutes les 6 h, sans notification de fond.</p>' +
          '<div class="state-actions"><button class="btn btn-primary" type="button" data-goto-deals>' + icon("tag") + "Parcourir les offres</button></div>" +
          "</div>";
        return;
      }
      empty.hidden = true;
      intro.hidden = false;
      host.hidden = false;
      host.innerHTML = list.map(function (item) {
        const deal = findDeal(item.dealId);
        if (!deal) return "";
        const below = deal.price <= item.target;
        return (
          '<article class="watch-row" data-watch-id="' + deal.id + '">' +
          '<div class="watch-thumb"><img src="' + artUrl(deal.id, "wide") + '" alt=""></div>' +
          '<div class="watch-main">' +
          '<div class="watch-title-line">' +
          '<button class="watch-title-btn" type="button" data-detail="' + deal.id + '">' + escapeHtml(deal.title) + "</button>" +
          (below ? '<span class="watch-chip is-below">' + icon("trending-down") + "Sous la cible</span>" : '<span class="watch-chip is-neutral">' + icon("clock") + "Au-dessus de la cible</span>") +
          (deal.inLibrary ? '<span class="watch-chip is-owned">' + icon("library") + "Jeu possédé</span>" : "") +
          "</div>" +
          '<div class="watch-line">' +
          "<strong>" + formatUsd(deal.price) + "</strong>" +
          '<span>Prix cible : <span class="watch-target">' + formatUsd(item.target) + "</span></span>" +
          '<span class="dot-sep"></span><span class="watch-store">' + escapeHtml(deal.store) + "</span>" +
          '<span class="dot-sep"></span><span>' + formatDiscount(deal.discount) + "</span>" +
          '<span class="dot-sep"></span><span>Vérifié : ' + escapeHtml(item.lastCheck) + "</span>" +
          "</div></div>" +
          '<div class="watch-actions">' +
          '<button class="btn btn-ghost btn-sm" type="button" data-detail="' + deal.id + '">' + icon("file-text") + "Fiche</button>" +
          '<button class="btn btn-danger btn-icon btn-sm" type="button" data-watch-remove="' + deal.id + '" aria-label="Retirer ' + escapeHtml(deal.title) + ' de la liste de suivi" title="Retirer de la liste">' + icon("trash") + "</button>" +
          "</div></article>"
        );
      }).join("");
    }

    function activateTab(name, focus) {
      if (name !== "deals" && name !== "watch") return;
      state.tab = name;
      Object.keys(tabs).forEach(function (key) {
        const selected = key === name;
        tabs[key].setAttribute("aria-selected", selected ? "true" : "false");
        tabs[key].tabIndex = selected ? 0 : -1;
        panels[key].hidden = !selected;
      });
      if (name === "watch") renderWatch();
      if (focus) tabs[name].focus();
    }

    /* Onglets : souris + clavier (flèches, Début, Fin) */
    Object.keys(tabs).forEach(function (key) {
      tabs[key].addEventListener("click", function () { activateTab(key, false); });
    });
    $(".tabs").addEventListener("keydown", function (event) {
      const order = ["deals", "watch"];
      const current = order.indexOf(state.tab);
      let next = -1;
      if (event.key === "ArrowRight") next = (current + 1) % order.length;
      else if (event.key === "ArrowLeft") next = (current - 1 + order.length) % order.length;
      else if (event.key === "Home") next = 0;
      else if (event.key === "End") next = order.length - 1;
      if (next === -1) return;
      event.preventDefault();
      activateTab(order[next], true);
    });

    /* Filtres */
    searchInput.addEventListener("input", function () {
      state.query = searchInput.value.slice(0, 80);
      renderDeals();
    });
    storeSelect.addEventListener("change", function () {
      state.storeId = storeSelect.value;
      renderDeals();
    });
    sortSelect.addEventListener("change", function () {
      state.sort = sortSelect.value;
      renderDeals();
    });
    maxInput.addEventListener("input", function () {
      state.maxPrice = maxInput.value;
      renderDeals();
    });
    minDiscountInput.addEventListener("input", function () {
      state.minDiscount = minDiscountInput.value;
      renderDeals();
    });
    minRatingInput.addEventListener("input", function () {
      state.minRating = minRatingInput.value;
      renderDeals();
    });
    resetBtn.addEventListener("click", resetPromoFilters);
    refreshBtn.addEventListener("click", function () {
      showToast("Maquette : actualisation simulée, aucune requête réseau. Le cache de 6 h reste inchangé.");
    });

    /* Grille d'offres */
    grid.addEventListener("click", function (event) {
      const offerBtn = event.target.closest("[data-offer]");
      if (offerBtn) {
        showToast("Maquette : « Voir l’offre » ouvrirait la boutique dans votre navigateur. Aucun achat, aucun réseau ici.", "external");
        return;
      }
      const launchBtn = event.target.closest("[data-launch]");
      if (launchBtn) {
        showToast("Maquette : « Lancer » utiliserait le mécanisme de lancement existant. Aucun lancement réel.", "play");
        return;
      }
      const detailBtn = event.target.closest("[data-detail]");
      if (detailBtn) {
        openSheet(detailBtn.getAttribute("data-detail"), detailBtn);
      }
    });

    emptyHost.addEventListener("click", function (event) {
      if (event.target.closest("[data-promo-reset]")) resetPromoFilters();
    });

    /* Liste de suivi */
    watchPanel.addEventListener("click", function (event) {
      const removeBtn = event.target.closest("[data-watch-remove]");
      if (removeBtn) {
        const id = removeBtn.getAttribute("data-watch-remove");
        WATCH = WATCH.filter(function (w) { return w.dealId !== id; });
        syncWatchBadges();
        renderWatch();
        showToast("Maquette : jeu retiré de la liste de suivi (démonstration).", "trash");
        return;
      }
      const gotoDeals = event.target.closest("[data-goto-deals]");
      if (gotoDeals) {
        activateTab("deals", true);
        return;
      }
      const detailBtn = event.target.closest("[data-detail]");
      if (detailBtn) {
        openSheet(detailBtn.getAttribute("data-detail"), detailBtn);
        return;
      }
      const checkBtn = event.target.closest("#watch-check");
      if (checkBtn) {
        showToast("Maquette : vérification simulée, aucune requête réseau. La limite de 6 h reste inchangée.", "refresh");
      }
    });

    /* ------------------------------------------------------------------ */
    /* Fiche offre (modale accessible)                                     */
    /* ------------------------------------------------------------------ */

    let sheetDealId = null;
    let lastTrigger = null;
    let sheetKeyHandler = null;
    let sheetBackdropHandler = null;

    function closeSheet() {
      const backdrop = $("#sheet-backdrop");
      if (backdrop) backdrop.remove();
      const app = $(".app");
      if (app) app.inert = false;
      document.removeEventListener("keydown", sheetKeyHandler, true);
      sheetDealId = null;
      if (lastTrigger && document.contains(lastTrigger)) {
        lastTrigger.focus();
      }
      lastTrigger = null;
      sheetKeyHandler = null;
      sheetBackdropHandler = null;
    }

    function sheetHtml(deal) {
      const owned = !!deal.inLibrary;
      const low = Math.max(0.49, round2(deal.regular * 0.35));
      const watch = watchForDeal(deal.id);
      const targetValue = watch ? watch.target : round2(deal.price * 0.8);
      const offers = offersFor(deal);
      return (
        '<div class="modal-backdrop" id="sheet-backdrop">' +
        '<section class="modal" role="dialog" aria-modal="true" aria-labelledby="sheet-title" aria-describedby="sheet-subtitle">' +
        '<header class="modal-head">' +
        "<div>" +
        '<div class="modal-eyebrow">' + icon("tag") + "Fiche offre</div>" +
        '<h2 class="modal-title" id="sheet-title">' + escapeHtml(deal.title) + "</h2>" +
        '<p class="modal-sub" id="sheet-subtitle">Toutes les boutiques · prix en USD</p>' +
        "</div>" +
        '<button class="btn btn-ghost btn-icon" type="button" data-sheet-close aria-label="Fermer la fiche">' + icon("x", "ico-lg") + "</button>" +
        "</header>" +
        '<div class="modal-body">' +
        '<div class="sheet-top">' +
        '<div class="sheet-media"><img src="' + artUrl(deal.id, "wide") + '" alt="Illustration de ' + escapeHtml(deal.title) + '"><span class="discount-badge">' + formatDiscount(deal.discount) + "</span></div>" +
        '<div class="sheet-info">' +
        '<div class="sheet-badges">' +
        (owned
          ? '<span class="sheet-owned-chip">' + icon("library") + "Jeu possédé</span>"
          : '<span class="chip">' + icon("library") + "Absent de votre bibliothèque</span>") +
        '<span class="sheet-discount-chip">' + formatDiscount(deal.discount) + "</span>" +
        "</div>" +
        '<div class="sheet-price-line">' +
        '<span class="price-now">' + formatUsd(deal.price) + "</span>" +
        '<span class="price-old">' + formatUsd(deal.regular) + "</span>" +
        '<span class="sheet-best-store">Meilleur prix · ' + escapeHtml(deal.store) + "</span>" +
        "</div>" +
        '<div class="sheet-meta">' +
        "<span>" + icon("clock") + "Cache 6 h</span>" +
        '<span class="low-price">' + icon("trending-down") + "Plus bas historique : " + formatUsd(low) + "</span>" +
        "<span>" + icon("info") + "Prix fournis par CheapShark</span>" +
        "</div>" +
        (owned
          ? '<div class="ownership-callout">' +
            '<div class="ownership-callout-copy">' + icon("library") +
            '<div><strong>Vous possédez ce jeu</strong><span>Présent dans votre bibliothèque locale. L’offre ci-dessous reste une offre commerciale.</span></div></div>' +
            '<button class="btn btn-primary" type="button" data-launch="' + deal.id + '">' + icon("play") + "Lancer</button>" +
            "</div>"
          : "") +
        "</div></div>" +
        '<div class="watch-box">' +
        '<div class="watch-box-copy">' +
        '<h3 class="watch-box-title">' + icon("bookmark") + (watch ? "Prix cible suivi" : "Suivre ce prix") + "</h3>" +
        '<p class="watch-box-text">Prix cible en USD · vérification à l’ouverture de KiwiHub, au maximum toutes les 6 h. Aucune notification de fond.</p>' +
        "</div>" +
        '<div class="watch-box-actions">' +
        '<label class="target-field"><span class="affix">$</span><input id="sheet-target" type="number" inputmode="decimal" min="0" max="100000" step="0.01" value="' + Number(targetValue).toFixed(2) + '" aria-label="Prix cible en USD"><span class="suffix">USD</span></label>' +
        '<button class="btn btn-soft" type="button" data-sheet-watch="' + deal.id + '">' + icon("bookmark") + (watch ? "Mettre à jour" : "Ajouter à la liste") + "</button>" +
        (watch ? '<button class="btn btn-danger btn-icon" type="button" data-sheet-unwatch="' + deal.id + '" aria-label="Retirer de la liste de suivi" title="Retirer de la liste">' + icon("trash") + "</button>" : "") +
        "</div></div>" +
        '<div class="offers-head"><h3>Offres par boutique</h3><span>' + plural(offers.length, "boutique") + " · prix en USD</span></div>" +
        '<div class="offer-list">' +
        offers.map(function (offer) {
          return (
            '<div class="offer-row">' +
            '<div class="offer-store"><span class="store-mark" aria-hidden="true">' + escapeHtml(offer.store.charAt(0)) + "</span>" +
            '<span class="offer-store-name">' + escapeHtml(offer.store) + "</span></div>" +
            '<div class="offer-prices"><span class="price-now">' + formatUsd(offer.price) + '</span><span class="price-old">' + formatUsd(offer.regular) + "</span></div>" +
            '<span class="discount-chip">' + formatDiscount(offer.discount) + "</span>" +
            '<button class="btn btn-offer" type="button" data-offer="' + deal.id + '" aria-label="Voir l’offre sur ' + escapeHtml(offer.store) + '">' + icon("external") + "Voir l’offre</button>" +
            "</div>"
          );
        }).join("") +
        "</div>" +
        '<p class="sheet-note">' + icon("info") + "<span>Prix indicatifs fournis par CheapShark, en USD et sans conversion. « Voir l’offre » ouvre la boutique dans votre navigateur ; aucun achat n’est effectué dans KiwiHub.</span></p>" +
        "</div></section></div>"
      );
    }

    function bindSheetEvents() {
      const backdrop = $("#sheet-backdrop");
      if (!backdrop) return;
      const closeBtn = backdrop.querySelector("[data-sheet-close]");
      if (closeBtn) closeBtn.addEventListener("click", closeSheet);
      sheetBackdropHandler = function (event) {
        if (event.target === backdrop) closeSheet();
      };
      backdrop.addEventListener("mousedown", sheetBackdropHandler);

      backdrop.addEventListener("click", function (event) {
        const offerBtn = event.target.closest("[data-offer]");
        if (offerBtn) {
          showToast("Maquette : « Voir l’offre » ouvrirait la boutique dans votre navigateur. Aucun achat, aucun réseau ici.", "external");
          return;
        }
        const launchBtn = event.target.closest("[data-launch]");
        if (launchBtn) {
          showToast("Maquette : « Lancer » utiliserait le mécanisme de lancement existant. Aucun lancement réel.", "play");
          return;
        }
        const watchBtn = event.target.closest("[data-sheet-watch]");
        if (watchBtn) {
          const id = watchBtn.getAttribute("data-sheet-watch");
          const input = $("#sheet-target");
          const raw = input ? input.value.replace(",", ".") : "";
          const target = parseFloat(raw);
          if (!isFinite(target) || target < 0 || target > 100000) {
            showToast("Saisissez un prix cible valide en USD (0 à 100 000).", "alert-triangle");
            if (input) input.focus();
            return;
          }
          const rounded = Math.round(target * 100) / 100;
          const existing = watchForDeal(id);
          const deal = findDeal(id);
          if (existing) {
            existing.target = rounded;
          } else if (deal) {
            const today = new Date();
            const dateStr = String(today.getDate()).padStart(2, "0") + "/" + String(today.getMonth() + 1).padStart(2, "0") + "/" + today.getFullYear();
            WATCH.push({ dealId: id, target: rounded, added: dateStr, lastCheck: "à l’instant (démo)" });
          }
          syncWatchBadges();
          renderWatch();
          rerenderSheet("watch");
          showToast(existing ? "Maquette : prix cible mis à jour (démonstration locale)." : "Maquette : jeu ajouté à la liste de suivi (démonstration locale).", "bookmark");
          return;
        }
        const unwatchBtn = event.target.closest("[data-sheet-unwatch]");
        if (unwatchBtn) {
          const id = unwatchBtn.getAttribute("data-sheet-unwatch");
          WATCH = WATCH.filter(function (w) { return w.dealId !== id; });
          syncWatchBadges();
          renderWatch();
          rerenderSheet("unwatch");
          showToast("Maquette : jeu retiré de la liste de suivi (démonstration locale).", "trash");
        }
      });

      sheetKeyHandler = function (event) {
        const modal = $("#sheet-backdrop .modal");
        if (!modal) return;
        if (event.key === "Escape") {
          event.preventDefault();
          event.stopPropagation();
          closeSheet();
          return;
        }
        if (event.key !== "Tab") return;
        const focusables = $all(
          'button:not([disabled]), input:not([disabled]), select:not([disabled]), a[href], [tabindex]:not([tabindex="-1"])',
          modal
        ).filter(function (el) {
          return el.offsetParent !== null;
        });
        if (!focusables.length) return;
        const first = focusables[0];
        const last = focusables[focusables.length - 1];
        if (event.shiftKey) {
          if (document.activeElement === first || !modal.contains(document.activeElement)) {
            event.preventDefault();
            last.focus();
          }
        } else if (document.activeElement === last || !modal.contains(document.activeElement)) {
          event.preventDefault();
          first.focus();
        }
      };
      document.addEventListener("keydown", sheetKeyHandler, true);
    }

    function rerenderSheet(focusTarget) {
      if (!sheetDealId) return;
      const deal = findDeal(sheetDealId);
      const old = $("#sheet-backdrop");
      if (!deal || !old) return;
      if (sheetKeyHandler) document.removeEventListener("keydown", sheetKeyHandler, true);
      const focusInside = document.activeElement;
      let focusDesc = null;
      if (focusInside && old.contains(focusInside)) {
        if (focusInside.id === "sheet-target") focusDesc = "#sheet-target";
        else if (focusInside.hasAttribute("data-sheet-unwatch")) focusDesc = "[data-sheet-unwatch]";
      }
      old.remove();
      const wrapper = document.createElement("div");
      wrapper.innerHTML = sheetHtml(deal);
      const backdrop = wrapper.firstElementChild;
      document.body.appendChild(backdrop);
      bindSheetEvents();
      if (focusDesc && backdrop.querySelector(focusDesc)) {
        backdrop.querySelector(focusDesc).focus();
      } else if (!backdrop.querySelector("#sheet-backdrop")) {
        /* rien */
      }
      if (focusTarget === "watch") {
        const btn = backdrop.querySelector("[data-sheet-watch]");
        if (btn) btn.focus();
      } else if (focusTarget === "unwatch") {
        const target = $("#sheet-target", backdrop);
        if (target) target.focus();
      }
    }

    function openSheet(id, trigger) {
      const deal = findDeal(id);
      if (!deal) return;
      if ($("#sheet-backdrop")) closeSheet();
      sheetDealId = id;
      lastTrigger = trigger || null;
      const wrapper = document.createElement("div");
      wrapper.innerHTML = sheetHtml(deal);
      const backdrop = wrapper.firstElementChild;
      document.body.appendChild(backdrop);
      const app = $(".app");
      if (app) app.inert = true;
      bindSheetEvents();
      const closeBtn = backdrop.querySelector("[data-sheet-close]");
      if (closeBtn) closeBtn.focus();
    }

    /* État forceEmpty : le bouton "Réinitialiser" de l'état vide remet les données */
    /* Le handler est déjà branché sur emptyHost via data-promo-reset. */

    renderDeals();
    syncWatchBadges();
    activateTab(state.tab, false);
    /* Si l'état initial est "watch", le rendu des onglets suffit ; les filtres restent prêts. */
  }

  /* ------------------------------------------------------------------ */
  /* Démarrage                                                           */
  /* ------------------------------------------------------------------ */

  function boot() {
    injectIcons();
    bindSharedControls();
    initLibrary();
    initPromotions();
    const wc = watchCounts ? watchCounts() : null;
    if (wc) syncWatchBadges();
  }

  if (document.readyState === "loading") {
    document.addEventListener("DOMContentLoaded", boot);
  } else {
    boot();
  }
})();

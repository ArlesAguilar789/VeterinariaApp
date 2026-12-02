// Ilustraciones vectoriales originales (SVG en línea, < 2 KB cada una).

export const dogIllustration = `
<svg class="illu" viewBox="0 0 220 220" role="img" aria-label="Perro sonriente">
  <circle cx="110" cy="112" r="96" fill="#E9E2FC"/>
  <ellipse cx="62" cy="96" rx="22" ry="40" transform="rotate(18 62 96)" fill="#C9883A"/>
  <ellipse cx="158" cy="96" rx="22" ry="40" transform="rotate(-18 158 96)" fill="#C9883A"/>
  <ellipse cx="110" cy="104" rx="54" ry="58" fill="#E9AA58"/>
  <ellipse cx="110" cy="72" rx="22" ry="16" fill="#F2C27E"/>
  <ellipse cx="110" cy="134" rx="34" ry="26" fill="#F7DDB0"/>
  <circle cx="88" cy="100" r="7" fill="#2A2342"/><circle cx="90.5" cy="97.5" r="2.2" fill="#fff"/>
  <circle cx="132" cy="100" r="7" fill="#2A2342"/><circle cx="134.5" cy="97.5" r="2.2" fill="#fff"/>
  <ellipse cx="110" cy="122" rx="11" ry="8" fill="#2A2342"/>
  <path d="M96 136 Q110 148 124 136" stroke="#2A2342" stroke-width="3" fill="none" stroke-linecap="round"/>
  <path d="M104 141 Q110 160 116 141 Z" fill="#F27A8A"/>
  <rect x="74" y="158" width="72" height="12" rx="6" fill="#7B61D9"/>
  <circle cx="110" cy="178" r="9" fill="#F5B83D" stroke="#fff" stroke-width="2"/>
</svg>`;

export const catIllustration = `
<svg class="illu" viewBox="0 0 220 220" role="img" aria-label="Gato">
  <circle cx="110" cy="112" r="96" fill="#DDEBFF"/>
  <path d="M60 70 L74 128 L104 88 Z" fill="#8C8FA8"/><path d="M68 82 L78 116 L96 92 Z" fill="#F4B6C2"/>
  <path d="M160 70 L146 128 L116 88 Z" fill="#8C8FA8"/><path d="M152 82 L142 116 L124 92 Z" fill="#F4B6C2"/>
  <ellipse cx="110" cy="124" rx="56" ry="50" fill="#A3A6BE"/>
  <ellipse cx="110" cy="142" rx="26" ry="18" fill="#E7E8F1"/>
  <ellipse cx="88" cy="118" rx="8" ry="10" fill="#2A2342"/><ellipse cx="132" cy="118" rx="8" ry="10" fill="#2A2342"/>
  <circle cx="90" cy="114" r="2.4" fill="#fff"/><circle cx="134" cy="114" r="2.4" fill="#fff"/>
  <path d="M104 136 L116 136 L110 143 Z" fill="#F27A8A"/>
  <path d="M110 143 Q104 150 98 146 M110 143 Q116 150 122 146" stroke="#2A2342" stroke-width="2.4" fill="none" stroke-linecap="round"/>
  <path d="M60 136 L88 140 M60 148 L88 146 M160 136 L132 140 M160 148 L132 146" stroke="#6E6787" stroke-width="2" stroke-linecap="round"/>
</svg>`;

export const vetIllustration = `
<svg class="illu" viewBox="0 0 220 220" role="img" aria-label="Expediente médico">
  <circle cx="110" cy="112" r="96" fill="#E2F5EA"/>
  <rect x="62" y="46" width="96" height="128" rx="14" fill="#fff" stroke="#C9EED6" stroke-width="3"/>
  <rect x="88" y="38" width="44" height="18" rx="8" fill="#7B61D9"/>
  <rect x="80" y="78" width="60" height="8" rx="4" fill="#E4DCFB"/>
  <rect x="80" y="96" width="44" height="8" rx="4" fill="#E4DCFB"/>
  <rect x="80" y="114" width="52" height="8" rx="4" fill="#E4DCFB"/>
  <circle cx="150" cy="150" r="30" fill="#2E8B57"/>
  <path d="M150 136 V164 M136 150 H164" stroke="#fff" stroke-width="7" stroke-linecap="round"/>
</svg>`;

export const pawIcon = `<svg viewBox="0 0 24 24" class="paw"><circle cx="6" cy="10" r="2.4"/><circle cx="10" cy="6" r="2.4"/><circle cx="14" cy="6" r="2.4"/><circle cx="18" cy="10" r="2.4"/><path d="M12 11c-3 0-6 4-6 6.5 0 1.6 1.4 2.5 3 2.5 1.2 0 2-.6 3-.6s1.8.6 3 .6c1.6 0 3-.9 3-2.5 0-2.5-3-6.5-6-6.5z"/></svg>`;

// Avatar pequeño según especie (perro / gato / otro).
export function petAvatar(especie = '') {
  const e = String(especie).toLowerCase();
  if (e.includes('gat') || e.includes('felin')) return `<span class="pet-avatar pet-cat">${catMini}</span>`;
  if (e.includes('perr') || e.includes('can')) return `<span class="pet-avatar pet-dog">${dogMini}</span>`;
  return `<span class="pet-avatar pet-other">${pawIcon}</span>`;
}

const dogMini = `<svg viewBox="0 0 40 40"><ellipse cx="11" cy="17" rx="5" ry="9" transform="rotate(18 11 17)" fill="#C9883A"/><ellipse cx="29" cy="17" rx="5" ry="9" transform="rotate(-18 29 17)" fill="#C9883A"/><ellipse cx="20" cy="20" rx="11" ry="12" fill="#E9AA58"/><ellipse cx="20" cy="26" rx="7" ry="5" fill="#F7DDB0"/><circle cx="16" cy="19" r="1.6" fill="#2A2342"/><circle cx="24" cy="19" r="1.6" fill="#2A2342"/><ellipse cx="20" cy="23.5" rx="2.4" ry="1.7" fill="#2A2342"/></svg>`;
const catMini = `<svg viewBox="0 0 40 40"><path d="M9 10 L12 22 L18 15 Z M31 10 L28 22 L22 15 Z" fill="#8C8FA8"/><ellipse cx="20" cy="23" rx="11" ry="10" fill="#A3A6BE"/><ellipse cx="16" cy="22" rx="1.6" ry="2" fill="#2A2342"/><ellipse cx="24" cy="22" rx="1.6" ry="2" fill="#2A2342"/><path d="M18.8 25.5 L21.2 25.5 L20 27 Z" fill="#F27A8A"/></svg>`;

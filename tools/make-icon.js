// Genera el logo de Loadgauge (monograma «L» con degradado azul) sin dependencias:
//   data/app.ico      → icono del ejecutable (256, 64, 48, 32, 24, 16 px)
//   docs/logo.png     → logo para el README (512 px)
// Uso: node tools/make-icon.js
'use strict';
const fs = require('fs');
const path = require('path');
const zlib = require('zlib');

const lerp = (a, b, t) => a + (b - a) * t;
const mix = (a, b, t) => [lerp(a[0], b[0], t), lerp(a[1], b[1], t), lerp(a[2], b[2], t)];
const LIGHT = [124, 184, 255];
const BLUE = [37, 99, 235];

function roundRect(x, y, x0, y0, x1, y1, r) {
  if (x < x0 || x > x1 || y < y0 || y > y1) return false;
  const qx = Math.max(x0 + r - x, 0, x - (x1 - r));
  const qy = Math.max(y0 + r - y, 0, y - (y1 - r));
  return Math.hypot(qx, qy) <= r;
}

// Diseño en coordenadas de 256×256. Devuelve [r, g, b] o null (transparente).
function sample(x, y) {
  if (!roundRect(x, y, 8, 8, 248, 248, 56)) return null;
  // Fondo oscuro (el de la cabecera de la app) con un borde sutil.
  let col = roundRect(x, y, 12, 12, 244, 244, 52) ? mix([24, 29, 41], [14, 17, 25], (y - 12) / 232) : [44, 52, 70];
  // Monograma: una L gruesa con degradado diagonal.
  const stem = roundRect(x, y, 84, 50, 132, 206, 12);
  const foot = roundRect(x, y, 84, 158, 180, 206, 12);
  if (stem || foot) col = mix(LIGHT, BLUE, Math.min(1, Math.max(0, ((x - 84) + (y - 50)) / 252)));
  return col;
}

function render(S) {
  const SS = Math.max(3, Math.round(1024 / S / 2));
  const k = 256 / S;
  const px = Buffer.alloc(S * S * 4);
  for (let y = 0; y < S; y++) {
    for (let x = 0; x < S; x++) {
      let r = 0;
      let g = 0;
      let b = 0;
      let a = 0;
      for (let sy = 0; sy < SS; sy++) {
        for (let sx = 0; sx < SS; sx++) {
          const c = sample((x + (sx + 0.5) / SS) * k, (y + (sy + 0.5) / SS) * k);
          if (c) {
            r += c[0];
            g += c[1];
            b += c[2];
            a++;
          }
        }
      }
      const o = (y * S + x) * 4;
      px[o] = a ? r / a : 0;
      px[o + 1] = a ? g / a : 0;
      px[o + 2] = a ? b / a : 0;
      px[o + 3] = (a / (SS * SS)) * 255;
    }
  }
  return px;
}

const crcTable = Array.from({ length: 256 }, (_, n) => {
  let c = n;
  for (let i = 0; i < 8; i++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
  return c >>> 0;
});
function crc32(buf) {
  let c = 0xffffffff;
  for (const byte of buf) c = crcTable[(c ^ byte) & 255] ^ (c >>> 8);
  return (c ^ 0xffffffff) >>> 0;
}
function chunk(type, data) {
  const len = Buffer.alloc(4);
  len.writeUInt32BE(data.length);
  const td = Buffer.concat([Buffer.from(type), data]);
  const crc = Buffer.alloc(4);
  crc.writeUInt32BE(crc32(td));
  return Buffer.concat([len, td, crc]);
}
function png(S) {
  const px = render(S);
  const raw = Buffer.alloc(S * (S * 4 + 1));
  for (let y = 0; y < S; y++) px.copy(raw, y * (S * 4 + 1) + 1, y * S * 4, (y + 1) * S * 4);
  const ihdr = Buffer.alloc(13);
  ihdr.writeUInt32BE(S, 0);
  ihdr.writeUInt32BE(S, 4);
  ihdr[8] = 8;
  ihdr[9] = 6;
  return Buffer.concat([
    Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]),
    chunk('IHDR', ihdr),
    chunk('IDAT', zlib.deflateSync(raw, { level: 9 })),
    chunk('IEND', Buffer.alloc(0)),
  ]);
}

// ICO con imágenes PNG embebidas (admitido desde Windows Vista).
function ico(sizes) {
  const imgs = sizes.map(png);
  const header = Buffer.alloc(6);
  header.writeUInt16LE(1, 2);
  header.writeUInt16LE(sizes.length, 4);
  let offset = 6 + 16 * sizes.length;
  const dir = sizes.map((s, i) => {
    const e = Buffer.alloc(16);
    e[0] = s >= 256 ? 0 : s;
    e[1] = s >= 256 ? 0 : s;
    e.writeUInt16LE(1, 4);
    e.writeUInt16LE(32, 6);
    e.writeUInt32LE(imgs[i].length, 8);
    e.writeUInt32LE(offset, 12);
    offset += imgs[i].length;
    return e;
  });
  return Buffer.concat([header, ...dir, ...imgs]);
}

const root = path.join(__dirname, '..');
fs.writeFileSync(path.join(root, 'data', 'app.ico'), ico([256, 64, 48, 32, 24, 16]));
fs.writeFileSync(path.join(root, 'docs', 'logo.png'), png(512));
console.log('Logo generado: data/app.ico y docs/logo.png');

import { deflateSync } from "node:zlib";
import { mkdirSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

/**
 * Generates the PWA icons without an image dependency: a forest rounded square
 * with a lime geometric mark, drawn pixel by pixel and encoded as PNG.
 *
 *   node scripts/generate-icons.mjs
 */
const outDir = join(dirname(fileURLToPath(import.meta.url)), "..", "public", "icons");
mkdirSync(outDir, { recursive: true });

const BRAND = [0x1e, 0x3a, 0x8a];
const LIME = [0xe9, 0xc4, 0x6a];

const crcTable = Array.from({ length: 256 }, (_, n) => {
  let c = n;
  for (let k = 0; k < 8; k += 1) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
  return c >>> 0;
});

function crc32(buffer) {
  let crc = 0xffffffff;
  for (const byte of buffer) crc = crcTable[(crc ^ byte) & 0xff] ^ (crc >>> 8);
  return (crc ^ 0xffffffff) >>> 0;
}

function chunk(type, data) {
  const length = Buffer.alloc(4);
  length.writeUInt32BE(data.length);
  const typeBuffer = Buffer.from(type, "ascii");
  const crc = Buffer.alloc(4);
  crc.writeUInt32BE(crc32(Buffer.concat([typeBuffer, data])));
  return Buffer.concat([length, typeBuffer, data, crc]);
}

function encodePng(size, pixels) {
  const header = Buffer.alloc(13);
  header.writeUInt32BE(size, 0);
  header.writeUInt32BE(size, 4);
  header[8] = 8; // bit depth
  header[9] = 6; // colour type: RGBA
  const raw = Buffer.alloc(size * (size * 4 + 1));
  for (let y = 0; y < size; y += 1) {
    const rowStart = y * (size * 4 + 1);
    raw[rowStart] = 0; // filter: none
    pixels.copy(raw, rowStart + 1, y * size * 4, (y + 1) * size * 4);
  }
  return Buffer.concat([
    Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
    chunk("IHDR", header),
    chunk("IDAT", deflateSync(raw, { level: 9 })),
    chunk("IEND", Buffer.alloc(0)),
  ]);
}

function insideRoundedRect(x, y, size, radius) {
  const minX = radius;
  const maxX = size - radius;
  const minY = radius;
  const maxY = size - radius;
  if (x < minX && y < minY) return (minX - x) ** 2 + (minY - y) ** 2 <= radius ** 2;
  if (x > maxX && y < minY) return (x - maxX) ** 2 + (minY - y) ** 2 <= radius ** 2;
  if (x < minX && y > maxY) return (minX - x) ** 2 + (y - maxY) ** 2 <= radius ** 2;
  if (x > maxX && y > maxY) return (x - maxX) ** 2 + (y - maxY) ** 2 <= radius ** 2;
  return x >= minX && x <= maxX && y >= minY && y <= maxY;
}

/** Rotated-square ring: lime outline with the brand colour showing through. */
function draw(size, { maskable }) {
  const pixels = Buffer.alloc(size * size * 4);
  const radius = maskable ? 0 : Math.round(size * 0.19);
  const centre = size / 2;
  const outer = size * (maskable ? 0.3 : 0.33);
  const inner = outer * 0.46;

  for (let y = 0; y < size; y += 1) {
    for (let x = 0; x < size; x += 1) {
      const offset = (y * size + x) * 4;
      if (!maskable && !insideRoundedRect(x, y, size, radius)) continue;

      pixels[offset] = BRAND[0];
      pixels[offset + 1] = BRAND[1];
      pixels[offset + 2] = BRAND[2];
      pixels[offset + 3] = 255;

      const distance = Math.abs(x + 0.5 - centre) + Math.abs(y + 0.5 - centre);
      if (distance <= outer && distance >= inner) {
        pixels[offset] = LIME[0];
        pixels[offset + 1] = LIME[1];
        pixels[offset + 2] = LIME[2];
      }
    }
  }
  return pixels;
}

const targets = [
  ["icon-192.png", 192, false],
  ["icon-512.png", 512, false],
  ["maskable-512.png", 512, true],
  ["apple-touch-icon.png", 180, true],
];

for (const [name, size, maskable] of targets) {
  writeFileSync(join(outDir, name), encodePng(size, draw(size, { maskable })));
  console.log(`wrote public/icons/${name} (${size}x${size})`);
}

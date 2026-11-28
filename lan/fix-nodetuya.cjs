const fs = require('node:fs');
const file = require.resolve('@apocaliss92/nodetuya');
let source = fs.readFileSync(file, 'utf8');

// Tuya 6699 lengths omit the four-byte suffix in both TCP and UDP frames.
const fixes = [
  ['const total = headerLen + length;', 'const total = headerLen + length + (is6699 ? 4 : 0);'],
  ['const length = 12 + plain.length + 16 + 4;', 'const length = 12 + plain.length + 16;'],
  [/const iv = Buffer\.from\(\s*String\(Math\.floor\(Date\.now\(\) \* 10\)\)\.slice\(0, 12\)\.padEnd\(12, "0"\)\s*\);/,
    'const iv = require("node:crypto").randomBytes(12);'],
];
for (const [original, fixed] of fixes) {
  if (source.includes(fixed)) continue;
  if (source.replace(original, fixed) === source) throw new Error('Unexpected nodetuya version');
  source = source.replace(original, fixed);
}
fs.writeFileSync(file, source);

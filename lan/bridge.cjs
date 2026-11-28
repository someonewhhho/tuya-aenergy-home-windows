const { TuyaDevice, discoverDevices } = require('@apocaliss92/nodetuya');
const readline = require('node:readline');
const sessions = new Map();
let lastRequest = Date.now();
let busy = false;
function drop(id) {
  const entry = sessions.get(id);
  if (entry) { sessions.delete(id); entry.device.disconnect(); }
}
async function run(request) {
  if (request.action === 'discover') {
    const devices = await discoverDevices({ timeoutMs: 9000, ports: [6666, 6667, 7000] });
    return devices.map(({ id, ip, version }) => ({ id, ip, version }));
  }
  if (request.action !== 'status' && request.action !== 'send') throw new Error('Unknown request');
  let entry = sessions.get(request.id);
  const signature = JSON.stringify([request.key, request.host, request.version]);
  if (entry && (entry.signature !== signature || !entry.device.connected)) { drop(request.id); entry = null; }
  if (!entry) {
    const device = new TuyaDevice({ id: request.id, key: request.key, host: request.host, version: request.version, timeoutMs: 4000 });
    device.on('error', () => {});
    entry = { device, signature, used: Date.now() };
    sessions.set(request.id, entry);
    try { await device.connect(); } catch (error) { drop(request.id); throw error; }
  }
  try {
    entry.used = Date.now();
    if (request.action === 'status') return await entry.device.get();
    // Never resend a control command automatically: the first delivery may have succeeded.
    await entry.device.set(request.dps);
    return true;
  } catch (error) { drop(request.id); throw error; }
}
const input = readline.createInterface({ input: process.stdin, crlfDelay: Infinity });
const clock = setInterval(() => {
  if (busy) return;
  for (const [id, entry] of sessions) if (Date.now() - entry.used > 20000) drop(id);
  if (Date.now() - lastRequest > 30000) input.close();
}, 1000);
(async () => {
  try {
    for await (const line of input) {
      busy = true; lastRequest = Date.now();
      try { process.stdout.write(JSON.stringify({ result: await run(JSON.parse(line)) }) + '\n'); }
      catch (error) { process.stdout.write(JSON.stringify({ error: error.name + ': ' + error.message }) + '\n'); }
      finally { busy = false; lastRequest = Date.now(); }
    }
  } finally {
    clearInterval(clock);
    for (const id of sessions.keys()) drop(id);
    process.exitCode = 0;
  }
})();

// Web Serial glue for BmwDs2Scan: one open port, bytes buffered as they arrive.
// DS2 runs at 9600 baud, 8 data bits, even parity, 1 stop bit.
let port = null;
let reader = null;
let writer = null;
let pumping = null;
let rx = [];
let lastError = null;

export function supported() {
  return "serial" in navigator;
}

export async function requestPort() {
  try {
    port = await navigator.serial.requestPort();
  } catch (e) {
    if (e && e.name === "NotFoundError") return null; // the user closed the picker
    throw e;
  }
  await port.open({ baudRate: 9600, dataBits: 8, stopBits: 1, parity: "even", flowControl: "none", bufferSize: 4096 });
  writer = port.writable.getWriter();
  reader = port.readable.getReader();
  rx = [];
  lastError = null;
  pumping = pump();
  const info = port.getInfo();
  const hex = (n) => (n === undefined ? "????" : n.toString(16).padStart(4, "0"));
  return info.usbVendorId === undefined ? "serial port" : `USB ${hex(info.usbVendorId)}:${hex(info.usbProductId)}`;
}

async function pump() {
  try {
    for (;;) {
      const { value, done } = await reader.read();
      if (done) break;
      if (value) for (const b of value) rx.push(b);
    }
  } catch (e) {
    lastError = String(e && e.message ? e.message : e); // cable pulled, adapter lost power…
  }
}

export async function write(bytes) {
  await writer.write(new Uint8Array(bytes));
}

export function take(max) {
  return rx.splice(0, max);
}

export function discard() {
  rx.length = 0;
}

export function error() {
  return lastError;
}

export async function close() {
  try {
    if (reader) await reader.cancel();
    if (pumping) await pumping;
    reader?.releaseLock();
    writer?.releaseLock();
    await port?.close();
  } catch {
    // closing a port that is already gone is fine
  }
  port = reader = writer = pumping = null;
}

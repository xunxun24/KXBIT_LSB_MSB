/**
 * MVC MODEL LAYER — Backend Model Loader
 * Loads BitEngineModel and MkvEbmlModel once for Node.js backend controllers.
 */
'use strict';

const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const zlib = require('node:zlib');
const { webcrypto } = require('node:crypto');
const MkvEBML = require('./MkvEbmlModel.js');

let cachedBitEngine = null;

class NodeImageData {
  constructor(dataOrW, wOrH, maybeH) {
    if (dataOrW instanceof Uint8ClampedArray) {
      this.data = dataOrW;
      this.width = wOrH;
      this.height = maybeH;
    } else {
      this.width = dataOrW;
      this.height = wOrH;
      this.data = new Uint8ClampedArray(this.width * this.height * 4);
    }
  }
}

function getBitEngineModel() {
  if (cachedBitEngine) return cachedBitEngine;
  const code = fs.readFileSync(path.join(__dirname, 'BitEngineModel.js'), 'utf8');
  const sandbox = {
    window: {}, self: {}, console,
    Uint8Array, Uint8ClampedArray, Uint16Array, Uint32Array, Int32Array, Float32Array,
    ArrayBuffer, DataView, Math, Date, performance, TextEncoder, TextDecoder,
    Map, Set, Promise, Error, TypeError, RangeError, JSON,
    ImageData: NodeImageData,
    crypto: webcrypto,
    CompressionStream: class {
      constructor() {
        const def = zlib.createDeflate();
        this.readable = new ReadableStream({
          start(c) {
            def.on('data', ch => c.enqueue(new Uint8Array(ch)));
            def.on('end', () => c.close());
            def.on('error', e => c.error(e));
          }
        });
        this.writable = new WritableStream({ write(ch) { def.write(Buffer.from(ch)); }, close() { def.end(); } });
      }
    },
    DecompressionStream: class {
      constructor() {
        const inf = zlib.createInflate();
        this.readable = new ReadableStream({
          start(c) {
            inf.on('data', ch => c.enqueue(new Uint8Array(ch)));
            inf.on('end', () => c.close());
            inf.on('error', e => c.error(e));
          }
        });
        this.writable = new WritableStream({ write(ch) { inf.write(Buffer.from(ch)); }, close() { inf.end(); } });
      }
    },
    ReadableStream, WritableStream, Response
  };
  sandbox.window = sandbox;
  sandbox.self = sandbox;
  vm.createContext(sandbox);
  vm.runInContext(code, sandbox);
  cachedBitEngine = sandbox.BitEngine;
  return cachedBitEngine;
}

module.exports = {
  getBitEngineModel,
  MkvEBML
};

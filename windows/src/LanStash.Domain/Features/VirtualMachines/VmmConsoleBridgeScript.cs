using System.Text.Json;

namespace LanStash.Domain.Features.VirtualMachines;

/// <summary>
/// VMM 隔离控制台前端桥接脚本生成器（对齐 macOS ConsoleBridgeScript 与 Android VmmConsoleBridgeScript）：
/// - 仅拦截官方 noVNC 的 app/locale/*.json GET 请求与固定单窗口二进制 WebSocket 连接；
/// - 使用 WebView2 的 window.chrome.webview 双向消息通道收发 Base64 分片，网页侧不持有任何 Cookie 或凭据；
/// - 严格限制单条输入帧 <= 1 MiB、输入队列 <= 4 MiB，拒绝非目标 URL 与非 binary 子协议。
/// </summary>
public static class VmmConsoleBridgeScript
{
    public const int MaxOutboundFrameBytes = 1 * 1024 * 1024;
    public const int MaxOutboundQueueBytes = 4 * 1024 * 1024;
    public const int ReceiveChunkBytes = 256 * 1024;
    public const int MaxInboundMessageBytes = 32 * 1024 * 1024;

    /// <summary>构造发送 Ctrl+Alt+Del 的标准 RFB Type 4（KeyEvent）字节帧序列。</summary>
    public static byte[] BuildRfbCtrlAltDeletePayload()
    {
        // RFB KeyEvent: [type=4, downFlag(1/0), pad, pad, keySym(big-endian uint32)]
        // Control_L = 0xFFE3, Alt_L = 0xFFE9, Delete = 0xFFFF
        var buffer = new byte[8 * 6];
        WriteKeyEvent(buffer, 0, down: true, keySym: 0xFFE3);
        WriteKeyEvent(buffer, 8, down: true, keySym: 0xFFE9);
        WriteKeyEvent(buffer, 16, down: true, keySym: 0xFFFF);
        WriteKeyEvent(buffer, 24, down: false, keySym: 0xFFFF);
        WriteKeyEvent(buffer, 32, down: false, keySym: 0xFFE9);
        WriteKeyEvent(buffer, 40, down: false, keySym: 0xFFE3);
        return buffer;
    }

    private static void WriteKeyEvent(byte[] buffer, int offset, bool down, uint keySym)
    {
        buffer[offset] = 4;
        buffer[offset + 1] = down ? (byte)1 : (byte)0;
        buffer[offset + 2] = 0;
        buffer[offset + 3] = 0;
        buffer[offset + 4] = (byte)((keySym >> 24) & 0xFF);
        buffer[offset + 5] = (byte)((keySym >> 16) & 0xFF);
        buffer[offset + 6] = (byte)((keySym >> 8) & 0xFF);
        buffer[offset + 7] = (byte)(keySym & 0xFF);
    }

    /// <summary>
    /// 生成注入至 WebView2 文档创建前（AddScriptToExecuteOnDocumentCreatedAsync）的受限桥接脚本。
    /// </summary>
    public static string BuildWebView2InitScript(VmmConsoleSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var encodedSocketUrl = JsonSerializer.Serialize(session.SocketUri.AbsoluteUri);
        var encodedDocUrl = JsonSerializer.Serialize(session.NavigationUri.AbsoluteUri);

        return $$"""
(() => {
  if (window.__dsmVmmBridgeInstalled) return;
  window.__dsmVmmBridgeInstalled = true;
  if (!window.chrome || !window.chrome.webview) return;

  const expectedSocket = new URL({{encodedSocketUrl}});
  const expectedDoc = new URL({{encodedDocUrl}});
  const webview = window.chrome.webview;

  let nextLocaleId = 1;
  const localeWaiters = new Map();
  let activeSocket = null;
  let pendingChunks = [];

  const sendToHost = (payload) => {
    webview.postMessage(JSON.stringify(payload));
  };

  webview.addEventListener('message', (event) => {
    let msg = event.data;
    if (typeof msg === 'string') {
      try { msg = JSON.parse(msg); } catch { return; }
    }
    if (!msg || typeof msg !== 'object') return;

    switch (msg.kind) {
      case 'localeResult': {
        const cb = localeWaiters.get(msg.reqId);
        if (!cb) return;
        localeWaiters.delete(msg.reqId);
        cb(Boolean(msg.ok), typeof msg.text === 'string' ? msg.text : '');
        break;
      }
      case 'socketOpen':
        if (activeSocket) activeSocket._handleOpen();
        break;
      case 'socketChunk':
        if (activeSocket) activeSocket._handleChunk(msg.data || '', Boolean(msg.isLast));
        break;
      case 'socketClose':
        if (activeSocket) activeSocket._handleClose(Boolean(msg.wasClean));
        break;
      case 'socketError':
        if (activeSocket) activeSocket._handleError();
        break;
      case 'sendAck':
        if (activeSocket) activeSocket._handleSendAck(Number(msg.bytes) || 0, Boolean(msg.ok));
        break;
    }
  });

  const NativeXHR = window.XMLHttpRequest;
  const localePrefix = new URL('app/locale/', expectedDoc.href).pathname;

  class LocaleXHR extends NativeXHR {
    open(method, url, async = true, user, password) {
      this.abort();
      const target = new URL(url, location.href);
      if (String(method).toUpperCase() !== 'GET' ||
          target.protocol !== location.protocol ||
          target.host !== location.host ||
          !target.pathname.startsWith(localePrefix) ||
          !target.pathname.endsWith('.json')) {
        this._locale = null;
        return super.open(method, url, async, user, password);
      }
      if (!async || user !== undefined || password !== undefined) {
        throw new DOMException('Invalid request', 'SecurityError');
      }
      this._locale = { url: target.href, state: 1, status: 0, body: '', sent: false, timer: 0, reqId: 0 };
      this.dispatchEvent(new Event('readystatechange'));
    }

    send(body = null) {
      if (!this._locale) return super.send(body);
      const item = this._locale;
      if (item.state !== 1 || item.sent || body !== null) {
        throw new DOMException('Invalid request', 'InvalidStateError');
      }
      item.sent = true;
      this.dispatchEvent(new ProgressEvent('loadstart'));
      if (this.timeout > 0) {
        item.timer = setTimeout(() => this._finish(item, null, 'timeout'), this.timeout);
      }
      const reqId = nextLocaleId++;
      item.reqId = reqId;
      localeWaiters.set(reqId, (ok, text) => {
        this._finish(item, ok ? text : null, ok ? 'load' : 'error');
      });
      try {
        sendToHost({ kind: 'locale', reqId, url: item.url });
      } catch {
        localeWaiters.delete(reqId);
        this._finish(item, null, 'error');
      }
    }

    _finish(item, value, eventName) {
      if (this._locale !== item || item.state === 4 || item.state === 0) return;
      clearTimeout(item.timer);
      localeWaiters.delete(item.reqId);
      item.state = 4;
      item.status = eventName === 'load' ? 200 : 0;
      item.body = value || '';
      this.dispatchEvent(new Event('readystatechange'));
      this.dispatchEvent(new ProgressEvent(eventName));
      this.dispatchEvent(new ProgressEvent('loadend'));
    }

    abort() {
      const item = this._locale;
      if (!item) return super.abort();
      clearTimeout(item.timer);
      localeWaiters.delete(item.reqId);
      const active = item.sent && item.state !== 4 && item.state !== 0;
      item.state = 0;
      item.status = 0;
      item.body = '';
      if (active) {
        this.dispatchEvent(new ProgressEvent('abort'));
        this.dispatchEvent(new ProgressEvent('loadend'));
      }
    }

    get readyState() { return this._locale ? this._locale.state : super.readyState; }
    get status() { return this._locale ? this._locale.status : super.status; }
    get statusText() { return this._locale ? (this._locale.status === 200 ? 'OK' : '') : super.statusText; }
    get responseText() { return this._locale ? this._locale.body : super.responseText; }
    get response() {
      if (!this._locale) return super.response;
      if (this.responseType === 'json') {
        try { return JSON.parse(this._locale.body); } catch { return null; }
      }
      return this._locale.body;
    }
    get responseURL() { return this._locale ? this._locale.url : super.responseURL; }
    getResponseHeader(name) {
      return this._locale ? (String(name).toLowerCase() === 'content-type' ? 'application/json' : null) : super.getResponseHeader(name);
    }
    getAllResponseHeaders() {
      return this._locale ? 'Content-Type: application/json\r\n' : super.getAllResponseHeaders();
    }
  }
  Object.defineProperty(window, 'XMLHttpRequest', { value: LocaleXHR, writable: false, configurable: false });

  const dispatchSocketEvent = (socket, event) => {
    socket.dispatchEvent(event);
    const handler = socket['on' + event.type];
    if (typeof handler === 'function') handler.call(socket, event);
  };

  class ManagedSocket extends EventTarget {
    static CONNECTING = 0;
    static OPEN = 1;
    static CLOSING = 2;
    static CLOSED = 3;

    constructor(url, protocols) {
      super();
      const actual = new URL(url, location.href);
      const actualPort = actual.port || (actual.protocol === 'wss:' ? '443' : '80');
      const expectedPort = expectedSocket.port || (expectedSocket.protocol === 'wss:' ? '443' : '80');
      if (!['ws:', 'wss:'].includes(actual.protocol) ||
          actual.hostname.toLowerCase() !== expectedSocket.hostname.toLowerCase() ||
          actualPort !== expectedPort ||
          actual.username || actual.password || actual.hash ||
          actual.pathname !== expectedSocket.pathname ||
          actual.search !== expectedSocket.search) {
        throw new DOMException('Invalid connection', 'SecurityError');
      }
      const protoList = protocols === undefined ? [] : (typeof protocols === 'string' ? [protocols] : protocols);
      if (!Array.isArray(protoList) || protoList.some(p => p !== 'binary')) {
        throw new DOMException('Invalid protocol', 'SyntaxError');
      }
      if (activeSocket && activeSocket !== this) {
        throw new DOMException('Socket already open', 'SecurityError');
      }
      this.url = actual.href;
      this.protocol = '';
      this.extensions = '';
      this._state = 0;
      this._buffered = 0;
      this._binary = 'blob';
      this.onopen = this.onmessage = this.onclose = this.onerror = null;
      activeSocket = this;
      pendingChunks = [];
      try {
        sendToHost({ kind: 'open', url: actual.href });
      } catch {
        this._end(true);
      }
    }

    get CONNECTING() { return 0; }
    get OPEN() { return 1; }
    get CLOSING() { return 2; }
    get CLOSED() { return 3; }
    get readyState() { return this._state; }
    get bufferedAmount() { return this._buffered; }
    get binaryType() { return this._binary; }
    set binaryType(value) { if (value === 'blob' || value === 'arraybuffer') this._binary = value; }

    _handleOpen() {
      if (this._state !== 0) return;
      this._state = 1;
      this.protocol = 'binary';
      dispatchSocketEvent(this, new Event('open'));
    }

    _handleChunk(base64Text, isLast) {
      if (this._state !== 1) return;
      const raw = atob(base64Text);
      const part = new Uint8Array(raw.length);
      for (let i = 0; i < raw.length; i++) part[i] = raw.charCodeAt(i);
      pendingChunks.push(part);
      if (!isLast) return;
      let total = 0;
      for (const p of pendingChunks) total += p.byteLength;
      const merged = new Uint8Array(total);
      let offset = 0;
      for (const p of pendingChunks) {
        merged.set(p, offset);
        offset += p.byteLength;
      }
      pendingChunks = [];
      const payload = this._binary === 'arraybuffer' ? merged.buffer : new Blob([merged]);
      dispatchSocketEvent(this, new MessageEvent('message', { data: payload }));
    }

    _handleSendAck(byteCount, ok) {
      this._buffered = Math.max(0, this._buffered - byteCount);
      if (!ok) this._end(true);
    }

    _handleClose(wasClean) {
      this._end(!wasClean);
    }

    _handleError() {
      this._end(true);
    }

    send(value) {
      if (this._state !== 1) throw new DOMException('Not connected', 'InvalidStateError');
      let bytes;
      if (value instanceof ArrayBuffer) bytes = new Uint8Array(value).slice();
      else if (ArrayBuffer.isView(value)) bytes = new Uint8Array(value.buffer, value.byteOffset, value.byteLength).slice();
      else throw new TypeError('Binary input required');
      if (bytes.byteLength === 0) return;
      if (bytes.byteLength > {{MaxOutboundFrameBytes}} || this._buffered + bytes.byteLength > {{MaxOutboundQueueBytes}}) {
        this.close();
        throw new RangeError('Input queue full');
      }
      this._buffered += bytes.byteLength;
      let binaryStr = '';
      for (let i = 0; i < bytes.length; i += 8192) {
        binaryStr += String.fromCharCode(...bytes.subarray(i, i + 8192));
      }
      const b64 = btoa(binaryStr);
      bytes.fill(0);
      try {
        sendToHost({ kind: 'send', data: b64 });
      } catch {
        this._end(true);
      }
    }

    close() {
      if (this._state >= 2) return;
      this._state = 2;
      try { sendToHost({ kind: 'close' }); } catch {}
      this._end(false);
    }

    _end(failed) {
      if (this._state === 3) return;
      this._state = 3;
      this._buffered = 0;
      pendingChunks = [];
      if (activeSocket === this) activeSocket = null;
      if (failed) dispatchSocketEvent(this, new Event('error'));
      dispatchSocketEvent(this, new CloseEvent('close', { code: failed ? 1006 : 1000, wasClean: !failed }));
    }
  }

  Object.defineProperty(window, 'WebSocket', { value: ManagedSocket, writable: false, configurable: false });
})();
""";
    }
}

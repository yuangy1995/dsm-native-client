package io.github.qwertyuiop1995.dsmnativeclient.feature.vms.console

import java.net.URI
import kotlinx.serialization.json.JsonPrimitive

/**
 * 仅适配官方 noVNC 的语言 JSON GET 与二进制 WebSocket 连接；
 * 不向网页暴露凭据、Cookie 或通用网络代理能力。
 */
object VmmConsoleBridgeScript {
    const val NATIVE_BRIDGE_NAME = "__dsmConsoleNative"
    private val HEAD_OPEN_TAG = Regex("<head(\\s[^>]*)?>", RegexOption.IGNORE_CASE)

    fun make(policy: VmmConsolePolicy): String {
        val rawSocket = URI(policy.socketUrl)
        val pathAndQuery = buildString {
            append(rawSocket.rawPath.orEmpty())
            rawSocket.rawQuery?.let {
                append('?')
                append(it)
            }
        }
        val localEndpoint = "wss://${policy.localOriginHost}$pathAndQuery"
        val encodedEndpoint = JsonPrimitive(localEndpoint).toString()
        return "(() => { if (window.__dsmConsoleInitialized) return; window.__dsmConsoleInitialized = true; const endpoint = $encodedEndpoint;$SCRIPT_BODY"
    }

    /** 将桥接脚本注入首屏 HTML 的 head 起始位置，确保在 noVNC 模块执行前完成拦截。 */
    fun injectIntoHtml(htmlBytes: ByteArray, script: String): ByteArray {
        val html = htmlBytes.toString(Charsets.UTF_8)
        val tag = "<script>$script</script>"
        val match = HEAD_OPEN_TAG.find(html)
        val patched = if (match != null) {
            val insertAt = match.range.last + 1
            html.substring(0, insertAt) + tag + html.substring(insertAt)
        } else {
            tag + html
        }
        return patched.toByteArray(Charsets.UTF_8)
    }

    private const val SCRIPT_BODY = """
        const nativeBridge = window.__dsmConsoleNative;
        if (!nativeBridge) return;
        let nextLocaleId = 1;
        const localeCallbacks = new Map();
        let activeSocket = null;
        let pendingChunks = [];

        const callbacks = {
            onLocaleResult(id, ok, text) {
                const cb = localeCallbacks.get(id);
                if (!cb) return;
                localeCallbacks.delete(id);
                cb(Boolean(ok), typeof text === 'string' ? text : '');
            },
            onSocketOpen() {
                if (activeSocket) activeSocket._handleOpen();
            },
            onSocketChunk(base64Text, isLast) {
                if (!activeSocket) return;
                activeSocket._handleChunk(base64Text, Boolean(isLast));
            },
            onSocketClose(wasClean) {
                if (activeSocket) activeSocket._handleClose(Boolean(wasClean));
            },
            onSocketError() {
                if (activeSocket) activeSocket._handleError();
            }
        };
        Object.defineProperty(window, '__dsmConsoleCallback', {
            value: Object.freeze(callbacks),
            writable: false,
            configurable: false
        });

        const NativeXHR = window.XMLHttpRequest;
        const localePrefix = new URL('app/locale/', location.href).pathname;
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
                localeCallbacks.set(reqId, (ok, text) => {
                    this._finish(item, ok ? text : null, ok ? 'load' : 'error');
                });
                try {
                    nativeBridge.fetchLocale(reqId, item.url);
                } catch {
                    localeCallbacks.delete(reqId);
                    this._finish(item, null, 'error');
                }
            }
            _finish(item, value, event) {
                if (this._locale !== item || item.state === 4 || item.state === 0) return;
                clearTimeout(item.timer);
                localeCallbacks.delete(item.reqId);
                item.state = 4;
                item.status = event === 'load' ? 200 : 0;
                item.body = value || '';
                this.dispatchEvent(new Event('readystatechange'));
                this.dispatchEvent(new ProgressEvent(event));
                this.dispatchEvent(new ProgressEvent('loadend'));
            }
            abort() {
                const item = this._locale;
                if (!item) return super.abort();
                clearTimeout(item.timer);
                localeCallbacks.delete(item.reqId);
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

        const signal = (socket, event) => {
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
                const expected = new URL(endpoint);
                if (!['ws:', 'wss:'].includes(actual.protocol) ||
                    actual.hostname !== expected.hostname ||
                    actual.port ||
                    actual.username ||
                    actual.password ||
                    actual.hash ||
                    actual.pathname !== expected.pathname ||
                    actual.search !== expected.search) {
                    throw new DOMException('Invalid connection', 'SecurityError');
                }
                const values = protocols === undefined ? [] : (typeof protocols === 'string' ? [protocols] : protocols);
                if (!Array.isArray(values) || values.some(value => value !== 'binary')) {
                    throw new DOMException('Invalid protocol', 'SyntaxError');
                }
                this.url = actual.href;
                this.protocol = '';
                this.extensions = '';
                this._state = 0;
                this._buffered = 0;
                this._binary = 'blob';
                this.onopen = this.onmessage = this.onclose = this.onerror = null;
                if (activeSocket && activeSocket !== this) {
                    throw new DOMException('Socket already open', 'SecurityError');
                }
                activeSocket = this;
                pendingChunks = [];
                try {
                    nativeBridge.openSocket(actual.href);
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
                signal(this, new Event('open'));
            }
            _handleChunk(base64Text, isLast) {
                if (this._state !== 1) return;
                const raw = atob(base64Text);
                const part = new Uint8Array(raw.length);
                for (let i = 0; i < raw.length; i++) part[i] = raw.charCodeAt(i);
                pendingChunks.push(part);
                try { nativeBridge.ackChunk(part.byteLength, isLast); } catch {}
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
                signal(this, new MessageEvent('message', { data: payload }));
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
                if (value instanceof ArrayBuffer) {
                    bytes = new Uint8Array(value).slice();
                } else if (ArrayBuffer.isView(value)) {
                    bytes = new Uint8Array(value.buffer, value.byteOffset, value.byteLength).slice();
                } else {
                    throw new TypeError('Binary input required');
                }
                if (bytes.byteLength === 0) return;
                if (bytes.byteLength > 1048576 || this._buffered + bytes.byteLength > 4194304) {
                    this.close();
                    throw new RangeError('Input queue full');
                }
                this._buffered += bytes.byteLength;
                try {
                    let text = '';
                    for (let i = 0; i < bytes.length; i += 8192) {
                        text += String.fromCharCode(...bytes.subarray(i, i + 8192));
                    }
                    nativeBridge.sendBinary(btoa(text));
                } catch {
                    this._end(true);
                } finally {
                    this._buffered = Math.max(0, this._buffered - bytes.byteLength);
                    bytes.fill(0);
                }
            }
            close() {
                if (this._state >= 2) return;
                this._state = 2;
                try { nativeBridge.closeSocket(); } finally { this._end(false); }
            }
            _end(failed) {
                if (this._state === 3) return;
                this._state = 3;
                this._buffered = 0;
                pendingChunks = [];
                if (activeSocket === this) activeSocket = null;
                if (failed) signal(this, new Event('error'));
                signal(this, new CloseEvent('close', { code: failed ? 1006 : 1000, wasClean: !failed }));
            }
        }
        Object.defineProperty(window, 'WebSocket', { value: ManagedSocket, writable: false, configurable: false });
    })();"""
}

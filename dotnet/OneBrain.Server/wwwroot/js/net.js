// One WebSocket per local seat. Reconnects automatically and resumes the seat with its token.
export class Conn {
  constructor(seatIndex, onMessage, onStatus) {
    this.seatIndex = seatIndex;
    this.onMessage = onMessage;
    this.onStatus = onStatus || (() => {});
    this.ws = null;
    this.queue = [];
    this.code = null;
    this.token = null;
    this.closedByUser = false;
    this.retry = 0;
    this.firstMessage = null;
  }

  url() {
    const proto = location.protocol === 'https:' ? 'wss:' : 'ws:';
    return proto + '//' + location.host + '/ws';
  }

  open(firstMessage) {
    this.firstMessage = firstMessage;
    this.closedByUser = false;
    this._connect();
  }

  _connect() {
    const ws = new WebSocket(this.url());
    this.ws = ws;
    ws.onopen = () => {
      this.retry = 0;
      this.onStatus(true);
      if (this.token && this.code) this._raw({ t: 'resume', code: this.code, token: this.token });
      else if (this.firstMessage) this._raw(this.firstMessage);
      for (const m of this.queue) this._raw(m);
      this.queue = [];
    };
    ws.onmessage = (e) => {
      let msg;
      try { msg = JSON.parse(e.data); } catch { return; }
      if (msg.t === 'joined') {
        this.code = msg.code;
        if (msg.token) this.token = msg.token;
        this.save();
      }
      if (msg.t === 'err' && msg.text === 'resume_failed') { this.token = null; this.forget(); }
      this.onMessage(msg, this);
    };
    ws.onclose = () => {
      if (this.ws !== ws) return;
      this.onStatus(false);
      if (this.closedByUser || !this.token) return;
      const delay = Math.min(5000, 300 * Math.pow(2, this.retry++));
      setTimeout(() => { if (!this.closedByUser) this._connect(); }, delay);
    };
  }

  _raw(obj) { if (this.ws && this.ws.readyState === 1) this.ws.send(JSON.stringify(obj)); }

  send(obj) {
    if (this.ws && this.ws.readyState === 1) this.ws.send(JSON.stringify(obj));
    else if (obj.t !== 'in') this.queue.push(obj);
  }

  close() {
    this.closedByUser = true;
    this.forget();
    if (this.ws) this.ws.close();
  }

  save() {
    try { sessionStorage.setItem('ob.seat' + this.seatIndex, JSON.stringify({ code: this.code, token: this.token })); } catch { }
  }
  forget() { try { sessionStorage.removeItem('ob.seat' + this.seatIndex); } catch { } }
  static saved(seatIndex) {
    try { return JSON.parse(sessionStorage.getItem('ob.seat' + seatIndex) || 'null'); } catch { return null; }
  }
}

// The renderer receives CP437 terminal bytes, not UTF-8. Like MTC's AnsiParser,
// preserve control sequences across chunks and strip Telnet protocol traffic.
class SessionByteDecoder {
  static high = Array.from("ÇüéâäàåçêëèïîìÄÅÉæÆôöòûùÿÖÜ¢£¥₧ƒáíóúñÑªº¿⌐¬½¼¡«»░▒▓│┤╡╢╖╕╣║╗╝╜╛┐└┴┬├─┼╞╟╚╔╩╦╠═╬╧╨╤╥╙╘╒╓╫╪┘┌█▄▌▐▀αßΓπΣσµτΦΘΩδ∞φε∩≡±≥≤⌠⌡÷≈°∙·√ⁿ²■ ");
  static low = Array.from("\0☺☻♥♦♣♠•◘○◙♂♀♪♫☼►◄↕‼¶§▬↨↑↓→←∟↔▲▼");
  constructor() { this.telnet = "data"; }
  decode(base64) {
    let text = "";
    for (const character of atob(base64)) {
      const byte = character.charCodeAt(0);
      if (this.telnet === "option") { this.telnet = "data"; continue; }
      if (this.telnet === "sub") { if (byte === 255) this.telnet = "sub-iac"; continue; }
      if (this.telnet === "sub-iac") { this.telnet = byte === 240 ? "data" : "sub"; continue; }
      if (this.telnet === "iac") {
        this.telnet = byte >= 251 && byte <= 254 ? "option" : byte === 250 ? "sub" : "data";
        if (byte !== 255) continue;
      } else if (byte === 255) { this.telnet = "iac"; continue; }
      if (byte === 0 || byte === 7) continue; // NUL and bell have no visual output.
      text += byte >= 128 ? SessionByteDecoder.high[byte - 128]
        : byte === 127 ? "⌂"
        : byte < 32 && ![8, 9, 10, 13, 27].includes(byte) ? SessionByteDecoder.low[byte]
        : String.fromCharCode(byte);
    }
    return text;
  }
}

function createSessionTerminal(element) {
  const terminal = new Terminal({
    cols: 80, rows: 25, scrollback: 2000, disableStdin: true,
    cursorBlink: false, cursorInactiveStyle: "none", convertEol: false,
    fontFamily: '"SFMono-Regular", Consolas, "Liberation Mono", monospace',
    fontSize: 15, lineHeight: 1.08, allowProposedApi: false,
    altClickMovesCursor: false, windowOptions: {},
    linkHandler: { activate() {} },
    theme: {
      background: "#080c10", foreground: "#aaaaaa", cursor: "#aaaaaa",
      black: "#000000", red: "#aa0000", green: "#00aa00", yellow: "#aaaa00",
      blue: "#0000aa", magenta: "#aa00aa", cyan: "#00aaaa", white: "#aaaaaa",
      brightBlack: "#555555", brightRed: "#ff5555", brightGreen: "#55ff55",
      brightYellow: "#ffff55", brightBlue: "#5555ff", brightMagenta: "#ff55ff",
      brightCyan: "#55ffff", brightWhite: "#ffffff"
    }
  });
  // No onData/onBinary listener or input transport exists. Suppress terminal
  // side effects (titles, links, clipboard) even if player-generated text has OSCs.
  for (const code of [0, 1, 2, 8, 52]) terminal.parser.registerOscHandler(code, () => true);
  terminal.open(element);
  // xterm's hidden input helper must not summon a keyboard or be announced as
  // an editable field. Text selection/scrolling remain available on the screen.
  if (terminal.textarea) {
    terminal.textarea.disabled = true;
    terminal.textarea.tabIndex = -1;
    terminal.textarea.setAttribute("aria-hidden", "true");
  }
  terminal.attachCustomKeyEventHandler(() => false);
  let decoder = new SessionByteDecoder();
  return {
    async write(batch, reset = false) {
      if (reset || batch.truncated) {
        terminal.reset();
        decoder = new SessionByteDecoder();
      }
      for (const frame of batch.frames) {
        const text = decoder.decode(frame.data);
        // Backpressure is entirely in the browser; rendering can never stall a player.
        await new Promise(resolve => terminal.write(text, resolve));
      }
    },
    follow() { terminal.scrollToBottom(); },
    dispose() { terminal.dispose(); element.replaceChildren(); }
  };
}

"""Minimaler POP3-Testserver fuer den LstMail-Ende-zu-Ende-Test (nur 127.0.0.1, NUR fuer Tests!).
Postfach = Ordner mit .eml-Dateien; UIDL = Dateiname; DELE + QUIT loescht die Datei.
Aufruf: python pop3server.py <maildir> <port> <logdatei>   (Benutzer/Passwort: test/test)"""
import os, socket, sys, threading, datetime

MAILDIR, PORT, LOG = sys.argv[1], int(sys.argv[2]), sys.argv[3]
USER, PASS = "test", "test"
lock = threading.Lock()

def log(msg):
    with lock, open(LOG, "a", encoding="utf-8") as f:
        f.write(f"{datetime.datetime.now():%H:%M:%S} {msg}\n")

def handle(conn, addr):
    rf = conn.makefile("rb")
    def send(line):
        conn.sendall((line + "\r\n").encode("latin-1"))
    def send_data(data: bytes):
        lines = data.replace(b"\r\n", b"\n").split(b"\n")
        if lines and lines[-1] == b"":
            lines = lines[:-1]
        out = b"".join((b"." + l if l.startswith(b".") else l) + b"\r\n" for l in lines)
        conn.sendall(out + b".\r\n")
    send("+OK LstMail-Test-POP3 bereit")
    msgs, deleted, user = [], set(), None
    try:
        while True:
            raw = rf.readline()
            if not raw:
                break
            cmd = raw.decode("latin-1").strip()
            parts = cmd.split()
            verb = parts[0].upper() if parts else ""
            log("C: " + ("PASS ***" if verb == "PASS" else cmd))
            if verb == "CAPA":
                send("+OK"); send("USER"); send("UIDL"); send("TOP"); send(".")
            elif verb == "USER":
                user = parts[1] if len(parts) > 1 else None; send("+OK")
            elif verb == "PASS":
                if user == USER and len(parts) > 1 and parts[1] == PASS:
                    names = sorted(n for n in os.listdir(MAILDIR) if n.endswith(".eml"))
                    msgs = [(n, open(os.path.join(MAILDIR, n), "rb").read()) for n in names]
                    send(f"+OK {len(msgs)} Nachrichten")
                else:
                    send("-ERR Anmeldung fehlgeschlagen")
            elif verb == "STAT":
                live = [m for i, m in enumerate(msgs) if i not in deleted]
                send(f"+OK {len(live)} {sum(len(m[1]) for m in live)}")
            elif verb in ("LIST", "UIDL"):
                val = (lambda i, m: len(m[1])) if verb == "LIST" else (lambda i, m: m[0])
                if len(parts) > 1:
                    i = int(parts[1]) - 1; send(f"+OK {i+1} {val(i, msgs[i])}")
                else:
                    send("+OK")
                    for i, m in enumerate(msgs):
                        if i not in deleted:
                            send(f"{i+1} {val(i, m)}")
                    send(".")
            elif verb == "TOP":
                i, n = int(parts[1]) - 1, int(parts[2])
                data = msgs[i][1].replace(b"\r\n", b"\n")
                head, _, body = data.partition(b"\n\n")
                send("+OK"); send_data(head + b"\n\n" + b"\n".join(body.split(b"\n")[:n]))
            elif verb == "RETR":
                i = int(parts[1]) - 1; send(f"+OK {len(msgs[i][1])} octets"); send_data(msgs[i][1])
            elif verb == "DELE":
                deleted.add(int(parts[1]) - 1); send("+OK markiert")
            elif verb == "RSET":
                deleted.clear(); send("+OK")
            elif verb == "NOOP":
                send("+OK")
            elif verb == "QUIT":
                for i in sorted(deleted):
                    os.remove(os.path.join(MAILDIR, msgs[i][0])); log("GELOESCHT " + msgs[i][0])
                send("+OK Tschuess"); break
            else:
                send("-ERR unbekannter Befehl")
    except Exception as e:
        log(f"FEHLER {e!r}")
    finally:
        conn.close()

srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
srv.bind(("127.0.0.1", PORT)); srv.listen(5)
log(f"Server laeuft auf 127.0.0.1:{PORT}, Postfach {MAILDIR}")
while True:
    c, a = srv.accept()
    threading.Thread(target=handle, args=(c, a), daemon=True).start()

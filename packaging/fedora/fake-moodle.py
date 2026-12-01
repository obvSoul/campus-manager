#!/usr/bin/env python3
"""Faux EPREL pour tester la fenêtre de connexion (CI) : la page de lancement de l'appli mobile renvoie
directement la redirection moodlemobile://token=… comme le vrai Moodle après connexion SSO.
Usage : fake-moodle.py <port>   (l'appli est lancée avec EPREL_URL=http://127.0.0.1:<port>)"""
import base64, hashlib, http.server, json, sys, urllib.parse

PORT = int(sys.argv[1])
SITE = f"http://127.0.0.1:{PORT}"
TOKEN = "jeton-de-test-0123456789"


class Handler(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        url = urllib.parse.urlparse(self.path)
        if url.path == "/admin/tool/mobile/launch.php":
            passport = urllib.parse.parse_qs(url.query)["passport"][0]
            signature = hashlib.md5((SITE + passport).encode()).hexdigest()
            payload = base64.b64encode(f"{signature}:::{TOKEN}".encode()).decode()
            self.send_response(303)
            self.send_header("Location", f"moodlemobile://token={payload}")
            self.end_headers()
            return
        self.send_response(404)
        self.end_headers()

    def do_POST(self):
        # API Moodle : toujours « jeton invalide » (on ne teste que la connexion).
        body = json.dumps({"exception": "moodle_exception", "errorcode": "servicenotavailable", "message": "faux serveur"}).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, *args):
        sys.stderr.write("fake-moodle: " + (args[0] % args[1:]) + "\n")


http.server.HTTPServer(("127.0.0.1", PORT), Handler).serve_forever()

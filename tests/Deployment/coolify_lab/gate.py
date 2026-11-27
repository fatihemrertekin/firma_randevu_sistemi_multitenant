"""Private TLS facade to the real container. Does not log traffic or accept arbitrary paths."""

import http.client
import re
import ssl
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

ROUTE = re.compile(r'/api/v1/(?:version|servers/[a-zA-Z0-9][a-zA-Z0-9-]{0,79}\?resources=true)\Z')


class Gate(BaseHTTPRequestHandler):
    def log_message(self, *_):
        pass

    def do_GET(self):
        if not ROUTE.fullmatch(self.path):
            self.send_error(404)
            return
        upstream = http.client.HTTPConnection('coolify', 8080, timeout=2)
        try:
            upstream.request('GET', self.path, headers={'Authorization': self.headers.get('Authorization', ''),
                                                       'Accept': 'application/json'})
            reply = upstream.getresponse()
            body = reply.read(256 * 1024 + 1)
            if len(body) > 256 * 1024 or 300 <= reply.status < 400:
                self.send_error(502)
                return
            self.send_response(reply.status)
            self.send_header('Content-Type', reply.getheader('Content-Type', 'application/octet-stream'))
            self.send_header('Content-Length', str(len(body)))
            self.end_headers()
            self.wfile.write(body)
        except (OSError, http.client.HTTPException):
            self.send_error(503)
        finally:
            upstream.close()


if __name__ == '__main__':
    tls = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    tls.load_cert_chain('/cert/leaf.pem', '/cert/leaf.key')
    server = ThreadingHTTPServer(('0.0.0.0', 9443), Gate)
    server.socket = tls.wrap_socket(server.socket, server_side=True)
    server.serve_forever()

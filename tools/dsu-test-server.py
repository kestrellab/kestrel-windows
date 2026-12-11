"""A tiny DSU (cemuhook) server for testing Kestrel Lab's Wii motion: answers pad-data requests on
127.0.0.1:26760 with one connected pad that slowly swings its yaw left and right (and logs what it hears).
Run with: python -I dsu-test-server.py [seconds]"""
import math, socket, struct, sys, time, zlib

PORT = 26760
duration = float(sys.argv[1]) if len(sys.argv) > 1 else 60
sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
sock.bind(("127.0.0.1", PORT))
sock.settimeout(0.01)
server_id = 0x4B45535452
clients = {}
packet_number = 0
start = time.time()
good = bad = 0

def packet(message_type, payload):
    body = struct.pack("<I", message_type) + payload
    header = b"DSUS" + struct.pack("<HHII", 1001, len(body), 0, server_id & 0xFFFFFFFF)
    data = bytearray(header + body)
    struct.pack_into("<I", data, 8, zlib.crc32(bytes(data)) & 0xFFFFFFFF)
    return bytes(data)

while time.time() - start < duration:
    try:
        data, address = sock.recvfrom(1024)
        ok = data[:4] == b"DSUC" and len(data) >= 20
        if ok:
            crc = struct.unpack_from("<I", data, 8)[0]
            check = bytearray(data); check[8:12] = b"\0\0\0\0"
            ok = zlib.crc32(bytes(check)) & 0xFFFFFFFF == crc
        if ok and struct.unpack_from("<I", data, 16)[0] == 0x100002:
            if address not in clients: print("request from", address, flush=True)
            clients[address] = time.time()
            good += 1
        else:
            bad += 1
            print("bad packet", data[:24].hex(), flush=True)
    except (socket.timeout, ConnectionResetError):
        pass  # Windows reports a closed client port as a reset on the next read
    now = time.time()
    t = now - start
    # Yaw rate (deg/s): a slow sine so the aim sweeps left and right; flat and still otherwise.
    yaw = 40 * math.cos(t * 1.2)
    for address, seen in list(clients.items()):
        if now - seen > 5:
            del clients[address]
            continue
        packet_number += 1
        shared = struct.pack("<BBBB6sB", 0, 2, 2, 1, b"\x01\x02\x03\x04\x05\x06", 5)
        pad = struct.pack("<BI", 1, packet_number) + bytes(4) + bytes([128, 128, 128, 128]) + bytes(12) + bytes(12)
        motion = struct.pack("<Q3f3f", int(t * 1e6), 0.0, -1.0, 0.0, 0.0, yaw, 0.0)
        sock.sendto(packet(0x100002, shared + pad + motion), address)
    time.sleep(0.008)
print(f"done: {good} good requests, {bad} bad", flush=True)

"""Apply delay, jitter and loss to one local QA client's UDP traffic."""
import heapq
import json
import random
import select
import socket
import threading
import time


class FriendLink:
    def __init__(self, address, report):
        self.report = report
        self.front = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        self.front.bind(("127.0.0.1", 0))
        self.back = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        self.back.bind((address, 0))
        self.back.connect((address, 54322))
        self.port = self.front.getsockname()[1]
        self.stop = threading.Event()
        self.stats = {side: {"seen": 0, "forwarded": 0, "dropped": 0} for side in ("to_host", "to_guest")}
        self.thread = threading.Thread(target=self._relay, daemon=True)
        self.thread.start()

    def _relay(self):
        rng = random.Random(25058153)
        pending, guest, sequence = [], None, 0
        while not self.stop.is_set():
            now = time.monotonic()
            while pending and pending[0][0] <= now:
                _, _, side, data = heapq.heappop(pending)
                if side == "to_host":
                    self.back.send(data)
                else:
                    self.front.sendto(data, guest)
                self.stats[side]["forwarded"] += 1
            timeout = min(.02, max(0, pending[0][0] - now)) if pending else .02
            ready, _, _ = select.select([self.front, self.back], [], [], timeout)
            for src in ready:
                try:
                    data, sender = src.recvfrom(65535)
                except ConnectionResetError:
                    continue
                if src is self.front:
                    if guest is None:
                        guest = sender
                    if sender != guest:
                        continue
                    side = "to_host"
                else:
                    if guest is None:
                        continue
                    side = "to_guest"
                stat = self.stats[side]
                stat["seen"] += 1
                if rng.random() < .01:
                    stat["dropped"] += 1
                    continue
                sequence += 1
                heapq.heappush(pending, (time.monotonic()+rng.uniform(.032,.048), sequence, side, data))

    def close(self):
        self.stop.set()
        self.thread.join()
        self.front.close()
        self.back.close()
        self.report.write_text(json.dumps({"one_way_ms": [32,48], "configured_loss": .01, **self.stats}, indent=2))

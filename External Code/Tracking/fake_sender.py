"""
Sends a simulated marker position over OSC, with no camera or
ArUco detection involved at all. Used to build and test the Unity.
"""
import time
import math
from pythonosc import udp_client

TARGET_IP = "127.0.0.1"   # same machine for now; swap for Unity's IP later
TARGET_PORT = 9000        # must match the port extOSC listens on in Unity
MARKER_ID = 1
RADIUS = 0.5               # simulated stage units
SPEED = 1.0                # radians per second
UPDATE_RATE_HZ = 30

client = udp_client.SimpleUDPClient(TARGET_IP, TARGET_PORT)

print(f"Sending fake marker {MARKER_ID} to {TARGET_IP}:{TARGET_PORT} "
      f"at {UPDATE_RATE_HZ} Hz ... Ctrl+C to stop")

start = time.time()
try:
    while True:
        t = time.time() - start
        x = RADIUS * math.cos(SPEED * t)
        y = RADIUS * math.sin(SPEED * t)
        # address format matches what the real detector will send later:
        # /marker/<id>  with (x, y) as the payload
        client.send_message(f"/marker/{MARKER_ID}", [x, y])
        time.sleep(1 / UPDATE_RATE_HZ)
except KeyboardInterrupt:
    print("\nStopped.")

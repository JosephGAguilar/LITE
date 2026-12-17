"""
generate_markers.py

Generates printable ArUco marker images (4x4_50 dictionary, IDs 0-4)
for desk testing before you have real costume patches made.

Setup:
    pip install opencv-contrib-python
    (don't also have plain opencv-python installed -- the two conflict)

Run:
    python3 generate_markers.py

Output:
    marker_0.png ... marker_4.png, written to the same folder
"""
import cv2

DICTIONARY = cv2.aruco.getPredefinedDictionary(cv2.aruco.DICT_4X4_50)
MARKER_SIZE_PX = 400   # image resolution, not physical print size
NUM_MARKERS = 5

for marker_id in range(NUM_MARKERS):
    try:
        # OpenCV 4.7+
        img = cv2.aruco.generateImageMarker(DICTIONARY, marker_id, MARKER_SIZE_PX)
    except AttributeError:
        # Older OpenCV versions
        img = cv2.aruco.drawMarker(DICTIONARY, marker_id, MARKER_SIZE_PX)

    filename = f"marker_{marker_id}.png"
    cv2.imwrite(filename, img)
    print(f"Wrote {filename}")

print("\nDone. When you print these, measure the actual printed size with a")
print("ruler -- printer scaling is rarely exact, and your detection math")
print("later needs the real physical marker size, not the nominal one.")

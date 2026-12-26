"""Draws the app icon, a pixel heart with a "next" arrow, into src/GoNextAdvisor.App/Theme/icon.ico. Needs Pillow.

The trainer has the same drawing in green. This one is gold, so the two can be told apart in the taskbar."""
from pathlib import Path
from PIL import Image

ART = """
................
..OOOO....OOOO..
.OGLGGO..OGGDDO.
OGLLGGGOOGGGGDDO
OLLGGWWWGGGGGDDO
OLGGGGWWWGGGGDDO
OGGGGGGWWWGGGDDO
OGGGGGGGWWWGGDDO
OGGGGGGGWWWGGDDO
.OGGGGGWWWGGDDO.
..OGGGWWWGGDDO..
...OGWWWGGDDO...
....OGGGGDDO....
.....OGGDDO.....
......OGGO......
.......OO.......
""".split()

COLORS = {".": (0, 0, 0, 0), "O": (16, 18, 24, 255), "G": (242, 182, 50, 255), "L": (255, 220, 125, 255), "D": (181, 125, 19, 255), "W": (255, 255, 255, 255)}
SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]

art = Image.new("RGBA", (16, 16))
art.putdata([COLORS[c] for row in ART for c in row])
large = art.resize((256, 256), Image.NEAREST)
# Whole multiples keep hard pixels. The sizes in between are averaged down.
images = [art.resize((s, s), Image.NEAREST) if s % 16 == 0 else large.resize((s, s), Image.BOX) for s in SIZES]
target = Path(__file__).resolve().parent.parent / "src" / "GoNextAdvisor.App" / "Theme" / "icon.ico"
images[-1].save(target, sizes=[(s, s) for s in SIZES], append_images=images[:-1])

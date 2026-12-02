# Files a picture the way a repository's norm spells by hand, a shot into the day's dump folder as
# captured and one of them onto the readings as a WebP.
#
#   python3 -I scripts/picture.py dump <repo> <image> <word> --caption=<sentence> [--item=<n>]
#   python3 -I scripts/picture.py promote <repo> <dumped image> [--caption=<sentence>]
#                                  [--width=<px>]
#
# A dump copies the image as it was captured to .github/dump/<date>/<time>-item-<n>-<word>.<ext>,
# or <time>-<word> where it belongs to no item, and adds its line to that day's captions.md, the
# name, a bar and one sentence. The folder must be ignored by git. The date and time are the
# clock's, or --date=<yyyy-mm-dd> and --time=<hh-mm> where they are given.
# A promotion reads the dumped image, refuses it where its ground is not white, scales it down to
# --width, 1280 by default, where it is wider, and writes it as a WebP to
# .github/assets/readings/<date>-<name>.webp, the date being the dump folder's, with its line in
# the readings' captions.md, the one given or the dump's own. It prints what it wrote and commits
# nothing. The exit code is 0, or 2 where it refused, with the reason on the error stream.
import datetime, os, re, shutil, subprocess, sys

sys.stdout.reconfigure(encoding="utf-8"); sys.stderr.reconfigure(encoding="utf-8")

# The pictures' rule is commitcheck.py's own, imported from beside this script, which isolated mode
# leaves off the path, with no compiled copy written.
sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from commitcheck import picture_faults  # noqa: E402

DUMP = ".github/dump"
READINGS = ".github/assets/readings"
WORD = re.compile(r"^[a-z0-9]+(-[a-z0-9]+)*$")
DUMPED = re.compile(r"^(\d\d-\d\d)-(.+)\.(png|jpg|jpeg|webp)$")


def stop(sentence):
    print(sentence, file=sys.stderr)
    sys.exit(2)


def option(name, default=None):
    for argument in sys.argv[1:]:
        if argument.startswith(f"--{name}="):
            return argument.split("=", 1)[1]
    return default


def sentence_of(text):
    """The caption as one sentence ending in a full stop, or the refusal."""
    text = (text or "").strip()
    if not text.endswith(".") or "\n" in text or " | " in text:
        stop(f"The caption is to be one sentence ending in a full stop, with no bar and no line end, not \"{text[:60]}\".")
    return text


def add_line(folder, name, caption):
    """Adds the name's line to the folder's captions.md, the file made where there is none."""
    path = os.path.join(folder, "captions.md")
    held = ""
    if os.path.isfile(path):
        with open(path, encoding="utf-8") as f:
            held = f.read()
    if held and not held.endswith("\n"):
        held += "\n"
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(f"{held}{name} | {caption}\n")


def dump(repo, image, word):
    if not os.path.isfile(image):
        stop(f"{image} is no file.")
    if not WORD.match(word):
        stop(f"The word \"{word}\" is to be lower case letters and digits joined by hyphens.")
    caption = sentence_of(option("caption"))
    now = datetime.datetime.now()
    day = option("date", now.strftime("%Y-%m-%d"))
    clock = option("time", now.strftime("%H-%M"))
    item = option("item")
    extension = os.path.splitext(image)[1].lower()
    name = f"{clock}-item-{item}-{word}{extension}" if item else f"{clock}-{word}{extension}"
    folder = os.path.join(repo, DUMP, day)
    ignored = subprocess.run(["git", "-C", repo, "check-ignore", "-q", f"{DUMP}/{day}/{name}"])
    if ignored.returncode != 0:
        stop(f"{DUMP}/ is not ignored by git in {repo}, so a picture dumped there would be committed.")
    if os.path.exists(os.path.join(folder, name)):
        stop(f"{DUMP}/{day} already holds {name}.")
    os.makedirs(folder, exist_ok=True)
    shutil.copyfile(image, os.path.join(folder, name))
    add_line(folder, name, caption)
    print(f"{DUMP}/{day}/{name}")


def promote(repo, image):
    try:
        from PIL import Image
    except ImportError:
        stop("Pillow is missing here, so the picture cannot be read.")
    image = os.path.abspath(image)
    day = os.path.basename(os.path.dirname(image))
    dumped = DUMPED.match(os.path.basename(image))
    if not dumped or not re.match(r"^\d{4}-\d\d-\d\d$", day) or not os.path.isfile(image):
        stop(f"{image} is no file named <hh-mm>-<name>.<png|jpg|webp> in a dump folder of a day.")
    caption = option("caption")
    if caption is None:
        try:
            with open(os.path.join(os.path.dirname(image), "captions.md"), encoding="utf-8") as f:
                lines = [line.split(" | ", 1)[1].strip() for line in f if line.split(" | ", 1)[0].strip() == os.path.basename(image) and " | " in line]
        except OSError:
            lines = []
        if not lines:
            stop(f"The dump's captions.md gives no line for {os.path.basename(image)}, and none is given with --caption.")
        caption = lines[-1]
    caption = sentence_of(caption)
    name = f"{day}-{dumped.group(2)}.webp"
    target = os.path.join(repo, READINGS, name)
    if os.path.exists(target):
        stop(f"{READINGS} already holds {name}.")
    width = int(option("width", "1280"))
    with Image.open(image) as opened:
        picture = opened.convert("RGBA" if opened.mode in ("RGBA", "LA", "P") else "RGB")
    # The ground is read where nothing shows through it.
    flat = picture
    if picture.mode == "RGBA":
        flat = Image.new("RGB", picture.size, "white")
        flat.paste(picture, mask=picture.getchannel("A"))
    broken = [said for level, _, said in picture_faults(flat, name) if level == "FAIL"]
    if broken:
        stop(f"{os.path.basename(image)} is refused, {'; '.join(broken)}.")
    scaled = ""
    if picture.size[0] > width:
        scaled = f", scaled from {picture.size[0]} to {width} wide"
        picture = picture.resize((width, max(1, round(picture.size[1] * width / picture.size[0]))), Image.LANCZOS)
    os.makedirs(os.path.dirname(target), exist_ok=True)
    # Small flat pictures are kept lossless, as the devlog's generator keeps them.
    small = os.path.getsize(image) < 200_000 and picture.size[0] <= 800
    picture.save(target, "WEBP", lossless=small, quality=85, method=6)
    add_line(os.path.dirname(target), name, caption)
    print(f"{READINGS}/{name}{scaled}")


def main():
    arguments = [a for a in sys.argv[1:] if not a.startswith("--")]
    if len(arguments) == 4 and arguments[0] == "dump":
        dump(arguments[1], arguments[2], arguments[3])
    elif len(arguments) == 3 and arguments[0] == "promote":
        promote(arguments[1], arguments[2])
    else:
        stop("Usage is picture.py dump <repo> <image> <word> --caption=<sentence> [--item=<n>], or picture.py promote <repo> <dumped image> [--caption=<sentence>] [--width=<px>].")


if __name__ == "__main__":
    main()

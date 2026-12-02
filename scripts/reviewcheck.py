# Reads a repository's review against its git history, what the review's reader did by eye, that
# every Done line names a commit, that an item's number stands once in the list and is the one
# the devlog's line gives, and that each commit since the last reply is named once by the reply
# that follows it.
#
#   python3 -I scripts/reviewcheck.py <repo> [--staged]
#
# The files read are .github/REVIEW.md, .github/REVIEW-ARCHIVE.md and DEVLOG.md. A Done line is a
# phrase of "Done at", "Done again at", "On main as" or "Capture done at" with a hash in
# backticks. A hash elsewhere in a review may name another repository's commit, which this
# repository's history cannot bear out, so only the Done lines are read for it. The devlog's
# lines, "- Item <n> at `<hash>`.", must name an item of the lists that names that commit in a
# Done line. A reply is the text under "## Replies", and the commits since the last reply are those
# after the last commit that changed it, left out where they change nothing but the review's files
# and the devlog. Each must be named in backticks once by the lines the next reply adds, where
# --staged reads the review as it is staged against HEAD, and with no flag the newest reply
# committed against the one before it. A staged review that changes no reply is not read for them.
# It prints each fault on a line of its own and exits 1 where there is one.
import collections, os, re, subprocess, sys

sys.stdout.reconfigure(encoding="utf-8"); sys.stderr.reconfigure(encoding="utf-8")

REVIEW, ARCHIVE, DEVLOG = ".github/REVIEW.md", ".github/REVIEW-ARCHIVE.md", "DEVLOG.md"
OWN = {REVIEW, ARCHIVE, ".github/NORM.md", DEVLOG}
DONE = re.compile(r"(?:Done at|Done again at|On main as|Capture done at|done at) `([0-9a-f]{7,40})`")
ITEM = re.compile(r"(?m)^(\d+)\. \*\*")
NAMED = re.compile(r"`([0-9a-f]{7,40})`")
DEVLOG_LINE = re.compile(r"(?m)^- Item (\d+) at `([0-9a-f]{7,40})`")


def git(repo, *arguments):
    done = subprocess.run(["git", "-C", repo, *arguments], capture_output=True, text=True, encoding="utf-8")
    return done.stdout if done.returncode == 0 else None


def commit_of(repo, name):
    """The full hash a name stands for in the repository, or None where it is no commit."""
    full = git(repo, "rev-parse", "--verify", "-q", f"{name}^{{commit}}")
    return full.strip() if full else None


def read(repo, relative):
    path = os.path.join(repo, relative)
    return open(path, encoding="utf-8").read() if os.path.exists(path) else ""


def items_of(text, whole=False):
    """The paragraphs of the list's items by number, those under Now, before the verdicts, and an
    archive's before its replies, whose numbered paragraphs are not items, unless whole is given,
    which reads the archive as the devlog does, its replies as well."""
    head = re.split(r"\n## (?:Verdicts|Decisions|Verdicts settled)" + ("" if whole else "|\n## Replies archived"), text)[0]
    head = head.split("\n## Now", 1)[1] if "\n## Now" in head else head
    parts = re.split(r"(?m)^(?=\d+\. \*\*)", head)
    return [(int(ITEM.match(part).group(1)), part) for part in parts if ITEM.match(part)]


def replies_of(text):
    return text.split("\n## Replies", 1)[1] if "\n## Replies" in text else ""


def added(before, after):
    """The lines of one text that the other does not hold, counted as a line count."""
    left = collections.Counter(before.splitlines())
    lines = []
    for line in after.splitlines():
        if left[line] > 0:
            left[line] -= 1
        else:
            lines.append(line)
    return "\n".join(lines)


def reply_commits(repo):
    """The commits that changed the replies, newest first, each with the lines it added."""
    found = []
    for commit in (git(repo, "log", "--format=%H", "--", REVIEW) or "").split():
        before = git(repo, "show", f"{commit}^:{REVIEW}") or ""
        after = git(repo, "show", f"{commit}:{REVIEW}") or ""
        if replies_of(before) != replies_of(after):
            found.append((commit, added(replies_of(before), replies_of(after))))
    return found


def commits_between(repo, older, newer):
    """The commits after the older up to the newer, those of the review's own files left out."""
    span = f"{older}..{newer}" if older else newer
    kept = []
    for entry in (git(repo, "log", "--format=@@%H", "--name-only", span) or "").split("@@")[1:]:
        lines = [line for line in entry.split("\n") if line.strip()]
        if set(lines[1:]) - OWN or len(lines) == 1:
            kept.append(lines[0])
    return kept


def naming_faults(repo, commits, text, place):
    """A fault for each commit the lines do not name once, in backticks by a hash it begins with."""
    named = NAMED.findall(text)
    faults = []
    for commit in commits:
        if sum(1 for hash_ in named if commit.startswith(hash_)) != 1:
            faults.append(f"a commit since the last reply that the reply does not name once: {commit[:7]} {place}")
    return faults


def read_review(repo, staged):
    faults = []
    review, archive = read(repo, REVIEW), read(repo, ARCHIVE)
    if staged:
        review = git(repo, "show", f":{REVIEW}") or review
    items = items_of(review) + items_of(archive)
    done = {}
    for number, part in items:
        for hash_ in DONE.findall(part):
            if commit_of(repo, hash_) is None:
                faults.append(f"a Done line that names no commit: {hash_} (item {number})")
        # An item the devlog lists with no Done phrase is read as the devlog reads it, by the
        # commits it names at all.
        for hash_ in NAMED.findall(part):
            if commit_of(repo, hash_):
                done.setdefault(number, set()).add(commit_of(repo, hash_))
    numbers = collections.Counter(number for number, _ in items)
    listed = items_of(review) + items_of(archive, whole=True)
    for number, part in listed:
        for hash_ in NAMED.findall(part):
            if commit_of(repo, hash_):
                done.setdefault(number, set()).add(commit_of(repo, hash_))
    for number in sorted(n for n, count in numbers.items() if count > 1):
        faults.append(f"an item number used twice: {number}")
    for number, hash_ in DEVLOG_LINE.findall(read(repo, DEVLOG)):
        if int(number) not in {n for n, _ in listed}:
            faults.append(f"a devlog line for an item the list lacks: item {number}")
        elif commit_of(repo, hash_) not in done.get(int(number), set()):
            faults.append(f"a devlog line whose commit its item does not name: item {number} at {hash_}")

    replies = reply_commits(repo)
    if staged:
        text = added(replies_of(git(repo, "show", f"HEAD:{REVIEW}") or ""), replies_of(review))
        last = replies[0][0] if replies else None
        if text.strip() and commit_of(repo, "HEAD"):
            faults += naming_faults(repo, commits_between(repo, last, "HEAD"), text, "staged")
    elif replies:
        newest, text = replies[0]
        older = replies[1][0] if len(replies) > 1 else None
        faults += naming_faults(repo, commits_between(repo, older, f"{newest}^"), text, newest[:7])
    return faults


def main():
    arguments = [a for a in sys.argv[1:] if not a.startswith("--")]
    if len(arguments) != 1:
        print("usage: reviewcheck.py <repo> [--staged]", file=sys.stderr)
        sys.exit(2)
    faults = read_review(arguments[0], "--staged" in sys.argv[1:])
    for fault in faults:
        print(f"FAIL {fault}")
    if not faults:
        print("the review's records stand against the history")
    sys.exit(1 if faults else 0)


main()
